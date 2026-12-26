using KianaBH.GameServer.Game.OpenWorld;
using KianaBH.GameServer.Game.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.DLC;

public class PacketGetDLCRsp : BasePacket
{
    public PacketGetDLCRsp(PlayerInstance player) : base(CmdIds.GetDLCRsp)
    {
        SetData(OwOpenWorld70.BuildDlcRsp(player));
    }
}
