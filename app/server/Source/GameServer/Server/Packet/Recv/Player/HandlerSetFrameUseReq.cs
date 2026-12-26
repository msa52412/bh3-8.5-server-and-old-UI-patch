using KianaBH.Data;
using KianaBH.Database;
using KianaBH.GameServer.Server.Packet.Send.Player;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Player;

/// <summary>
/// 更换头像框。对齐 7.0：写库后先推部分 GetMainDataRsp（TypeList=26），再回 SetFrameUseRsp。
/// </summary>
[Opcode(CmdIds.SetFrameUseReq)]
public class HandlerSetFrameUseReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = SetFrameUseReq.Parser.ParseFrom(data);
        var player = connection.Player!;

        if (req.FrameId != 0 && !GameData.FrameData.ContainsKey((int)req.FrameId))
        {
            await connection.SendPacket(new PacketSetFrameUseRsp(req.FrameId, SetFrameUseRsp.Types.Retcode.Fail));
            return;
        }

        player.Data.HeadFrame = (int)req.FrameId;
        DatabaseHelper.MarkDirty(player.Uid);

        await connection.SendPacket(new PacketGetMainDataRsp(new GetMainDataRsp
        {
            Retcode = GetMainDataRsp.Types.Retcode.Succ,
            UseFrameId = req.FrameId,
            TypeList = { 26 }
        }));
        await connection.SendPacket(new PacketSetFrameUseRsp(req.FrameId));
    }
}
