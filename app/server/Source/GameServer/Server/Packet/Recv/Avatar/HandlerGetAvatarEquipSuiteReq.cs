using KianaBH.GameServer.Server.Packet.Send.Avatar;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Avatar;

/// <summary>
/// 查询角色装备方案列表：返回该角色已保存的 EquipSuiteList（无则空列表，客户端显示「新建方案」占位行）。
/// </summary>
[Opcode(CmdIds.GetAvatarEquipSuiteReq)]
public class HandlerGetAvatarEquipSuiteReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = GetAvatarEquipSuiteReq.Parser.ParseFrom(data);
        var playerData = connection.Player!.Data;
        var suites = (playerData.AvatarEquipSuiteList ?? [])
            .Where(x => x.AvatarId == req.AvatarId)
            .ToList();

        await connection.SendPacket(new PacketGetAvatarEquipSuiteRsp(req.AvatarId, suites));
    }
}
