using KianaBH.GameServer.Server.Packet.Send.Item;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.Item;

/// <summary>
/// 确认/放弃新词缀（195）：isSelect=true 应用候选词缀（selectUniqueId 缺省时回退用圣痕 uniqueId 匹配，再回退首组），
/// isSelect=false 丢弃候选保留旧词缀；按 7.0apk 顺序先回 SelectNewStigmataRuneRsp，再推装备数据。
/// </summary>
[Opcode(CmdIds.SelectNewStigmataRuneReq)]
public class HandlerSelectNewStigmataRuneReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = SelectNewStigmataRuneReq.Parser.ParseFrom(data);
        var player = connection.Player!;
        var selectedId = req.SelectUniqueId != 0 ? req.SelectUniqueId : req.UniqueId;

        var item = player.InventoryManager!.Data.StigmataItems.Find(x => x.UniqueId == (int)req.UniqueId);
        if (item == null)
        {
            await connection.SendPacket(new PacketSelectNewStigmataRuneRsp(selectedId, req.IsSelect,
                SelectNewStigmataRuneRsp.Types.Retcode.StigmataNotExist));
            return;
        }

        var changed = await player.InventoryManager!.SelectRune((int)req.UniqueId, req.IsSelect, req.SelectUniqueId);
        await connection.SendPacket(new PacketSelectNewStigmataRuneRsp(selectedId, req.IsSelect));
        if (changed) await player.SyncInventory();
    }
}
