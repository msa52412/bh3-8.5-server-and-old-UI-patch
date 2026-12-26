using KianaBH.Proto;
using SqlSugar;

namespace KianaBH.Database.Player;

/// <summary>
/// 勋章（Medal）装备 / 收藏 / 全量列表 —— 参考 7.0 服务端 MedalService 移植到 8.5。
///
/// 8.5 客户端勋章表共 132 枚（2026-12-20 热 hook 客户端 NHJDDHNCAEO 字典实测，
/// 原始 dump 见 re/work/meta85/_medal_ids_dump_85.json）：
///   * 101001..101170 去掉 39 个空号 = 131 枚，另加 8.5 特有的 104001；
///   * 其中 20 枚限时（timeType=2），其余 112 枚永久；
///   * 客户端界面显示 130 枚（show=1）：101142 为 show=0，104001 不参与计数。
///
/// 本地服策略（同 7.0）：表里有 = 已拥有。永久 EndTime=0；限时勋章在账号首次取数时
/// 生成 now+999 天的截止时间并落库，之后不再续期。
///
/// 8.5 协议要点（与 7.0 的差别）：
///   * Medal 多了 IsFavorite(tag 4)；MedalOpType 多了 FavoriteOn=3 / FavoriteOff=4；
///   * 数据走 8.5 的 SqlSugar 表（照 WarshipSettings 的写法），改动后 MarkDirty 由落盘线程刷库。
/// </summary>
[SugarTable("MedalSettings")]
public class MedalSettingsData : BaseDatabaseDataHelper
{
    /// <summary>当前佩戴的勋章 id；0 = 未佩戴。</summary>
    public int OnMedalId { get; set; }

    /// <summary>限时勋章共用的截止时间（Unix 秒）；首次取数时生成，之后不再变。</summary>
    public long LimitedEndTime { get; set; }

    /// <summary>收藏（星标）的勋章 id 列表。</summary>
    [SugarColumn(IsJson = true)] public List<int> FavoriteIds { get; set; } = [];
}

public static class MedalService
{
    /// <summary>限时勋章发放天数（本地服策略，同 7.0）。</summary>
    public const int LimitedDays = 999;

    private static readonly object Sync = new();

    /// <summary>永久勋章（timeType=1，含 104001）。</summary>
    private static readonly uint[] PermanentIds =
    [
        101001, 101002, 101008, 101009, 101010, 101011, 101012, 101014, 101015, 101016,
        101017, 101022, 101024, 101025, 101026, 101027, 101028, 101029, 101034, 101035,
        101040, 101042, 101043, 101046, 101047, 101049, 101050, 101052, 101057, 101058,
        101059, 101060, 101064, 101065, 101066, 101067, 101072, 101073, 101074, 101075,
        101078, 101084, 101085, 101088, 101089, 101090, 101091, 101096, 101098, 101099,
        101100, 101102, 101103, 101104, 101105, 101106, 101107, 101108, 101109, 101110,
        101111, 101112, 101113, 101114, 101115, 101116, 101117, 101118, 101120, 101122,
        101123, 101124, 101125, 101126, 101127, 101128, 101129, 101130, 101132, 101133,
        101134, 101135, 101136, 101137, 101138, 101139, 101140, 101141, 101142, 101143,
        101144, 101145, 101146, 101147, 101148, 101150, 101151, 101152, 101156, 101157,
        101158, 101159, 101160, 101161, 101162, 101163, 101164, 101165, 101167, 101168,
        101170, 104001,
    ];

    /// <summary>限时勋章（timeType=2，共 20 枚）。</summary>
    private static readonly uint[] LimitedIds =
    [
        101019, 101020, 101030, 101031, 101032, 101036, 101053, 101069, 101071, 101077,
        101079, 101083, 101092, 101093, 101094, 101119, 101121, 101131, 101149, 101169,
    ];

    /// <summary>全表（升序，132 枚）。</summary>
    private static readonly uint[] AllIds =
    [
        101001, 101002, 101008, 101009, 101010, 101011, 101012, 101014, 101015, 101016,
        101017, 101019, 101020, 101022, 101024, 101025, 101026, 101027, 101028, 101029,
        101030, 101031, 101032, 101034, 101035, 101036, 101040, 101042, 101043, 101046,
        101047, 101049, 101050, 101052, 101053, 101057, 101058, 101059, 101060, 101064,
        101065, 101066, 101067, 101069, 101071, 101072, 101073, 101074, 101075, 101077,
        101078, 101079, 101083, 101084, 101085, 101088, 101089, 101090, 101091, 101092,
        101093, 101094, 101096, 101098, 101099, 101100, 101102, 101103, 101104, 101105,
        101106, 101107, 101108, 101109, 101110, 101111, 101112, 101113, 101114, 101115,
        101116, 101117, 101118, 101119, 101120, 101121, 101122, 101123, 101124, 101125,
        101126, 101127, 101128, 101129, 101130, 101131, 101132, 101133, 101134, 101135,
        101136, 101137, 101138, 101139, 101140, 101141, 101142, 101143, 101144, 101145,
        101146, 101147, 101148, 101149, 101150, 101151, 101152, 101156, 101157, 101158,
        101159, 101160, 101161, 101162, 101163, 101164, 101165, 101167, 101168, 101169,
        101170, 104001,
    ];

    private static readonly HashSet<uint> AllSet = [.. AllIds];
    private static readonly HashSet<uint> LimitedSet = [.. LimitedIds];

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public static bool IsOwned(uint medalId) => AllSet.Contains(medalId);

    public static bool IsLimited(uint medalId) => LimitedSet.Contains(medalId);

    /// <summary>取（或补）账号的勋章记录；首次访问时顺手生成限时截止时间。</summary>
    public static MedalSettingsData GetOrCreate(uint uid)
    {
        lock (Sync)
        {
            MedalSettingsData row = DatabaseHelper.GetInstanceOrCreateNew<MedalSettingsData>((int)uid);
            row.FavoriteIds ??= [];
            if (row.LimitedEndTime <= 0)
            {
                row.LimitedEndTime = Now + LimitedDays * 86400L;
                DatabaseHelper.MarkDirty((int)uid);
            }
            return row;
        }
    }

    private static bool IsExpired(MedalSettingsData row, uint medalId)
        => IsLimited(medalId) && row.LimitedEndTime <= Now;

    private static Medal ToProto(MedalSettingsData row, uint medalId)
        => new()
        {
            Id = medalId,
            EndTime = IsLimited(medalId) ? (uint)Math.Max(0, row.LimitedEndTime) : 0u,
            ExtraParam = 0,
            IsFavorite = row.FavoriteIds.Contains((int)medalId)
        };

    /// <summary>450 用的完整列表：全表 132 枚都算拥有（本地服策略）。</summary>
    public static List<Medal> AllMedals(uint uid)
    {
        MedalSettingsData row = GetOrCreate(uid);
        return AllIds.Select(id => ToProto(row, id)).ToList();
    }

    /// <summary>主数据 OnMedal（tag 43）下发的佩戴勋章结构体；未佩戴/过期返回 null。</summary>
    public static Medal? CurrentMedal(uint uid)
    {
        MedalSettingsData row = GetOrCreate(uid);
        uint onId = (uint)row.OnMedalId;
        if (onId == 0u || !IsOwned(onId) || IsExpired(row, onId)) return null;
        return ToProto(row, onId);
    }

    /// <summary>主数据旧字段 OnMedalId（tag 24）。</summary>
    public static uint Current(uint uid) => CurrentMedal(uid)?.Id ?? 0u;

    /// <summary>佩戴 / 替换。规则同 7.0：off_id 非 0 必须等于当前佩戴；重复佩戴成功且 off=0。</summary>
    public static MedalOpRsp.Types.Retcode Wear(uint uid, uint onId, uint offId, out uint resultOn, out uint resultOff)
    {
        resultOn = 0u;
        resultOff = 0u;
        lock (Sync)
        {
            MedalSettingsData row = GetOrCreate(uid);
            uint current = (uint)row.OnMedalId;

            if (offId != 0u && offId != current) return MedalOpRsp.Types.Retcode.OffIdError;
            if (onId == 0u) return MedalOpRsp.Types.Retcode.Fail;

            if (onId == current)
            {
                resultOn = onId;
                return MedalOpRsp.Types.Retcode.Succ;
            }

            if (!IsOwned(onId)) return MedalOpRsp.Types.Retcode.NoOwn;
            if (IsExpired(row, onId)) return MedalOpRsp.Types.Retcode.Expired;

            row.OnMedalId = (int)onId;
            DatabaseHelper.MarkDirty((int)uid);
            resultOn = onId;
            resultOff = current;
            return MedalOpRsp.Types.Retcode.Succ;
        }
    }

    /// <summary>卸下。本来就没戴按幂等成功处理。</summary>
    public static MedalOpRsp.Types.Retcode Off(uint uid, uint offId, out uint resultOn, out uint resultOff)
    {
        resultOn = 0u;
        resultOff = 0u;
        lock (Sync)
        {
            MedalSettingsData row = GetOrCreate(uid);
            uint current = (uint)row.OnMedalId;
            if (current == 0u) return MedalOpRsp.Types.Retcode.Succ;
            if (offId != 0u && offId != current) return MedalOpRsp.Types.Retcode.OffIdError;

            row.OnMedalId = 0;
            DatabaseHelper.MarkDirty((int)uid);
            resultOff = current;
            return MedalOpRsp.Types.Retcode.Succ;
        }
    }

    /// <summary>8.5 新增：收藏 / 取消收藏（op=3/4）。</summary>
    public static MedalOpRsp.Types.Retcode SetFavorite(uint uid, uint medalId, bool on, out uint resultId)
    {
        resultId = 0u;
        lock (Sync)
        {
            MedalSettingsData row = GetOrCreate(uid);
            if (medalId == 0u || !IsOwned(medalId)) return MedalOpRsp.Types.Retcode.NoOwn;
            if (IsExpired(row, medalId)) return MedalOpRsp.Types.Retcode.Expired;

            if (on)
            {
                if (!row.FavoriteIds.Contains((int)medalId)) row.FavoriteIds.Add((int)medalId);
            }
            else
            {
                row.FavoriteIds.Remove((int)medalId);
            }
            DatabaseHelper.MarkDirty((int)uid);
            resultId = medalId;
            return MedalOpRsp.Types.Retcode.Succ;
        }
    }
}
