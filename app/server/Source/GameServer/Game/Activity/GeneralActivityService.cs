namespace KianaBH.GameServer.Game.Activity;

/// <summary>
/// 通用活动（GeneralActivity，4003/4004 排期 + 4005/4006 主数据）的下发范围与时间窗。
///
/// 参考 7.0 服务端 GeneralActivityService：
///   * 客户端 GeneralActivityModule 用 4004 的排期建「activityId -> 时间窗」字典，
///     活动入口开不开、按钮显不显示「未开启」都看这里有没有该活动的排期；
///   * 4004 的 ScheduleId 必须和 4006 的 ScheduleId 一一对应（下标 + 1）；
///   * 按玩家等级过滤掉 MaxLevel 不足的旧活动（避免满级号多出一堆「未开启/已结束」空卡）。
/// 这里直接读 8.5 的 GeneralActivity.json（GameData.GeneralActivityData）。
/// </summary>
public static class GeneralActivityService
{
    /// <summary>周循环窗口：填满一周 604800 秒才是全周开放（填 0 会变成永远「准备中」）。</summary>
    public const uint DayWindowSeconds = 604800u;

    public static uint BeginTime => (uint)Math.Max(0, Now - 86400);
    public static uint EndTime => (uint)(Now + 30L * 86400);
    public static uint SettleTime => EndTime;

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>要下发排期的活动 id（升序；下标 + 1 = schedule_id）。</summary>
    public static List<uint> TargetActivityIds(uint playerLevel = 0u)
    {
        var ids = new List<uint>();
        foreach (var row in KianaBH.Data.GameData.GeneralActivityData.Values)
        {
            uint id = row.AcitivityID;
            if (id == 0u) continue;
            if (playerLevel > 0u)
            {
                if (row.MinLevel > 0u && playerLevel < row.MinLevel) continue;
                if (row.MaxLevel > 0u && playerLevel > row.MaxLevel) continue;
            }
            ids.Add(id);
        }

        // 原实现固定下发 50000006，这里保证一定在列表里
        if (!ids.Contains(50000006u)) ids.Add(50000006u);

        ids.Sort();
        return ids;
    }

    /// <summary>该活动在排期列表里的 schedule_id；不在列表里回 0。</summary>
    public static uint ScheduleIdOf(uint activityId, uint playerLevel)
    {
        int idx = TargetActivityIds(playerLevel).IndexOf(activityId);
        return idx < 0 ? 0u : (uint)(idx + 1);
    }
}
