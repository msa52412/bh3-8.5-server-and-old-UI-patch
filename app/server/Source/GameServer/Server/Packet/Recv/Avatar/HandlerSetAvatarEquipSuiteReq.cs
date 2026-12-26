using KianaBH.Database;
using KianaBH.Database.Player;
using KianaBH.GameServer.Server.Packet.Send.Avatar;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Server.Packet.Recv.Avatar;

/// <summary>
/// 保存/修改装备方案：SuiteId=0 时服务端分配最小可用 id(1..10)；落盘后推该角色最新 GetAvatarEquipSuiteRsp，再回 SetAvatarEquipSuiteRsp(带 SuiteId)。
/// </summary>
[Opcode(CmdIds.SetAvatarEquipSuiteReq)]
public class HandlerSetAvatarEquipSuiteReq : Handler
{
    private static readonly Logger Log = new("TeamSuite");
    private const uint MaxSuiteId = 10;
    private const int MaxSuiteNameLen = 32;

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = SetAvatarEquipSuiteReq.Parser.ParseFrom(data);
        var player = connection.Player!;
        var playerData = player.Data;
        playerData.AvatarEquipSuiteList ??= [];

        var avatarId = req.AvatarId;
        if (avatarId == 0)
        {
            await connection.SendPacket(new PacketSetAvatarEquipSuiteRsp(0, SetAvatarEquipSuiteRsp.Types.Retcode.Fail));
            return;
        }

        var list = playerData.AvatarEquipSuiteList;
        uint suiteId = req.SuiteId;
        if (suiteId == 0 && req.Suite != null) suiteId = req.Suite.SuiteId;

        if (suiteId == 0)
        {
            var used = list.Where(x => x.AvatarId == avatarId).Select(x => x.SuiteId).ToHashSet();
            for (uint id = 1; id <= MaxSuiteId; id++)
            {
                if (!used.Contains(id))
                {
                    suiteId = id;
                    break;
                }
            }
            if (suiteId == 0)
            {
                await connection.SendPacket(new PacketSetAvatarEquipSuiteRsp(0, SetAvatarEquipSuiteRsp.Types.Retcode.SuiteId));
                return;
            }
        }

        if (suiteId > MaxSuiteId)
        {
            await connection.SendPacket(new PacketSetAvatarEquipSuiteRsp(suiteId, SetAvatarEquipSuiteRsp.Types.Retcode.SuiteId));
            return;
        }

        var record = list.Find(x => x.AvatarId == avatarId && x.SuiteId == suiteId);
        if (record == null)
        {
            record = new EquipSuiteRecord { AvatarId = avatarId, SuiteId = suiteId };
            list.Add(record);
        }

        if (req.Suite != null)
        {
            record.WeaponUniqueId = req.Suite.WeaponUniqueId;
            record.StigmataUniqueId1 = req.Suite.StigmataUniqueId1;
            record.StigmataUniqueId2 = req.Suite.StigmataUniqueId2;
            record.StigmataUniqueId3 = req.Suite.StigmataUniqueId3;
            var name = req.Suite.SuiteName ?? "";
            if (name.Length > MaxSuiteNameLen) name = name[..MaxSuiteNameLen];
            record.SuiteName = name;
        }

        DatabaseHelper.MarkDirty(player.Uid);

        var suites = list.Where(x => x.AvatarId == avatarId).ToList();
        Log.Info($"[Suite] 1456 Set uid={player.Uid} avatar={avatarId} suite={suiteId} name={record.SuiteName} w={record.WeaponUniqueId} s={record.StigmataUniqueId1},{record.StigmataUniqueId2},{record.StigmataUniqueId3}");
        await connection.SendPacket(new PacketGetAvatarEquipSuiteRsp(avatarId, suites));
        await connection.SendPacket(new PacketSetAvatarEquipSuiteRsp(suiteId));
    }
}
