using KianaBH.GameServer.Game.OpenWorld;
using KianaBH.GameServer.Game.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.OpenWorld;

public class PacketGetNewOpenworldRsp : BasePacket
{
    public PacketGetNewOpenworldRsp(PlayerInstance player, OpenworldDataType dtype = OpenworldDataType.OpenworldDataAll)
        : base(CmdIds.GetNewOpenworldRsp)
    {
        SetData(OwOpenWorld70.BuildNewOpenworldRsp(player, dtype));
    }
}
