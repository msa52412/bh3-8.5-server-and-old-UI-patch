using KianaBH.Database.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.GodWar;

/// <summary>
/// 506 → 507：神之键主数据（参考 7.0 GrandKeyReqHandler）。
/// 返回存档里的全部神之键（列表里出现即已解锁），等级/超限/技能由 GrandKeyService.Sync 按配置拉满。
/// </summary>
public class PacketGetGrandKeyRsp : BasePacket
{
    public PacketGetGrandKeyRsp(uint uid, IReadOnlyCollection<uint>? ownedWeapons) : base(CmdIds.GetGrandKeyRsp)
    {
        SetData(GrandKeyService.BuildRsp(uid, ownedWeapons));
    }
}
