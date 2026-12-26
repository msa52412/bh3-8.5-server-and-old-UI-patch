using KianaBH.Database.Inventory;
using KianaBH.GameServer.Game.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Item;

public class PacketGetEquipmentDataRsp : BasePacket
{
    public PacketGetEquipmentDataRsp(PlayerInstance player) : base(CmdIds.GetEquipmentDataRsp)
    {
        // 8.5 新武器「同调」批量拉满（Config/Data/homology.json 热配置）
        WeaponHomologyService.Apply(player.InventoryManager!.Data, (int)player.Uid);

        // 金币资源锁：下发前强制回到锁定值
        player.InventoryManager!.EnforceResourceLocks();

        // 定向重构模具保底（8312 能量专攻 / 8313 星尘专攻 / 121052 星尘浮动攻等，对齐 7.0apk）
        player.InventoryManager!.EnsureRefineMolds();

        var proto = new GetEquipmentDataRsp
        {
            WeaponList = { player.InventoryManager!.Data.WeaponItems.Select(weapon => weapon.ToWeaponProto()) },
            StigmataList = { player.InventoryManager!.Data.StigmataItems.Select(stigmata => stigmata.ToStigmataProto()) },
            MaterialList = { player.InventoryManager!.Data.MaterialItems.Select(material => material.ToMaterialProto()) },
            IsAll = true,
        };

        // 往世乐土材料叠加（金币/纪念品/门票等，对齐 7.0apk godwar70.equipment_material_overlay）
        var realmOverlay = KianaBH.GameServer.Game.GodWar.GodWar70Realm.MaterialOverlay(player);
        if (realmOverlay.Count > 0)
        {
            foreach (var kv in realmOverlay)
            {
                var exist = proto.MaterialList.FirstOrDefault(m => m.Id == (uint)kv.Key);
                if (exist != null) exist.Num = (uint)kv.Value;
                else proto.MaterialList.Add(new Material { Id = (uint)kv.Key, Num = (uint)kv.Value });
            }
        }

        SetData(proto);
    }
}
