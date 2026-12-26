using KianaBH.GameServer.Server.Packet.Send.Avatar;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Avatar;

/// <summary>
/// 队伍数据（关卡队伍 + 预设队伍）全量下发。
/// </summary>
[Opcode(CmdIds.GetAvatarTeamDataReq)]
public class HandlerGetAvatarTeamDataReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var player = connection.Player!;
        await connection.SendPacket(new PacketGetAvatarTeamDataRsp(player.Data));
    }
}
