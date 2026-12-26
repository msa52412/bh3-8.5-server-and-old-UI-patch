using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.ExBoss;

public class PacketExBossSweepRsp : BasePacket
{
    public PacketExBossSweepRsp(ExBossSweepRsp proto) : base(CmdIds.ExBossSweepRsp)
    {
        SetData(proto);
    }
}
