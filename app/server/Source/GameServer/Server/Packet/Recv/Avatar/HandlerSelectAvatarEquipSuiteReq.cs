using KianaBH.GameServer.Server.Packet.Send.Avatar;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Server.Packet.Recv.Avatar;

/// <summary>
/// 选择装备方案（一键换装）：把方案里的武器/三件圣痕换到角色身上（原装备按既有换装规则归还原角色/背包），
/// 再推完整装备+角色数据、方案列表，最后回 SelectAvatarEquipSuiteRsp(SuccNum=实际装上件数)。
/// </summary>
[Opcode(CmdIds.SelectAvatarEquipSuiteReq)]
public class HandlerSelectAvatarEquipSuiteReq : Handler
{
    private static readonly Logger Log = new("TeamSuite");

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = SelectAvatarEquipSuiteReq.Parser.ParseFrom(data);
        var player = connection.Player!;
        var playerData = player.Data;
        var list = playerData.AvatarEquipSuiteList ?? [];

        var suite = list.Find(x => x.AvatarId == req.AvatarId && x.SuiteId == req.SuiteId);
        if (suite == null || player.AvatarManager?.GetAvatar((int)req.AvatarId) == null)
        {
            Log.Info($"[Suite] 1458 Select uid={player.Uid} avatar={req.AvatarId} suite={req.SuiteId} not found");
            await connection.SendPacket(new PacketSelectAvatarEquipSuiteRsp(req.SuiteId, 0, SelectAvatarEquipSuiteRsp.Types.Retcode.Fail));
            return;
        }

        var succNum = await player.InventoryManager!.EquipAvatarEquipSuite(
            (int)req.AvatarId, suite.WeaponUniqueId, suite.StigmataUniqueId1, suite.StigmataUniqueId2, suite.StigmataUniqueId3);

        var suites = list.Where(x => x.AvatarId == req.AvatarId).ToList();
        Log.Info($"[Suite] 1458 Select uid={player.Uid} avatar={req.AvatarId} suite={req.SuiteId} equipped={succNum}");
        await connection.SendPacket(new PacketGetAvatarEquipSuiteRsp(req.AvatarId, suites));
        await connection.SendPacket(new PacketSelectAvatarEquipSuiteRsp(req.SuiteId, (uint)succNum));
    }
}
