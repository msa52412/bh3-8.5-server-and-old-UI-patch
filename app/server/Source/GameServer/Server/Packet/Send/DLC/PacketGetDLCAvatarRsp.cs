using KianaBH.GameServer.Game.OpenWorld;
using KianaBH.GameServer.Game.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.DLC;

public class PacketGetDLCAvatarRsp : BasePacket
{
    public PacketGetDLCAvatarRsp(PlayerInstance player) : base(CmdIds.GetDLCAvatarRsp)
    {
        SetData(OwOpenWorld70.BuildDlcAvatarRsp(player));
    }
}
