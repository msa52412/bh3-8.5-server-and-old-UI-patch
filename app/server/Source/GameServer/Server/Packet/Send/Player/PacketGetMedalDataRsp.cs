using KianaBH.Database.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Player;

/// <summary>
/// 收藏 → 勋章（449 → 450）。
/// 参考 7.0 GetMedalDataReqHandler：返回 8.5 客户端勋章全表（132 枚）且全部视为已拥有，
/// 永久 EndTime=0，限时勋章用账号持久化的 now+999 天截止时间；IsAll=true。
/// </summary>
public class PacketGetMedalDataRsp : BasePacket
{
    public PacketGetMedalDataRsp(uint uid) : base(CmdIds.GetMedalDataRsp)
    {
        var proto = new GetMedalDataRsp
        {
            Retcode = GetMedalDataRsp.Types.Retcode.Succ,
            IsAll = true,
            MedalList = { MedalService.AllMedals(uid) }
        };

        SetData(proto);
    }
}
