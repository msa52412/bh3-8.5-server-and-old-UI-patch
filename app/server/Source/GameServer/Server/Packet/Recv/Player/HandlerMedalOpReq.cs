using KianaBH.Database.Player;
using KianaBH.GameServer.Game.Player;
using KianaBH.GameServer.Server.Packet.Send.Player;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Server.Packet.Recv.Player;

/// <summary>
/// 徽章佩戴 / 替换 / 卸下 / 收藏（451 → 452），参考 7.0 MedalOpReqHandler。
/// 账号一律取会话里的 uid，不信任客户端传来的账号信息。
/// 成功后补发主数据（佩戴/卸下）或 450（收藏），让界面立刻跟上；失败原样回 retcode。
/// </summary>
[Opcode(CmdIds.MedalOpReq)]
public class HandlerMedalOpReq : Handler
{
    private static readonly Logger Log = new("Medal");

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = MedalOpReq.Parser.ParseFrom(data);
        PlayerInstance player = connection.Player!;
        uint uid = (uint)player.Data.Uid;

        uint onId = 0u;
        uint offId = 0u;
        MedalOpRsp.Types.Retcode ret;

        // 8.5 客户端点「装备」时 op 走 proto3 默认值 0（不序列化，只带 onId）；
        // 点卸下同理只带 offId。按字段兜底推断操作类型。
        MedalOpType op = req.Op;
        if (op == MedalOpType.None)
        {
            if (req.OnId != 0u) op = MedalOpType.MedalWear;
            else if (req.OffId != 0u) op = MedalOpType.MedalOff;
        }

        switch (op)
        {
            case MedalOpType.MedalWear:
                ret = MedalService.Wear(uid, req.OnId, req.OffId, out onId, out offId);
                break;

            case MedalOpType.MedalOff:
                ret = MedalService.Off(uid, req.OffId, out onId, out offId);
                break;

            case MedalOpType.MedalFavoriteOn:
            case MedalOpType.MedalFavoriteOff:
                uint favId = req.OnId != 0u ? req.OnId : req.OffId;
                bool on = op == MedalOpType.MedalFavoriteOn;
                ret = MedalService.SetFavorite(uid, favId, on, out uint resultId);
                if (on) onId = resultId;
                else offId = resultId;
                break;

            default:
                Log.Warn($"[Medal] 未知操作 uid={uid} reqOp={(int)req.Op} on={req.OnId} off={req.OffId}");
                ret = MedalOpRsp.Types.Retcode.Fail;
                break;
        }

        Log.Info($"[Medal] uid={uid} reqOp={(int)req.Op} op={(int)op} req(on={req.OnId},off={req.OffId})" +
                 $" -> ret={(int)ret} on={onId} off={offId}");

        await connection.SendPacket(new PacketMedalOpRsp(op, ret, onId, offId));

        if (ret != MedalOpRsp.Types.Retcode.Succ) return;

        if (op is MedalOpType.MedalWear or MedalOpType.MedalOff)
        {
            // 补发完整主数据（含 OnMedalId + OnMedal），刷新或重登后仍显示已佩戴
            await connection.SendPacket(new PacketGetMainDataRsp(player));
        }
        else
        {
            // 收藏状态变化：补发 450 让列表星标刷新
            await connection.SendPacket(new PacketGetMedalDataRsp(uid));
        }
    }
}
