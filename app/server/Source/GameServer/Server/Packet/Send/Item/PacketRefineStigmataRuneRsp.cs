using KianaBH.GameServer.Game.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Item;

public class PacketRefineStigmataRuneRsp : BasePacket
{
    public PacketRefineStigmataRuneRsp(PlayerInstance player, RefineStigmataRuneReq req,
        RefineStigmataRuneRsp.Types.Retcode retcode = RefineStigmataRuneRsp.Types.Retcode.Succ)
        : base(CmdIds.RefineStigmataRuneRsp)
    {
        bool isTen = req.TimesType == StigmataRefineTimesType.StigmataRefineTimesTen;
        var proto = new RefineStigmataRuneRsp
        {
            Retcode = retcode,
            TimesType = isTen ? StigmataRefineTimesType.StigmataRefineTimesTen
                : StigmataRefineTimesType.StigmataRefineTimesOne
        };

        var item = player.InventoryManager!.Data.StigmataItems.Find(x => x.UniqueId == (int)req.UniqueId);
        if (retcode == RefineStigmataRuneRsp.Types.Retcode.Succ && item != null)
        {
            if (isTen)
            {
                proto.RuneGroupList.AddRange(item.ToWaitSelectRuneGroup());
            }
            else
            {
                // 单抽：按 7.0apk 同时填扁平 RuneList 与 RuneGroupList（唯一组）
                var group = item.WaitSelectRuneGroupLists.FirstOrDefault();
                if (group != null)
                {
                    foreach (var r in group.RuneLists)
                    {
                        var rune = new StigmataRune { RuneId = (uint)r.RuneId, StrengthPercent = (uint)r.Strength };
                        proto.RuneList.Add(rune);
                    }

                    var g = new StigmataRuneGroup { UniqueId = (uint)group.UniqueId };
                    foreach (var r in group.RuneLists)
                    {
                        g.RuneList.Add(new StigmataRune { RuneId = (uint)r.RuneId, StrengthPercent = (uint)r.Strength });
                    }
                    proto.RuneGroupList.Add(g);
                }
            }
        }

        SetData(proto);
    }
}
