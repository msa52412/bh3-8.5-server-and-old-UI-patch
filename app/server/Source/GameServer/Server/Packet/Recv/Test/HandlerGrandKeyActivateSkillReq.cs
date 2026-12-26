using KianaBH.Database.Player;
using KianaBH.GameServer.Server.Packet.Recv.GodWar;
using KianaBH.GameServer.Server.Packet.Send.Test;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Server.Packet.Recv.Test;

/// <summary>
/// 759 神之键激活技能（开启，参考 7.0 GrandKeyActivateSkillReqHandler）。
/// 客户端发来的 last_time 是时长（秒），写档时换算成绝对到期时间并同步到 EndTime。
/// 8.5 客户端页面收到 760 的处理器只做 SetCurrentMode()（用本地模型重绘界面），
/// 所以必须先推一份最新 507 更新模型、再回 760，否则界面要重进页面才显示生效。
/// </summary>
[Opcode(CmdIds.GrandKeyActivateSkillReq)]
public class HandlerGrandKeyActivateSkillReq : Handler
{
    private static readonly Logger Log = new("GrandKey");

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = GrandKeyActivateSkillReq.Parser.ParseFrom(data);
        uint uid = GrandKeyHandlerUtil.Uid(connection);
        List<uint> weapons = GrandKeyHandlerUtil.OwnedWeapons(connection);

        GrandKeyActivateSkillRsp.Types.Retcode ret = GrandKeyService.ActivateSkill(uid, req.KeyList, weapons);
        Log.Info($"[GrandKey] ActivateSkill uid={uid} count={req.KeyList.Count} -> ret={(int)ret} "
            + string.Join(",", req.KeyList.Select(s => $"{s.KeyId}:sk{s.SkillId}/last{s.LastTime}")));
        if (ret == GrandKeyActivateSkillRsp.Types.Retcode.Succ)
        {
            // 先刷新本地模型（507），再回 760 触发页面 SetCurrentMode 立即重绘
            await GrandKeyHandlerUtil.PushMainInfo(connection);
        }
        await connection.SendPacket(new PacketGrandKeyActivateSkillRsp(ret));
    }
}
