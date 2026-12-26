using KianaBH.GameServer.Game.Adventure;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Adventure;

/// <summary>
/// 3900 → 3901：家园小队数据（参考 7.0 GetAdventureGroupReqHandler）。
/// 关键：旧字段 OldLevel(tag 2) 与当前等级 Level(tag 18) 同时下发同一等级，
/// 只写 tag 2 客户端仍显示 1 级（7.0 已踩过这个坑）。
/// </summary>
public class PacketGetAdventureGroupRsp : BasePacket
{
    public PacketGetAdventureGroupRsp(uint uid) : base(CmdIds.GetAdventureGroupRsp)
    {
        uint level = AdventureGroupService.LevelFor(uid);

        var proto = new GetAdventureGroupRsp
        {
            Retcode = GetAdventureGroupRsp.Types.Retcode.Succ,
            OldLevel = level,
            OldBadge = 0u,
            Level = level,
            Badge = 0u,
            ExtraBadgeCostNum = 0u,
            Grain = 0u,
            HasTakeRewardLevel = 0u,
            NextScoinAddTime = 0u,
            StorageScoin = 0u,
            StorageStamina = 0u,
            TodayResetQuestNum = 0u
        };

        SetData(proto);
    }
}
