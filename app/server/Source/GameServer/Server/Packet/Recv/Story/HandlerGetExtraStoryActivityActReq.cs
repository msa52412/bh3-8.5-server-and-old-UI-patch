using KianaBH.Data;
using KianaBH.GameServer.Server.Packet.Send.Story;
using KianaBH.KcpSharp;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Server.Packet.Recv.Story;

/// <summary>
/// 233 / 234 —— 编年史「某个章节下的活动（act）列表」。
/// 点章节卡片后客户端发这个包，参考 7.0 server-v2 GetExtraStoryActivityActReqHandler：
/// 章节 → 区域（ExtraStoryArea.chapterId）→ act（ExtraStoryAct.areaId），时间窗与 232 保持一致。
/// </summary>
[Opcode(CmdIds.GetExtraStoryActivityActReq)]
public class HandlerGetExtraStoryActivityActReq : Handler
{
    private static readonly Logger Log = new("ExtraStory");

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = GetExtraStoryActivityActReq.Parser.ParseFrom(data);

        var rsp = new GetExtraStoryActivityActRsp
        {
            Retcode = GetExtraStoryActivityActRsp.Types.Retcode.Succ
        };

        var areaIds = GameData.ExtraStoryAreaData.Values
            .Where(a => a.ChapterId == req.ChapterId)
            .Select(a => a.AreaId)
            .ToHashSet();

        foreach (var act in GameData.ExtraStoryActData.Values
                     .Where(a => areaIds.Contains(a.AreaId))
                     .OrderBy(a => a.ActId))
        {
            rsp.ActList.Add(new ExtraStoryAct
            {
                ActId = act.ActId,
                BeginTime = PacketGetExtraStoryDataRsp.BeginTime,
                EndTime = PacketGetExtraStoryDataRsp.EndTime
            });
        }

        Log.Info($"[ExtraStory] ActivityAct chapter={req.ChapterId} areas={areaIds.Count} acts={rsp.ActList.Count}");

        var pkt = new BasePacket((ushort)CmdIds.GetExtraStoryActivityActRsp);
        pkt.SetData(rsp);
        await connection.SendPacket(pkt);
    }
}
