using KianaBH.GameServer.Game.ExBoss;
using KianaBH.GameServer.Game.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.ExBoss;

public class PacketGetExBossInfoRsp : BasePacket
{
    public PacketGetExBossInfoRsp(PlayerInstance player) : base(CmdIds.GetExBossInfoRsp)
    {
        SetData(ExBossService.GetInfo((uint)player.Uid));
    }
}
