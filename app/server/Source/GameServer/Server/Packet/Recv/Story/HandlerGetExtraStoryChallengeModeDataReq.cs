using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Story;

/// <summary>
/// 502 / 503 —— 编年史章节挑战模式数据（参考 7.0 server-v2 GetExtraStoryChallengeModeDataReqHandler / 7.0apk block8）。
/// 打开编年史时客户端会对各章节（102/104/106/108/110/112...）逐个查询，原来缺 handler 报 No handler found。
/// </summary>
[Opcode(CmdIds.GetExtraStoryChallengeModeDataReq)]
public class HandlerGetExtraStoryChallengeModeDataReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = GetExtraStoryChallengeModeDataReq.Parser.ParseFrom(data);

        var rsp = new GetExtraStoryChallengeModeDataRsp
        {
            Retcode = GetExtraStoryChallengeModeDataRsp.Types.Retcode.Succ,
            ChooseDifficulty = 0u,
            IsCanReset = true,
            ChapterId = req.ChapterId
        };

        var pkt = new BasePacket((ushort)CmdIds.GetExtraStoryChallengeModeDataRsp);
        pkt.SetData(rsp);
        await connection.SendPacket(pkt);
    }
}
