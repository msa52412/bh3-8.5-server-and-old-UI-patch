using System.Collections.Concurrent;
using KianaBH.Util;
using Newtonsoft.Json;

namespace KianaBH.GameServer.Game.Abyss;

/// <summary>
/// 超弦空间（UltraEndless）的分数存档（参考 7.0 的 UltraEndlessState，精简为 8.5 需要的部分）。
///
/// 客户端 5206 ReportSiteFloorReq 每打完一层上报 (site_id, floor, score)，
/// 5203 GetMainDataRsp 的 floor_list[].max_score 必须回「该层历史最高分」，
/// 否则客户端 GetSiteScore 恒为 0、地图进度条一直是空的，排行榜也没有真实分数。
///
/// 落盘 Config/Data/ultra_endless_state.json（键 = uid）；换期（EffectiveScheduleId 变化）
/// 时该玩家旧分数自动清空。GM「清空记录」/ 换组号时调用 Reset / ResetAll。
/// </summary>
public sealed class UltraEndlessState
{
    private static readonly Logger Log = new("Ultra");
    private static readonly ConcurrentDictionary<int, UltraEndlessState> Store = new();

    // ---- 落盘 ----
    private static readonly object FileGate = new();
    private static bool _loaded;

    private static string StatePath =>
        Path.Combine(ConfigManager.Config.Path.DataPath, "ultra_endless_state.json");

    private sealed class Dto
    {
        public uint ScheduleId { get; set; }
        public Dictionary<uint, Dictionary<uint, uint>> Sites { get; set; } = new();
    }

    public readonly object Gate = new();
    public int Uid;
    public uint ScheduleId;
    /// <summary>siteId → floorId → 该层历史最高分</summary>
    public readonly Dictionary<uint, Dictionary<uint, uint>> BestScores = new();

    public static uint EffectiveScheduleId => UltraTuning.EffectiveScheduleId;

    public static UltraEndlessState Get(int uid)
    {
        EnsureLoaded();
        UltraEndlessState state = Store.GetOrAdd(uid,
            _ => new UltraEndlessState { Uid = uid, ScheduleId = EffectiveScheduleId });
        uint scheduleId = EffectiveScheduleId;
        bool cleared = false;
        lock (state.Gate)
        {
            // 换期 = 换赛季，旧分数清掉（改 ultra_endless.json 的 schedule_id 即可换期）
            if (state.ScheduleId != scheduleId)
            {
                Log.Info($"[Ultra] uid={uid} 换期 {state.ScheduleId} -> {scheduleId}，清空旧分数");
                state.ScheduleId = scheduleId;
                state.BestScores.Clear();
                cleared = true;
            }
        }
        if (cleared) Persist();
        return state;
    }

    public static bool Find(int uid, out UltraEndlessState state)
    {
        EnsureLoaded();
        return Store.TryGetValue(uid, out state!);
    }

    public uint FloorScore(uint siteId, uint floor)
    {
        lock (Gate)
        {
            return BestScores.TryGetValue(siteId, out var floors) && floors.TryGetValue(floor, out uint s) ? s : 0u;
        }
    }

    public uint SiteScore(uint siteId)
    {
        lock (Gate)
        {
            return BestScores.TryGetValue(siteId, out var floors) ? floors.Values.Aggregate(0u, (a, b) => a + b) : 0u;
        }
    }

    public uint TotalScore()
    {
        lock (Gate)
        {
            uint total = 0u;
            foreach (var site in BestScores.Values)
                foreach (uint score in site.Values)
                    total += score;
            return total;
        }
    }

    public uint MaxStageScore()
    {
        lock (Gate)
        {
            uint max = 0u;
            foreach (var site in BestScores.Values)
                foreach (uint score in site.Values)
                    if (score > max) max = score;
            return max;
        }
    }

    /// <summary>记一层分数（只保留历史最高）。返回是否刷新了最高分。</summary>
    public bool Report(uint siteId, uint floor, uint score)
    {
        lock (Gate)
        {
            if (!BestScores.TryGetValue(siteId, out var floors))
            {
                floors = new Dictionary<uint, uint>();
                BestScores[siteId] = floors;
            }
            if (floors.TryGetValue(floor, out uint old) && old >= score) return false;
            floors[floor] = score;
            return true;
        }
    }

    // ------------------------------------------------------------------ 清空

    public static bool Reset(int uid)
    {
        EnsureLoaded();
        bool removed = Store.TryRemove(uid, out _);
        Persist();
        Log.Info($"[Ultra] Reset uid={uid} removed={removed}");
        return removed;
    }

    public static int ResetAll()
    {
        EnsureLoaded();
        int removed = 0;
        foreach (int uid in Store.Keys.ToList())
            if (Store.TryRemove(uid, out _)) removed++;
        Persist();
        Log.Info($"[Ultra] ResetAll removed={removed}");
        return removed;
    }

    // ------------------------------------------------------------------ 落盘

    private static void EnsureLoaded()
    {
        if (_loaded) return;
        lock (FileGate)
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                if (!File.Exists(StatePath)) return;
                var raw = JsonConvert.DeserializeObject<Dictionary<string, Dto>>(File.ReadAllText(StatePath));
                if (raw == null) return;
                int count = 0;
                foreach (var pair in raw)
                {
                    if (!int.TryParse(pair.Key, out int uid) || pair.Value == null) continue;
                    var st = new UltraEndlessState
                    {
                        Uid = uid,
                        ScheduleId = pair.Value.ScheduleId
                    };
                    foreach (var site in pair.Value.Sites ?? [])
                    {
                        if (site.Value == null) continue;
                        st.BestScores[site.Key] = new Dictionary<uint, uint>(site.Value);
                    }
                    Store[uid] = st;
                    count++;
                }
                Log.Info($"[Ultra] loaded ultra_endless_state.json -> {count} uid(s)");
            }
            catch (Exception ex)
            {
                Log.Warn("[Ultra] load ultra_endless_state.json failed: " + ex.Message);
            }
        }
    }

    public static void Persist()
    {
        EnsureLoaded();
        lock (FileGate)
        {
            try
            {
                var raw = new Dictionary<string, Dto>();
                foreach (var kv in Store)
                {
                    var st = kv.Value;
                    var sites = new Dictionary<uint, Dictionary<uint, uint>>();
                    lock (st.Gate)
                    {
                        foreach (var site in st.BestScores)
                            sites[site.Key] = new Dictionary<uint, uint>(site.Value);
                    }
                    raw[kv.Key.ToString()] = new Dto
                    {
                        ScheduleId = st.ScheduleId,
                        Sites = sites
                    };
                }
                string? dir = Path.GetDirectoryName(StatePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(StatePath, JsonConvert.SerializeObject(raw, Formatting.Indented));
            }
            catch (Exception ex)
            {
                Log.Warn("[Ultra] write ultra_endless_state.json failed: " + ex.Message);
            }
        }
    }
}
