﻿using KianaBH.Database.Account;
using KianaBH.Internationalization;
using KianaBH.Util;
using SqlSugar;
using System.Collections.Concurrent;
using System.Globalization;

namespace KianaBH.Database;

public class DatabaseHelper
{
    public static Logger logger = new("Database");
    public static SqlSugarScope? sqlSugarScope;
    public static readonly ConcurrentDictionary<int, List<BaseDatabaseDataHelper>> UidInstanceMap = [];

    // 脏账号表：uid -> 变脏时刻（ticks）。用 ConcurrentDictionary 是因为
    // 封包线程在写、落盘线程在读，原来的 List 加 SafeAdd 顶不住并发。
    private static readonly ConcurrentDictionary<int, long> _dirty = new();

    public static long LastSaveTick = DateTime.UtcNow.Ticks;
    public static Thread? SaveThread;
    public static bool LoadAccount;
    public static bool LoadAllData;

    // 落盘间隔（秒）。0 = 每秒检查时只要有改动就存。
    public static int SaveIntervalSeconds = 3;

    // SaveDatabase 现在会被两个线程调用（定时线程 + 断线线程），必须串行
    private static readonly object _saveLock = new();

    public static int DirtyCount => _dirty.Count;

    /// <summary>标记某个账号有改动。7.0 里是 handler 直接调 entity.Save()，这里统一成脏标记 + 秒级刷盘。</summary>
    public static void MarkDirty(int uid)
    {
        if (uid != 0) _dirty.TryAdd(uid, DateTime.UtcNow.Ticks);
    }

    public void Initialize()
    {
        logger.Info(I18NManager.Translate("Server.ServerInfo.LoadingItem", I18NManager.Translate("Word.Database")));
        var f = new FileInfo(ConfigManager.Config.Path.DatabasePath + "/" + ConfigManager.Config.GameServer.DatabaseName);
        if (!f.Exists && f.Directory != null) f.Directory.Create();

        sqlSugarScope = new SqlSugarScope(new ConnectionConfig
        {
            ConnectionString = $"Data Source={f.FullName};",
            DbType = DbType.Sqlite,
            IsAutoCloseConnection = true,
            ConfigureExternalServices = new ConfigureExternalServices
            {
                SerializeService = new CustomSerializeService()
            }
        });

        InitializeSqlite();

        // 照 7.0 的 Sql.cs：WAL + 5 秒忙等，写库不再和读库互相堵
        try
        {
            sqlSugarScope.Ado.ExecuteCommand("PRAGMA journal_mode=WAL;");
            sqlSugarScope.Ado.ExecuteCommand("PRAGMA busy_timeout=5000;");
            logger.Info($"[Database] journal_mode = {sqlSugarScope.Ado.GetString("PRAGMA journal_mode;")}");
        }
        catch (Exception e)
        {
            logger.Warn("[Database] 设置 WAL 失败，继续用默认日志模式: " + e.Message);
        }

        var baseType = typeof(BaseDatabaseDataHelper);
        var assembly = typeof(BaseDatabaseDataHelper).Assembly;
        var types = assembly.GetTypes().Where(t => t.IsSubclassOf(baseType));

        var list = sqlSugarScope.Queryable<AccountData>().ToList();
        foreach (var inst in list)
        {
            if (!UidInstanceMap.TryGetValue(inst.Uid, out var value))
            {
                value = [];
                UidInstanceMap[inst.Uid] = value;
            }

            value.Add(inst); // add to the map
        }

        // start dispatch server
        LoadAccount = true;

        var res = Parallel.ForEach(list, account =>
        {
            Parallel.ForEach(types, t =>
            {
                if (t == typeof(AccountData)) return; // skip the account data

                try
                {
                    typeof(DatabaseHelper).GetMethod(nameof(InitializeTable))?.MakeGenericMethod(t)
                        .Invoke(null, [account.Uid]);
                }
                catch (Exception e)
                {
                    logger.Error("Database initialization error: ", e);
                }
                
            }); // cache the data
        });

        while (!res.IsCompleted)
        {
        }

        LastSaveTick = DateTime.UtcNow.Ticks;

        // 间隔从配置读（默认 60 秒）
        SaveIntervalSeconds = ConfigManager.Config.ServerOption.SaveIntervalSeconds;
        logger.Info($"[Database] 自动落盘间隔 = {(SaveIntervalSeconds <= 0 ? "每次心跳" : SaveIntervalSeconds + " 秒")}");

        // 原来这里是 while(true) CalcSaveDatabase(); —— 纯忙等，白烧一个 CPU 核
        SaveThread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    CalcSaveDatabase();
                }
                catch (Exception e)
                {
                    logger.Error("Save loop error", e);
                }

                Thread.Sleep(1000);
            }
        })
        {
            IsBackground = true,
            Name = "DatabaseSaver"
        };
        SaveThread.Start();

        LoadAllData = true;
    }

    public static void InitializeTable<T>(int uid) where T : BaseDatabaseDataHelper, new()
    {
        var list = sqlSugarScope?.Queryable<T>()
            .Select(x => x)
            .Select<T>()
            .Where(x => x.Uid == uid)
            .ToList();

        foreach (var inst in list!.Select(instance => (instance as BaseDatabaseDataHelper)!))
        {
            if (!UidInstanceMap.TryGetValue(inst.Uid, out var value))
            {
                value = [];
                UidInstanceMap[inst.Uid] = value;
            }

            value.Add(inst); // add to the map
        }
    }

    public static void InitializeSqlite()
    {
        var baseType = typeof(BaseDatabaseDataHelper);
        var assembly = typeof(BaseDatabaseDataHelper).Assembly;
        var types = assembly.GetTypes().Where(t => t.IsSubclassOf(baseType));
        foreach (var type in types)
            typeof(DatabaseHelper).GetMethod("InitializeSqliteTable")?.MakeGenericMethod(type).Invoke(null, null);
    }

    // DO NOT DEL ReSharper disable once UnusedMember.Global
    public static void InitializeSqliteTable<T>() where T : BaseDatabaseDataHelper, new()
    {
        try
        {
            sqlSugarScope?.CodeFirst.InitTables<T>();
        }
        catch
        {
            // ignored
        }
    }

    public static T? GetInstance<T>(int uid, bool forceReload = false) where T : BaseDatabaseDataHelper, new()
    {
        try
        {
            if (!forceReload && UidInstanceMap.TryGetValue(uid, out var value))
            {
                var instance = value.OfType<T>().FirstOrDefault();
                if (instance != null) return instance;
            }
            var t = sqlSugarScope?.Queryable<T>()
                .Where(x => x.Uid == uid)
                .ToList();

            if (t is { Count: > 0 })
            {
                var instance = t[0];

                if (!UidInstanceMap.TryGetValue(uid, out var list))
                {
                    list = new List<BaseDatabaseDataHelper>();
                    UidInstanceMap[uid] = list;
                }
                else
                {
                    list.RemoveAll(i => i is T);
                }

                list.Add(instance);
                return instance;
            }

            return null;
        }
        catch (Exception e)
        {
            logger.Error("Unsupported type", e);
            return null;
        }
    }

    public static T GetInstanceOrCreateNew<T>(int uid) where T : BaseDatabaseDataHelper, new()
    {
        var instance = GetInstance<T>(uid);
        if (instance != null) return instance;

        instance = new T
        {
            Uid = uid
        };
        CreateInstance(instance);

        return instance;
    }

    public static List<T>? GetAllInstance<T>() where T : BaseDatabaseDataHelper, new()
    {
        try
        {
            return sqlSugarScope?.Queryable<T>()
                .Select(x => x)
                .ToList();
        }
        catch (Exception e)
        {
            logger.Error("Unsupported type", e);
            return null;
        }
    }

    public static void UpdateInstance<T>(T instance) where T : BaseDatabaseDataHelper, new()
    {
        sqlSugarScope?.Updateable(instance).ExecuteCommand();
    }

    public static void CreateInstance<T>(T instance) where T : BaseDatabaseDataHelper, new()
    {
        sqlSugarScope?.Insertable(instance).ExecuteCommand();
        if (!UidInstanceMap.TryGetValue(instance.Uid, out var value))
        {
            value = [];
            UidInstanceMap[instance.Uid] = value;
        }
        value.Add(instance);
    }

    public static void DeleteInstance<T>(int key) where T : BaseDatabaseDataHelper, new()
    {
        try
        {
            sqlSugarScope?.Deleteable<T>().Where(x => x.Uid == key).ExecuteCommand();
        }
        catch (Exception e)
        {
            logger.Error("An error occurred while delete the database", e);
        }
    }

    public static void DeleteAllInstance(int key)
    {

        var value = UidInstanceMap[key];
        var baseType = typeof(BaseDatabaseDataHelper);
        var assembly = typeof(BaseDatabaseDataHelper).Assembly;
        var types = assembly.GetTypes().Where(t => t.IsSubclassOf(baseType));
        foreach (var type in types)
        {
            var instance = value.Find(x => x.GetType() == type);
            if (instance != null)
                typeof(DatabaseHelper).GetMethod("DeleteInstance")?.MakeGenericMethod(type)
                    .Invoke(null, [key]);
        }

        if (UidInstanceMap.TryRemove(key, out var instances))
            _dirty.TryRemove(key, out _);
    }

    // Auto save per SaveIntervalSeconds（默认 3 秒，原来是写死 5 分钟）
    public static void CalcSaveDatabase()
    {
        var interval = SaveIntervalSeconds > 0 ? SaveIntervalSeconds : 1;
        if (LastSaveTick + TimeSpan.TicksPerSecond * interval > DateTime.UtcNow.Ticks) return;
        if (_dirty.IsEmpty)
        {
            LastSaveTick = DateTime.UtcNow.Ticks;   // 没脏数据就别刷日志
            return;
        }

        SaveDatabase();
    }

    public static void SaveDatabase()
    {
        lock (_saveLock)
        {
            // 先快照（uid + 变脏时刻），存完再按快照精确摘标记：
            // 存的过程中又有新改动的话，标记会留着，下一轮再存，不会漏。
            var snapshot = _dirty.ToArray();
            if (snapshot.Length == 0) return;

            try
            {
                var prev = DateTime.Now;
                var baseType = typeof(BaseDatabaseDataHelper);
                var assembly = typeof(BaseDatabaseDataHelper).Assembly;
                var types = assembly.GetTypes().Where(t => t.IsSubclassOf(baseType)).ToArray();

                foreach (var (uid, stamp) in snapshot)
                {
                    if (!UidInstanceMap.TryGetValue(uid, out var value)) continue;
                    foreach (var type in types)
                    {
                        var instance = value.Find(x => x.GetType() == type);
                        if (instance != null)
                            typeof(DatabaseHelper).GetMethod("SaveDatabaseType")?.MakeGenericMethod(type)
                                .Invoke(null, [instance]);
                    }
                }

                var t = (DateTime.Now - prev).TotalSeconds;
                logger.Info(I18NManager.Translate("Server.ServerInfo.SaveDatabase",
                    Math.Round(t, 2).ToString(CultureInfo.InvariantCulture)));
            }
            catch (Exception e)
            {
                logger.Error("An error occurred while saving the database", e);
            }
            finally
            {
                foreach (var (uid, stamp) in snapshot)
                    if (_dirty.TryGetValue(uid, out var now) && now == stamp)
                        _dirty.TryRemove(uid, out _);
            }

            LastSaveTick = DateTime.UtcNow.Ticks;
        }
    }

    // DO NOT DEL ReSharper save database from cache
    public static void SaveDatabaseType<T>(T instance) where T : BaseDatabaseDataHelper, new()
    {
        try
        {
            if (instance is KianaBH.Database.Player.PlayerData player) player.EnforceResourceLocks();
            sqlSugarScope?.Updateable(instance).ExecuteCommand();
        }
        catch (Exception e)
        {
            logger.Error("An error occurred while saving the database", e);
        }
    }
}