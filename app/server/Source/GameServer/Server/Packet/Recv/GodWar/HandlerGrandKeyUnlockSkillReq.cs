using KianaBH.GameServer.Server.Packet.Send.GodWar;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.GodWar;

/// <summary>765 神之键解锁技能：本地服等级/超限拉满后技能自动解锁，直接回 SUCC。</summary>
[Opcode(CmdIds.GrandKeyUnlockSkillReq)]
public class HandlerGrandKeyUnlockSkillReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        _ = GrandKeyUnlockSkillReq.Parser.ParseFrom(data);
        await connection.SendPacket(new PacketGrandKeyUnlockSkillRsp(GrandKeyUnlockSkillRsp.Types.Retcode.Succ));
    }
}
