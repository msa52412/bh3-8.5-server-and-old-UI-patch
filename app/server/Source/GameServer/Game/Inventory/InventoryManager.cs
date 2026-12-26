using KianaBH.Data;
using KianaBH.Database;
using KianaBH.Database.Avatar;
using KianaBH.Database.Inventory;
using KianaBH.Enums.Item;
using KianaBH.GameServer.Game.Player;
using KianaBH.GameServer.Server.Packet.Send.Item;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Game.Inventory;

public class InventoryManager(PlayerInstance player) : BasePlayerManager(player)
{
    public InventoryData Data = DatabaseHelper.GetInstanceOrCreateNew<InventoryData>(player.Uid);

    /// <summary>
    /// 金币（材料 100，对应 GetMainDataRsp.Scoin）资源锁：配置 LockScoin 后强制回到锁定值。
    /// </summary>
    public void EnforceResourceLocks()
    {
        if (Player.Data.LockScoin is not >= 0) return;
        var target = Player.Data.LockScoin.Value;
        var coin = Data.MaterialItems.Find(x => x.ItemId == 100);
        if (coin == null)
        {
            if (target > 0) Data.MaterialItems.Add(new ItemData { ItemId = 100, Count = target });
        }
        else if (coin.Count != target)
        {
            coin.Count = target;
        }
    }

    /// <summary>
    /// 定向重构模具保底补发（对齐 7.0apk handlers_b3.py `_GUARANTEED_AFFIX_MOLD_IDS`）：
    /// 旧存档 MaterialItems 里缺 8312(能量专攻)/8313(星尘专攻)/121052(星尘浮动攻) 等新模具条目，
    /// 客户端定向重构页读到数量为 0 无法选择。下发装备数据前补齐并锁定为 9999。
    /// </summary>
    private static readonly int[] GuaranteedRefineMoldIds =
    [
        8305, 8306, 8307, 8308, 8311, 8312, 8313,
        8601, 8602,
        121013, 121014, 121015, 121016, 121048, 121050, 121051, 121052
    ];
    public const int RefineMoldLockCount = 9999;

    public bool EnsureRefineMolds()
    {
        bool dirty = false;
        foreach (var id in GuaranteedRefineMoldIds)
        {
            var item = Data.MaterialItems.Find(x => x.ItemId == id);
            if (item == null)
            {
                Data.MaterialItems.Add(new ItemData { ItemId = id, Count = RefineMoldLockCount });
                dirty = true;
            }
            else if (item.Count < RefineMoldLockCount)
            {
                item.Count = RefineMoldLockCount;
                dirty = true;
            }
        }
        if (dirty) DatabaseHelper.MarkDirty(Player.Uid);
        return dirty;
    }

    public async ValueTask<ItemData?> AddItem(int itemId, int count, ItemMainTypeEnum type, int level = 1, int equipAvatar = 0, bool sync = true)
    {
        ItemData? itemData = null;

        switch (type)
        {
            case ItemMainTypeEnum.Material:
                GameData.MaterialData.TryGetValue(itemId, out var materialConfig);
                if (materialConfig == null) return null;
                itemData = await PutItem(itemId, count, type);
                break;
            case ItemMainTypeEnum.Weapon:
                GameData.WeaponData.TryGetValue(itemId, out var weaponConfig);
                if (weaponConfig == null) return null;
                itemData = await PutItem(itemId, 1, type, level, equipAvatar: equipAvatar, uniqueId: ++Data.NextUniqueId);
                break;
            case ItemMainTypeEnum.Stigmata:
                GameData.StigmataData.TryGetValue(itemId, out var stigmataConfig);
                itemData = await PutItem(itemId, 1, type, level, uniqueId: ++Data.NextUniqueId);
                break;
            default:
                break;
        }

        if (sync) await Player.SendPacket(new PacketGetEquipmentDataRsp(Player));

        return itemData;
    }

    public async ValueTask<ItemData> PutItem(int itemId, int count, ItemMainTypeEnum type, int level = 0,
        int exp = 0, int equipAvatar = 0, int uniqueId = 0)
    {
        var item = new ItemData
        {
            ItemId = itemId,
            Count = count,
            Level = level,
            Exp = exp,
            EquipAvatar = equipAvatar,
        };

        if (uniqueId > 0) item.UniqueId = uniqueId;

        switch (type)
        {
            case ItemMainTypeEnum.Material:
                var oldItem = Data.MaterialItems.Find(x => x.ItemId == itemId);
                if (oldItem != null)
                {
                    oldItem.Count += count;
                    item = oldItem;
                    break;
                }
                Data.MaterialItems.Add(item);
                break;
            case ItemMainTypeEnum.Weapon:
                if (Data.WeaponItems.Count + Data.StigmataItems.Count + 1 > GameConstants.EquipmentSizeLimit(Data.WeaponItems.Count + Data.StigmataItems.Count))
                {
                    return item;
                }
                Data.WeaponItems.Add(item);
                break;
            case ItemMainTypeEnum.Stigmata:
                if (Data.WeaponItems.Count + Data.StigmataItems.Count + 1 > GameConstants.EquipmentSizeLimit(Data.WeaponItems.Count + Data.StigmataItems.Count))
                {
                    return item;
                }
                Data.StigmataItems.Add(item);
                break;
        }

        return item;
    }

    private bool ApplyWeaponCore(AvatarInfo avatarData, int uniqueId)
    {
        // uniqueId == 0：客户端「卸下」武器，清空槽位并解除旧物品的装备归属
        if (uniqueId <= 0)
        {
            var equipped = Data.WeaponItems.Find(x => x.UniqueId == avatarData.WeaponUniqueId);
            if (equipped != null) equipped.EquipAvatar = 0;
            avatarData.WeaponUniqueId = 0;
            return true;
        }

        var itemData = Data.WeaponItems.Find(x => x.UniqueId == uniqueId);
        if (itemData == null) return false;
        var oldItem = Data.WeaponItems.Find(x => x.UniqueId == avatarData.WeaponUniqueId);
        if (itemData.EquipAvatar > 0) // already be dressed
        {
            var equipAvatarId = itemData.EquipAvatar;
            var equipAvatar = Player.AvatarManager!.GetAvatar(equipAvatarId);
            if (equipAvatar != null && oldItem != null)
            {
                // switch
                equipAvatar.WeaponUniqueId = oldItem.UniqueId;
                oldItem.EquipAvatar = equipAvatar.AvatarId;
            }
            else if (equipAvatar != null && oldItem == null)
            {
                equipAvatar.WeaponUniqueId = 0;
            }
        }
        else
        {
            if (oldItem != null)
            {
                oldItem.EquipAvatar = 0;
            }
        }

        itemData.EquipAvatar = avatarData.AvatarId;
        avatarData.WeaponUniqueId = itemData.UniqueId;
        return true;
    }

    public async ValueTask EquipAvatar(int avatarId, int uniqueId)
    {
        var avatarData = Player.AvatarManager!.GetAvatar(avatarId);
        if (avatarData == null) return;
        if (!ApplyWeaponCore(avatarData, uniqueId)) return;
        await Player.SyncValk();
    }

    public async ValueTask ExchangeAvatar(int avatarId1, int avatarId2)
    {
        var avatarData1 = Player.AvatarManager!.GetAvatar(avatarId1);
        var avatarData2 = Player.AvatarManager!.GetAvatar(avatarId2);
        if (avatarData1 == null || avatarData2 == null) return;

        var item1 = Data.WeaponItems.Find(x => x.UniqueId == avatarData1.WeaponUniqueId);
        var item2 = Data.WeaponItems.Find(x => x.UniqueId == avatarData2.WeaponUniqueId);
        if (item1 == null || item2 == null) return;

        var tempWeaponId = avatarData1.WeaponUniqueId;

        avatarData1.WeaponUniqueId = avatarData2.WeaponUniqueId;
        avatarData2.WeaponUniqueId = tempWeaponId;

        item1.EquipAvatar = avatarData2.AvatarId;
        item2.EquipAvatar = avatarData1.AvatarId;

        await Player.SyncValk();
    }

    private bool ApplyStigmataCore(AvatarInfo avatarData, int uniqueId, int slot)
    {
        // uniqueId == 0：客户端「卸下」圣痕，清空该槽位并解除旧圣痕的装备归属
        if (uniqueId <= 0)
        {
            avatarData.Stigmata.TryGetValue(slot, out var equippedId);
            var equipped = Data.StigmataItems.Find(x => x.UniqueId == equippedId);
            if (equipped != null) equipped.EquipAvatar = 0;
            avatarData.Stigmata[slot] = 0;
            return true;
        }

        var itemData = Data.StigmataItems.Find(x => x.UniqueId == uniqueId);
        if (itemData == null) return false;
        avatarData.Stigmata.TryGetValue(slot, out var id);
        var oldItem = Data.StigmataItems.Find(x => x.UniqueId == id);

        if (itemData.EquipAvatar > 0) // already be dressed
        {
            var equipAvatarId = itemData.EquipAvatar;
            var equipAvatar = Player.AvatarManager!.GetAvatar(equipAvatarId);
            if (equipAvatar != null && oldItem != null)
            {
                // switch
                equipAvatar.Stigmata[slot] = oldItem.UniqueId;
                oldItem.EquipAvatar = equipAvatar.AvatarId;
            }
            else if (equipAvatar != null && oldItem == null)
            {
                equipAvatar.Stigmata[slot] = 0;
            }
        }
        else
        {
            if (oldItem != null)
            {
                oldItem.EquipAvatar = 0;
            }
        }

        itemData.EquipAvatar = avatarData.AvatarId;
        avatarData.Stigmata[slot] = itemData.UniqueId;
        return true;
    }

    public async ValueTask EquipStigmata(int avatarId, int uniqueId, int slot)
    {
        var avatarData = Player.AvatarManager!.GetAvatar(avatarId);
        if (avatarData == null) return;
        if (!ApplyStigmataCore(avatarData, uniqueId, slot)) return;
        await Player.SyncValk();
    }

    /// <summary>
    /// 装备方案「一键换装」：把方案里的武器/三件圣痕一次换到目标角色身上（空槽位=卸下，物品已不存在则跳过）。
    /// 返回实际装上的非空装备件数。
    /// </summary>
    public async ValueTask<int> EquipAvatarEquipSuite(int avatarId, uint weaponUid, uint stigmataUid1, uint stigmataUid2, uint stigmataUid3)
    {
        var avatarData = Player.AvatarManager!.GetAvatar(avatarId);
        if (avatarData == null) return 0;

        int equippedCount = 0;
        if (ApplyWeaponCore(avatarData, (int)weaponUid) && weaponUid > 0) equippedCount++;
        if (ApplyStigmataCore(avatarData, (int)stigmataUid1, 1) && stigmataUid1 > 0) equippedCount++;
        if (ApplyStigmataCore(avatarData, (int)stigmataUid2, 2) && stigmataUid2 > 0) equippedCount++;
        if (ApplyStigmataCore(avatarData, (int)stigmataUid3, 3) && stigmataUid3 > 0) equippedCount++;

        await Player.SyncAll();
        return equippedCount;
    }

    public async ValueTask ExchangeStigmata(int avatarId1, int avatarId2, int slot)
    {
        var avatarData1 = Player.AvatarManager!.GetAvatar(avatarId1);
        var avatarData2 = Player.AvatarManager!.GetAvatar(avatarId2);
        if (avatarData1 == null || avatarData2 == null) return;

        var has1 = avatarData1.Stigmata.TryGetValue(slot, out var id1);
        var has2 = avatarData2.Stigmata.TryGetValue(slot, out var id2);

        var item1 = Data.StigmataItems.Find(x => x.UniqueId == id1);
        var item2 = Data.StigmataItems.Find(x => x.UniqueId == id2);
        if (item1 == null || item2 == null) return;

        var tempStigmataId = avatarData1.Stigmata[slot];

        avatarData1.Stigmata[slot] = avatarData2.Stigmata[slot];
        avatarData2.Stigmata[slot] = tempStigmataId;

        item1.EquipAvatar = avatarData2.AvatarId;
        item2.EquipAvatar = avatarData1.AvatarId;

        await Player.SyncValk();
    }

    /// <summary>
    /// 词缀重铸（普通 / 扩槽 / 定向模具 / 锁定）：规则见 StigmataAffixService。
    /// 成功后按 7.0apk 顺序先推 GetEquipmentDataRsp，再由 handler 回 RefineStigmataRuneRsp。
    /// </summary>
    public async ValueTask<RefineStigmataRuneRsp.Types.Retcode> GenerateRune(RefineStigmataRuneReq req)
    {
        var item = Data.StigmataItems.Find(x => x.UniqueId == (int)req.UniqueId);
        if (item == null) return RefineStigmataRuneRsp.Types.Retcode.StigmataNotExist;

        var retcode = StigmataAffixService.Refine(item, req);
        if (retcode == RefineStigmataRuneRsp.Types.Retcode.Succ)
        {
            DatabaseHelper.MarkDirty(Player.Uid);
            await Player.SendPacket(new PacketGetEquipmentDataRsp(Player));
        }
        return retcode;
    }

    /// <summary>
    /// 确认/放弃重铸候选。返回是否有状态变化（handler 据此在 Rsp 之后再推一次装备数据）。
    /// </summary>
    public async ValueTask<bool> SelectRune(int uniqueId, bool isSelect, uint selectUniqueId)
    {
        var item = Data.StigmataItems.Find(x => x.UniqueId == uniqueId);
        if (item == null) return false;

        var changed = StigmataAffixService.ApplySelection(item, isSelect, selectUniqueId, (uint)uniqueId);
        if (changed)
        {
            DatabaseHelper.MarkDirty(Player.Uid);
            await Task.CompletedTask;
        }
        return changed;
    }

    /// <summary>
    /// 词缀提升：全部词缀强度 +15（封顶 100）；成功后推装备数据。
    /// </summary>
    public async ValueTask<PromoteStigmataRuneRsp.Types.Retcode> PromoteRune(int uniqueId)
    {
        var item = Data.StigmataItems.Find(x => x.UniqueId == uniqueId);
        if (item == null) return PromoteStigmataRuneRsp.Types.Retcode.StigmataNotExist;

        var retcode = StigmataAffixService.Promote(item);
        if (retcode == PromoteStigmataRuneRsp.Types.Retcode.Succ)
        {
            DatabaseHelper.MarkDirty(Player.Uid);
            await Player.SendPacket(new PacketGetEquipmentDataRsp(Player));
        }
        return retcode;
    }
}