using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Player;

/// <summary>徽章佩戴 / 卸下 / 收藏（451 → 452）。</summary>
public class PacketMedalOpRsp : BasePacket
{
    public PacketMedalOpRsp(MedalOpType op, MedalOpRsp.Types.Retcode retcode, uint onId, uint offId)
        : base(CmdIds.MedalOpRsp)
    {
        var proto = new MedalOpRsp
        {
            Retcode = retcode,
            Op = op,
            OnId = onId,
            OffId = offId
        };

        SetData(proto);
    }
}
