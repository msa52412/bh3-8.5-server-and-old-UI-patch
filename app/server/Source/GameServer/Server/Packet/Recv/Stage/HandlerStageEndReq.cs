using KianaBH.GameServer.Game.GodWar;
using KianaBH.GameServer.Server.Packet.Send.Stage;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Stage;

[Opcode(CmdIds.StageEndReq)]
public class HandlerStageEndReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = StageEndReq.Parser.ParseFrom(data);
        MemoryStream ms = new(req.Body.ToByteArray());
        using BinaryReader br = new(ms);
        byte[] body = br.ReadBytes((int)ms.Length);
        var reqBody = StageEndReqBody.Parser.ParseFrom(body);

        var player = connection.Player;
        int stageId = (int)reqBody.StageId;
        int endStatus = (int)reqBody.EndStatus;
        if (player != null && GodWar70Realm.IsGodWarStage(stageId))
        {
            var bodyJson = GodWarProto.ToJson(reqBody);
            var gwStatus = bodyJson.JO("god_war_status");
            if (GodWar70Realm.StageRewardPending(player, stageId, endStatus, gwStatus))
            {
                var failPkt = new BasePacket((ushort)CmdIds.StageEndRsp);
                failPkt.SetData(new StageEndRsp
                {
                    Retcode = StageEndRsp.Types.Retcode.Fail,
                    StageId = reqBody.StageId,
                    EndStatus = reqBody.EndStatus
                });
                await connection.SendPacket(failPkt);
                return;
            }
            var avatars = bodyJson.JA("avatar_list") ?? new Newtonsoft.Json.Linq.JArray();
            var (pre, post) = GodWar70Realm.OnStageEnd(player, stageId, endStatus, gwStatus,
                DateTimeOffset.UtcNow.ToUnixTimeSeconds(), avatars);
            foreach (var p in pre) await GodWar70Net.SendPush(connection, p.CmdId, p.Fields);
            await connection.SendPacket(new PacketStageEndRsp(reqBody.StageId, reqBody.EndStatus));
            foreach (var p in post) await GodWar70Net.SendPush(connection, p.CmdId, p.Fields);
            return;
        }
        await connection.SendPacket(new PacketStageEndRsp(reqBody.StageId, reqBody.EndStatus));
    }
}
