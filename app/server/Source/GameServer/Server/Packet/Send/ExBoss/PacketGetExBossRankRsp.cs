using KianaBH.GameServer.Game.ExBoss;
using KianaBH.GameServer.Game.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.ExBoss;

public class PacketGetExBossRankRsp : BasePacket
{
    public PacketGetExBossRankRsp(PlayerInstance player, uint bossId, uint rankId) : base(CmdIds.GetExBossRankRsp)
    {
        SetData(ExBossService.GetRank((uint)player.Uid, bossId, rankId));
    }
}
