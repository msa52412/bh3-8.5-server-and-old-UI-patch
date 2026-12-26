using KianaBH.Data;
using KianaBH.Database;
using KianaBH.GameServer.Server.Packet.Send.Player;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Player;

/// <summary>
/// 更换头像。对齐 7.0：写库后先推部分 GetMainDataRsp（TypeList=36），再回 SetCustomHeadRsp。
/// </summary>
[Opcode(CmdIds.SetCustomHeadReq)]
public class HandlerSetCustomHeadReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = SetCustomHeadReq.Parser.ParseFrom(data);
        var player = connection.Player!;

        if (req.Id != 0 && !GameData.CustomHeadData.ContainsKey((int)req.Id))
        {
            await connection.SendPacket(new PacketSetCustomHeadRsp(SetCustomHeadRsp.Types.Retcode.Fail));
            return;
        }

        player.Data.HeadIcon = (int)req.Id;
        DatabaseHelper.MarkDirty(player.Uid);

        await connection.SendPacket(new PacketGetMainDataRsp(new GetMainDataRsp
        {
            Retcode = GetMainDataRsp.Types.Retcode.Succ,
            CustomHeadId = req.Id,
            TypeList = { 36 }
        }));
        await connection.SendPacket(new PacketSetCustomHeadRsp());
    }
}
