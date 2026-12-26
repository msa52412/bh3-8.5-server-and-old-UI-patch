using KianaBH.Database.Player;
using KianaBH.GameServer.Server.Packet.Send.GodWar;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Server.Packet.Recv.GodWar;

[Opcode(CmdIds.GetGrandKeyReq)]
public class HandlerGetGrandKeyReq : Handler
{
    private static readonly Logger Log = new("GrandKey");

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        uint uid = GrandKeyHandlerUtil.Uid(connection);
        List<uint> weapons = GrandKeyHandlerUtil.OwnedWeapons(connection);
        GrandKeySettingsData row = GrandKeyService.GetOrCreate(uid);
        Log.Info($"[GrandKey] GetGrandKeyReq uid={uid} -> {GrandKeyService.Describe(row)}");
        await connection.SendPacket(new PacketGetGrandKeyRsp(uid, weapons));
    }
}
