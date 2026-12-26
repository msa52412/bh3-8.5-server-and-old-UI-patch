using KianaBH.Database.Player;
using KianaBH.GameServer.Server.Packet.Send.GodWar;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Server.Packet.Recv.GodWar;

/// <summary>753 神之键升级（参考 7.0 GrandKeyLevelUpReqHandler）。</summary>
[Opcode(CmdIds.GrandKeyLevelUpReq)]
public class HandlerGrandKeyLevelUpReq : Handler
{
    private static readonly Logger Log = new("GrandKey");

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = GrandKeyLevelUpReq.Parser.ParseFrom(data);
        uint uid = GrandKeyHandlerUtil.Uid(connection);
        List<uint> weapons = GrandKeyHandlerUtil.OwnedWeapons(connection);

        GrandKeyLevelUpRsp.Types.Retcode ret = GrandKeyService.LevelUp(uid, req.KeyId, weapons, out uint level);
        Log.Info($"[GrandKey] LevelUp uid={uid} key={req.KeyId} -> ret={(int)ret} level={level}");
        await connection.SendPacket(new PacketGrandKeyLevelUpRsp(ret, req.KeyId, level));

        if (ret == GrandKeyLevelUpRsp.Types.Retcode.Succ)
        {
            await GrandKeyHandlerUtil.PushMainInfo(connection);
        }
    }
}
