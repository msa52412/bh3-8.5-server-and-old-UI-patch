using KianaBH.Database.Player;
using KianaBH.GameServer.Game.Player;
using KianaBH.GameServer.Server.Packet.Send.GodWar;

namespace KianaBH.GameServer.Server.Packet.Recv.GodWar;

/// <summary>神之键各 handler 共用：取 uid、已拥有武器 id、推送完整列表。</summary>
internal static class GrandKeyHandlerUtil
{
    public static uint Uid(Connection connection) => (uint)connection.Player!.Data.Uid;

    public static List<uint> OwnedWeapons(Connection connection)
    {
        PlayerInstance? player = connection.Player;
        var items = player?.InventoryManager?.Data.WeaponItems;
        if (items == null) return [];
        return items.Where(x => x != null && x.ItemId != 0).Select(x => (uint)x.ItemId).Distinct().ToList();
    }

    /// <summary>升级/超限/改技能后补推完整 507，触发客户端刷新界面。</summary>
    public static Task PushMainInfo(Connection connection)
        => connection.SendPacket(new PacketGetGrandKeyRsp(Uid(connection), OwnedWeapons(connection)));
}
