using KianaBH.Database;
using KianaBH.GameServer.Server.Packet.Send.Player;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Player;

/// <summary>
/// 修改玩家昵称。对齐 7.0：写库后先推部分 GetMainDataRsp（TypeList=2），再回 NicknameModifyRsp。
/// </summary>
[Opcode(CmdIds.NicknameModifyReq)]
public class HandlerNicknameModifyReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = NicknameModifyReq.Parser.ParseFrom(data);
        var player = connection.Player!;
        var nickname = req.Nickname?.Trim() ?? string.Empty;

        if (nickname.Length == 0 || nickname.Length > 24)
        {
            await connection.SendPacket(new PacketNicknameModifyRsp(NicknameModifyRsp.Types.Retcode.FormatError));
            return;
        }

        player.Data.Name = nickname;
        DatabaseHelper.MarkDirty(player.Uid);

        await connection.SendPacket(new PacketGetMainDataRsp(new GetMainDataRsp
        {
            Retcode = GetMainDataRsp.Types.Retcode.Succ,
            Nickname = nickname,
            TypeList = { 2 }
        }));
        await connection.SendPacket(new PacketNicknameModifyRsp());
    }
}
