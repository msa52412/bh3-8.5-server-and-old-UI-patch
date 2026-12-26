using KianaBH.Database.Player;
using KianaBH.GameServer.Server.Packet.Send.GodWar;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Server.Packet.Recv.GodWar;

/// <summary>763 神之键换技能（参考 7.0 GrandKeySetSkillReqHandler）。</summary>
[Opcode(CmdIds.GrandKeySetSkillReq)]
public class HandlerGrandKeySetSkillReq : Handler
{
    private static readonly Logger Log = new("GrandKey");

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = GrandKeySetSkillReq.Parser.ParseFrom(data);
        uint uid = GrandKeyHandlerUtil.Uid(connection);
        List<uint> weapons = GrandKeyHandlerUtil.OwnedWeapons(connection);

        GrandKeySetSkillRsp.Types.Retcode ret = GrandKeyService.SetSkill(uid, req.KeyList, weapons);
        Log.Info($"[GrandKey] SetSkill uid={uid} count={req.KeyList.Count} -> ret={(int)ret}");
        await connection.SendPacket(new PacketGrandKeySetSkillRsp(ret));
        if (ret == GrandKeySetSkillRsp.Types.Retcode.Succ)
        {
            await GrandKeyHandlerUtil.PushMainInfo(connection);
        }
    }
}
