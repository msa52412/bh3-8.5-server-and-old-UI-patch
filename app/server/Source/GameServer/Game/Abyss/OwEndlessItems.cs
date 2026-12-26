using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Game.Abyss;

/// <summary>
/// 迪拉克之海 / 量子奇点的游戏内道具（背包 / 生效效果 / 陷阱）状态与逻辑。
/// 与进度一样按 (uid, type) 完全隔离，各深渊互不影响。
/// </summary>
public static class OwEndlessItems
{
    private static readonly Logger Log = new("Abyss");
    private static readonly Dictionary<(int Uid, int Type), ItemState> Store = new();
    private static readonly object StoreGate = new();
    private static uint _trapSeq;

    public sealed class Trap
    {
        public uint BattleId;
        public uint ItemId;
        public uint UniqueId;
        public uint SetUid;
    }

    public sealed class ItemState
    {
        public readonly object Gate = new();
        public int Type;
        public readonly Dictionary<uint, uint> Bag = new();
        public readonly Dictionary<uint, uint> Effects = new();
        public readonly Dictionary<uint, long> EffectExpire = new();
        public readonly List<Trap> Traps = new();
        public uint LastAreaId;
        public uint LastBattleId;
        public bool Seeded;

        public uint Count(uint itemId)
            => Bag.TryGetValue(itemId, out uint n) ? n : 0u;

        public bool Take(uint itemId, uint num)
        {
            uint have = Count(itemId);
            if (have < num) return false;
            if (have == num) Bag.Remove(itemId);
            else Bag[itemId] = have - num;
            return true;
        }

        public uint NextTrapUniqueId()
        {
            _trapSeq++;
            if (_trapSeq == 0u) _trapSeq = 1u;
            return _trapSeq;
        }

        public void PurgeEffects()
        {
            if (EffectExpire.Count == 0) return;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            List<uint> drop = [];
            foreach (var kv in EffectExpire)
                if (kv.Value <= now) drop.Add(kv.Key);
            foreach (uint id in drop)
            {
                EffectExpire.Remove(id);
                Effects.Remove(id);
            }
        }

        public void SetEffect(uint itemId, uint level, long ttlMs)
        {
            Effects[itemId] = level;
            EffectExpire[itemId] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + Math.Max(1000L, ttlMs);
        }

        public void Seed()
        {
            Bag.Clear();
            Effects.Clear();
            EffectExpire.Clear();
            Traps.Clear();
            Seeded = true;

            foreach (var row in OwEndlessTables.Items.Values)
            {
                uint amount = SeedAmount(row);
                if (amount != 0u) Bag[(uint)row.ID] = amount;
            }
            Log.Info($"[Abyss] seed items type={Type} count={Bag.Count}");
        }

        private static uint SeedAmount(OwEndlessTables.ItemRow row)
        {
            return row.Type switch
            {
                (int)OpenworldEndlessItemType.OpenworldEndlessItemInvasion => 3u,
                (int)OpenworldEndlessItemType.OpenworldEndlessItemBuff => 3u,
                (int)OpenworldEndlessItemType.OpenworldEndlessItemTrap => 3u,
                (int)OpenworldEndlessItemType.OpenworldEndlessItemCounter => 2u,
                (int)OpenworldEndlessItemType.OpenworldEndlessItemConsume => 1u,
                _ => 0u
            };
        }
    }

    private const long EffectTtlMs = 60000L;

    public static ItemState Get(int uid, int type)
    {
        ItemState st;
        lock (StoreGate)
        {
            if (!Store.TryGetValue((uid, type), out st!))
            {
                st = new ItemState { Type = type };
                Store[(uid, type)] = st;
            }
        }
        lock (st.Gate)
        {
            if (!st.Seeded) st.Seed();
        }
        return st;
    }

    public static ItemState? Find(int uid, int type)
    {
        lock (StoreGate)
            return Store.TryGetValue((uid, type), out var st) ? st : null;
    }

    private static int EffectAmountOf(int itemType)
    {
        return OwEndlessTables.ItemEffects.TryGetValue(itemType, out var row)
            ? Math.Max(1, row.EffectAmount)
            : 1;
    }

    private static int BagAmountOf(int itemType)
    {
        return OwEndlessTables.ItemEffects.TryGetValue(itemType, out var row)
            ? Math.Max(1, row.BagAmount)
            : 99;
    }

    public static void FillMainRsp(ItemState st, GetOpenworldEndlessDataRsp rsp)
    {
        lock (st.Gate)
        {
            st.PurgeEffects();
            foreach (var kv in st.Bag)
                if (kv.Value != 0u)
                    rsp.ItemList.Add(new OpenworldEndlessItem { ItemId = kv.Key, Num = kv.Value });

            foreach (var kv in st.Effects)
                if (kv.Value != 0u)
                    rsp.EffectItemList.Add(new OpenworldEndlessItem { ItemId = kv.Key, Num = kv.Value });

            foreach (uint id in st.Traps.Select(t => t.ItemId).Distinct())
                rsp.TrapItemShowIdList.Add(id);
        }
    }

    public static OpenworldEndlessItemUpdateNotify BuildNotify(ItemState st)
    {
        var ntf = new OpenworldEndlessItemUpdateNotify();
        lock (st.Gate)
        {
            st.PurgeEffects();
            foreach (var kv in st.Bag)
                if (kv.Value != 0u)
                    ntf.ItemList.Add(new OpenworldEndlessItem { ItemId = kv.Key, Num = kv.Value });
        }
        return ntf;
    }

    public static void FillInnerRsp(ItemState st, GetOpenworldEndlessStageInnerDataRsp rsp, uint areaId)
    {
        lock (st.Gate)
        {
            if (areaId != 0u) st.LastAreaId = areaId;
            st.PurgeEffects();
            AssignPendingTraps(st, rsp);

            foreach (var kv in st.Effects)
                if (kv.Value != 0u)
                    rsp.EffectItemList.Add(new OpenworldEndlessItem { ItemId = kv.Key, Num = kv.Value });

            foreach (var battle in rsp.BattleList)
            {
                foreach (var trap in st.Traps)
                {
                    if (trap.BattleId != battle.BattleId) continue;
                    battle.TrapList.Add(new OpenworldEndlessTrap
                    {
                        ItemId = trap.ItemId,
                        BattleId = trap.BattleId,
                        UniqueId = trap.UniqueId,
                        SetUid = trap.SetUid
                    });
                }
            }
        }
    }

    private static void AssignPendingTraps(ItemState st, GetOpenworldEndlessStageInnerDataRsp rsp)
    {
        List<Trap> pending = st.Traps.Where(t => t.BattleId == 0u).ToList();
        if (pending.Count == 0) return;

        foreach (var trap in pending)
        {
            foreach (var battle in rsp.BattleList)
            {
                var row = OwEndlessTables.BattleAreas.FirstOrDefault(r => r.BattleID == (int)battle.BattleId);
                if (row == null || row.TrapMaxNum <= 0) continue;
                int used = st.Traps.Count(t => t.BattleId == (uint)row.BattleID);
                if (used >= row.TrapMaxNum) continue;
                trap.BattleId = (uint)row.BattleID;
                Log.Info($"[Abyss] pending trap unique={trap.UniqueId} item={trap.ItemId} -> battle={row.BattleID} area={row.AreaId} {used + 1}/{row.TrapMaxNum}");
                break;
            }
        }
    }

    public sealed class UseResult
    {
        public UseOpenworldEndlessItemRsp.Types.Retcode Code = UseOpenworldEndlessItemRsp.Types.Retcode.Fail;
        public uint ItemId;
        public uint BattleId;
        public uint TargetId;
        public uint NewInvasionId;
    }

    public static UseResult Use(int uid, int type, uint itemId, uint num, uint targetUid)
    {
        var res = new UseResult { ItemId = itemId, TargetId = targetUid };
        if (!OwEndlessTables.Items.TryGetValue(itemId, out var meta))
        {
            Log.Warn($"[Abyss] UseItem {itemId} not in OWEndlessItem");
            res.Code = UseOpenworldEndlessItemRsp.Types.Retcode.Fail;
            return res;
        }

        var st = Get(uid, type);
        uint take = num == 0u ? 1u : num;

        lock (st.Gate)
        {
            if (st.Count(itemId) < take)
            {
                res.Code = UseOpenworldEndlessItemRsp.Types.Retcode.ItemLack;
                return res;
            }

            switch (meta.Type)
            {
                case (int)OpenworldEndlessItemType.OpenworldEndlessItemTrap:
                {
                    var battle = PickTrapBattle(st);
                    if (battle == null)
                    {
                        st.Take(itemId, take);
                        for (uint i = 0; i < take; i++)
                        {
                            st.Traps.Add(new Trap
                            {
                                BattleId = 0u,
                                ItemId = itemId,
                                UniqueId = st.NextTrapUniqueId(),
                                SetUid = (uint)uid
                            });
                        }
                        AddRelateBuff(st, meta);
                        res.Code = UseOpenworldEndlessItemRsp.Types.Retcode.Succ;
                        res.BattleId = 0u;
                        Log.Info($"[Abyss] UseItem trap {itemId} pending {take}");
                        return res;
                    }

                    int used = st.Traps.Count(t => t.BattleId == (uint)battle.BattleID);
                    uint canPlace = (uint)Math.Max(0, battle.TrapMaxNum - used);
                    uint placeNum = Math.Min(take, canPlace);
                    if (placeNum == 0u)
                    {
                        res.Code = UseOpenworldEndlessItemRsp.Types.Retcode.TrapFull;
                        return res;
                    }

                    st.Take(itemId, placeNum);
                    for (uint i = 0; i < placeNum; i++)
                    {
                        st.Traps.Add(new Trap
                        {
                            BattleId = (uint)battle.BattleID,
                            ItemId = itemId,
                            UniqueId = st.NextTrapUniqueId(),
                            SetUid = (uint)uid
                        });
                    }
                    AddRelateBuff(st, meta);
                    res.Code = UseOpenworldEndlessItemRsp.Types.Retcode.Succ;
                    res.BattleId = (uint)battle.BattleID;
                    Log.Info($"[Abyss] UseItem trap {itemId} -> battle={battle.BattleID} area={battle.AreaId} {used + placeNum}/{battle.TrapMaxNum}");
                    return res;
                }
                case (int)OpenworldEndlessItemType.OpenworldEndlessItemInvasion:
                {
                    if (targetUid == 0u)
                    {
                        res.Code = UseOpenworldEndlessItemRsp.Types.Retcode.TargetError;
                        return res;
                    }
                    st.Take(itemId, take);
                    res.Code = UseOpenworldEndlessItemRsp.Types.Retcode.Succ;
                    res.NewInvasionId = 0u;
                    Log.Info($"[Abyss] UseItem invasion {itemId} target={targetUid} (no pvp)");
                    return res;
                }
                default:
                {
                    int limit = EffectAmountOf(meta.Type);
                    RemoveEffectsOfType(st, meta.Type);
                    st.Take(itemId, take);
                    st.SetEffect(itemId, (uint)Math.Min((int)take, limit), EffectTtlMs);
                    res.Code = UseOpenworldEndlessItemRsp.Types.Retcode.Succ;
                    Log.Info($"[Abyss] UseItem {itemId} type={meta.Type} num={take} limit={limit}");
                    return res;
                }
            }
        }
    }

    private static void AddRelateBuff(ItemState st, OwEndlessTables.ItemRow meta)
    {
        if (meta.RelateBuff <= 0) return;
        uint buffId = (uint)meta.RelateBuff;
        if (!OwEndlessTables.Items.TryGetValue(buffId, out var buffMeta)) return;
        RemoveEffectsOfType(st, buffMeta.Type);
        st.SetEffect(buffId, 1u, EffectTtlMs);
    }

    private static void RemoveEffectsOfType(ItemState st, int type)
    {
        List<uint> drop = [];
        foreach (uint id in st.Effects.Keys)
            if (OwEndlessTables.Items.TryGetValue(id, out var meta) && meta.Type == type)
                drop.Add(id);
        foreach (uint id in drop)
        {
            st.Effects.Remove(id);
            st.EffectExpire.Remove(id);
        }
    }

    private static OwEndlessTables.BattleAreaRow? PickTrapBattle(ItemState st)
    {
        if (st.LastBattleId == 0u && st.LastAreaId == 0u) return null;
        var rows = OwEndlessTables.BattleAreas
            .Where(r => r.TrapMaxNum > 0)
            .OrderBy(r => r.BattleID == (int)st.LastBattleId ? 0 : (r.AreaId == (int)st.LastAreaId ? 1 : 2))
            .ThenBy(r => r.BattleID)
            .ToList();
        foreach (var row in rows)
        {
            int used = st.Traps.Count(t => t.BattleId == (uint)row.BattleID);
            if (used < row.TrapMaxNum) return row;
        }
        return null;
    }

    public static bool TriggerTrap(int uid, int type, uint uniqueId, uint itemId)
    {
        var st = Find(uid, type);
        if (st == null) return true;
        lock (st.Gate)
        {
            int removed = st.Traps.RemoveAll(t => t.UniqueId == uniqueId);
            Log.Info($"[Abyss] TriggerTrap unique={uniqueId} item={itemId} removed={removed} left={st.Traps.Count}");
        }
        return true;
    }
}
