using KianaBH.Data;
using KianaBH.GameServer.Game.Abyss;
using KianaBH.GameServer.Game.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;
using KianaBH.Util;
using KianaBH.Util.Extensions;

namespace KianaBH.GameServer.Server.Packet.Send.Endless;

/// <summary>
/// 5203 超弦空间主界面数据（参考 7.0 UltraEndlessGetMainDataReqHandler）。
/// 由 Config/Data/ultra_endless.json 控制：
///   site_groups         下发的站点（按组号解析四关链，默认 [110]）
///   schedule_id         排期号（0=默认 1028）
///   group_level         段位覆盖（0=存档）
///   dynamic_hard_level  扰动覆盖（null=存档）
/// 每个站点的 floor_list[].max_score 填玩家在该层的最高分（UltraEndlessState 存档），
/// 否则客户端地图进度条恒为 0。
/// </summary>
public class PacketUltraEndlessGetMainDataRsp : BasePacket
{
    private static readonly Logger Log = new("Ultra");

    public PacketUltraEndlessGetMainDataRsp(PlayerInstance player) : base(CmdIds.UltraEndlessGetMainDataRsp)
    {
        var data = player.Data;
        uint scheduleId = UltraEndlessState.EffectiveScheduleId;
        uint groupLevel = UltraTuning.ResolveGroupLevel((uint)data.Abyss.GroupLevel);
        uint cupNum = CupForLevel(groupLevel);
        uint hardLevel = UltraTuning.DynamicHardLevel ?? (uint)data.Abyss.DynamicHard;
        uint now = (uint)Extensions.GetUnixSec();

        UltraEndlessState state = UltraEndlessState.Get(data.Uid);
        uint totalScore = state.TotalScore();
        List<Data.Excel.UltraEndlessSiteExcel> sites = UltraEndlessSites.Active();

        var proto = new UltraEndlessGetMainDataRsp
        {
            ScheduleId = scheduleId,
            GroupLevel = groupLevel,
            TopGroupLevel = 9,
            CupNum = cupNum,
            DynamicHardLevel = hardLevel,
            MainData = new UltraEndlessMainData
            {
                ScheduleId = scheduleId,
                // 生效/开始时间也给当前时间（原来 effect_time 未赋值=0，客户端会显示成 1970）
                EffectTime = now,
                BeginTime = now,
                // 结束时间动态 = 当前时间 + 7 天（防止过期）
                EndTime = now + 3600 * 24 * 7,
                CloseTime = now + 3600 * 24 * 7 + 1200,
                CurSeasonId = 1u
            },
            EndlessPlayerList =
            {
                new UltraEndlessPlayer
                {
                    Uid = (uint)data.Uid,
                    GroupLevel = groupLevel,
                    CupNum = cupNum,
                    MaxStageScore = totalScore
                }
            },
            BriefDataList =
            {
                new PlayerFriendBriefData
                {
                    Uid = (uint)data.Uid,
                    Nickname = data.Name,
                    Level = (uint)data.Level,
                }
            },
            LastSettleInfo = new UltraEndlessSettleInfo
            {
                CupNum = 280,
                CupNumAfterScheduleSettle = 280,
                CupNumAfterSeasonSettle = 380,
                CupNumBefore = 380,
                CupNumBeforeSeasonSettle = 380,
                GroupLevel = 3,
                GroupMemberNum = 20,
                MmrScore = 974,
                Rank = 20,
                ScheduleId = 3426
            },
        };

        foreach (var siteData in sites)
        {
            var site = new UltraEndlessSite { SiteId = (uint)siteData.SiteID };
            if (GameData.UltraEndlessFloorData.TryGetValue(siteData.StageID, out var floors))
            {
                foreach (var f in floors)
                {
                    site.FloorList.Add(new UltraEndlessFloor
                    {
                        Floor = (uint)f.FloorID,
                        MaxScore = state.FloorScore((uint)siteData.SiteID, (uint)f.FloorID)
                    });
                }
            }
            proto.MainData.SiteList.Add(site);
        }

        SetData(proto);
        Log.Info($"[Ultra] 5203 GetMainData uid={data.Uid} schedule={scheduleId} " +
                 $"level={groupLevel} cup={cupNum} hard={hardLevel} groups=[{string.Join(",", UltraTuning.EffectiveSiteGroups)}] " +
                 $"sites=[{string.Join(",", sites.Select(s => s.SiteID))}] selfScore={totalScore}");
    }

    /// <summary>段位 → 杯数（与 PlayerData.GetCupNum 同一套公式，但用 GM 覆盖后的段位）。</summary>
    public static uint CupForLevel(uint groupLevel)
    {
        if (groupLevel > 6u) return (groupLevel - 6u) * 367u + 900u;
        if (groupLevel > 1u) return (groupLevel - 2u) * 200u + 100u;
        return 0u;
    }
}
