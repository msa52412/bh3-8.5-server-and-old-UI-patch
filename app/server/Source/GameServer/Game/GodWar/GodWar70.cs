using KianaBH.GameServer.Game.Player;
using KianaBH.Util;
using Newtonsoft.Json.Linq;

namespace KianaBH.GameServer.Game.GodWar;

/// <summary>JToken 读写小工具：让 JSON 状态操作接近 7.0apk godwar70.py 的 dict 风格。</summary>
public static class GJ
{
    public static JObject O(this JToken? t) => (JObject)t!;
    public static JArray A(this JToken? t) => (JArray)t!;

    public static int I(this JToken? t, string k, int d = 0)
        => t is JObject o && o.TryGetValue(k, out var v) && v.Type != JTokenType.Null ? v.Value<int>() : d;

    public static long L(this JToken? t, string k, long d = 0)
        => t is JObject o && o.TryGetValue(k, out var v) && v.Type != JTokenType.Null ? v.Value<long>() : d;

    public static uint U(this JToken? t, string k, uint d = 0)
        => t is JObject o && o.TryGetValue(k, out var v) && v.Type != JTokenType.Null ? v.Value<uint>() : d;

    public static bool B(this JToken? t, string k, bool d = false)
        => t is JObject o && o.TryGetValue(k, out var v) && v.Type != JTokenType.Null ? v.Value<bool>() : d;

    public static string S(this JToken? t, string k, string d = "")
        => t is JObject o && o.TryGetValue(k, out var v) && v.Type == JTokenType.String ? v.Value<string>() ?? d : d;

    public static JObject? JO(this JToken? t, string k)
        => t is JObject o && o.TryGetValue(k, out var v) && v is JObject j ? j : null;

    public static JArray? JA(this JToken? t, string k)
        => t is JObject o && o.TryGetValue(k, out var v) && v is JArray a ? a : null;

    public static JObject EO(this JToken? t, string k)
    {
        var o = (JObject)t!;
        if (o[k] is JObject j) return j;
        var n = new JObject();
        o[k] = n;
        return n;
    }

    public static JArray EA(this JToken? t, string k)
    {
        var o = (JObject)t!;
        if (o[k] is JArray a) return a;
        var n = new JArray();
        o[k] = n;
        return n;
    }

    public static int AsI(this JToken? t, int d = 0)
        => t == null || t.Type == JTokenType.Null ? d : t.Value<int>();

    public static bool AsB(this JToken? t)
        => t != null && t.Type != JTokenType.Null && t.Value<bool>();

    public static List<int> AsInts(this JToken? t)
        => t is JArray a ? a.Select(x => x.AsI()).ToList() : new List<int>();

    public static List<int> Ints(params int[] v) => v.ToList();

    public static JArray JArr(IEnumerable<int> v) => new(v.Select(x => (JToken)x));

    public static JArray JArr(IEnumerable<long> v) => new(v.Select(x => (JToken)x));

    public static JArray JArr(IEnumerable<uint> v) => new(v.Select(x => (JToken)(long)x));
}

/// <summary>
/// 往世乐土（GodWar / Elysian Realm）7.0apk 对齐实现。
/// 参考：7.0apk server70/godwar70.py（GodWar 主流程）+ 其 data/godwar_tales.json、godwar_events.json；
/// 常量表已导出为 Config/Data/godwar_70.json。状态保存在 PlayerData.GodWarData（JSON 字符串）。
/// </summary>
public static partial class GodWar70
{
    public static readonly Logger Log = new("GodWar70");

    public const int GodWarId = 1;
    public const int BeginTime = 1614592800;
    // 必须小于 int32 上限 2147483647，否则客户端时间窗判断溢出误判「维护中」（7.0apk 同注释）
    public const int EndTime = 2082758399;
    public const int MaxSupportPoint = 95;
    public const int TicketId = 1;
    public const int TicketMaterial = 119701;
    public const int GiftMaterial = 119702;
    public const int TalentMaterial = 119703;
    public const int HpFull = 10000;
    public const int RefreshLimit = 3;
    public const int ShopTeleport = 100;
    public const int DeepBossTeleport = 30001;
    public const int ShopEvent = 80000101;
    public const int ChangeEvent = 800002;
    public const int RecoverEvent = 800003;
    public const int MaxSupportAvatarPoint = 95;

    // ------------------------------------------------------------ 配置加载

    private static JObject? _cfg;

    public static JObject Cfg => _cfg ??= LoadCfg();

    private static JObject LoadCfg()
    {
        var path = Path.Combine(ConfigManager.Config.Path.DataPath, "godwar_70.json");
        try
        {
            return JObject.Parse(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            Log.Error($"[GodWar70] load godwar_70.json failed: {ex.Message}");
            return new JObject();
        }
    }

    public static JObject Catalog => Cfg["catalog"]!.O();
    public static JObject Weekly => Catalog["weekly"]!.O();
    public static JObject RawBuffRows => Catalog["buff_catalog"]!.O();
    public static JObject ExtraItemSuits => Catalog["extra_item_suits"]!.O();
    public static JObject RoomEventsMap => Cfg["room_events"]!.O();

    private static Dictionary<int, JObject>? _tales;
    public static List<JObject> TalesList => (Catalog["tales"] as JArray ?? new JArray()).Select(x => x.O()).ToList();
    public static Dictionary<int, JObject> Tales => _tales ??= TalesList.ToDictionary(x => x.I("tale_id"), x => x);

    private static Dictionary<int, JObject>? _buffRows;
    public static Dictionary<int, JObject> BuffRowMap =>
        _buffRows ??= RawBuffRows.Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.O());

    private static Dictionary<int, JObject>? _roomEvents;
    public static Dictionary<int, JObject> RoomEvents =>
        _roomEvents ??= RoomEventsMap.Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.O());

    private static Dictionary<int, int[][]>? _rooms2;
    public static Dictionary<int, int[][]> Rooms =>
        _rooms2 ??= Cfg["rooms"]!.O().Properties().ToDictionary(
            p => int.Parse(p.Name),
            p => p.Value.A().Select(r => r.A().Select(x => x.AsI()).ToArray()).ToArray());

    private static Dictionary<int, int[]>? _stageEvents;
    public static Dictionary<int, int[]> StageEvents =>
        _stageEvents ??= Cfg["stage_events"]!.O().Properties().ToDictionary(
            p => int.Parse(p.Name), p => p.Value.A().Select(x => x.AsI()).ToArray());

    public static Dictionary<int, int> LobbieMap => Cfg["lobbies"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.AsI());
    public static Dictionary<int, JArray> LobbyStartEvents => Cfg["lobby_start_events"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.A());
    public static Dictionary<int, int[][]> LobbyProps => Cfg["lobby_props"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.A().Select(r => r.A().Select(x => x.AsI()).ToArray()).ToArray());
    public static HashSet<int> StoryNodes => Cfg["story_nodes"]!.A().Select(x => x.AsI()).ToHashSet();
    public static Dictionary<int, int> AvatarSchedules => Cfg["avatar_schedules"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.AsI());
    public static Dictionary<int, int> StartEvents => Cfg["start_events"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.AsI());
    public static Dictionary<int, HashSet<int>> ResumeEvents => Cfg["resume_events"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.A().Select(x => x.AsI()).ToHashSet());
    public static HashSet<int> AuxEvents => Cfg["aux_events"]!.A().Select(x => x.AsI()).ToHashSet();
    public static Dictionary<int, int> EnterEvents => Cfg["enter_events"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.AsI());
    public static Dictionary<int, int> CoinIds => Cfg["coin_ids"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.AsI());
    public static List<int> SupportAvatars => Cfg["support_avatars"]!.A().Select(x => x.AsI()).ToList();
    public static Dictionary<int, int> AvatarRoles => Cfg["avatar_roles"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.AsI());
    public static HashSet<int> Keepsakes => Cfg["keepsakes"]!.A().Select(x => x.AsI()).ToHashSet();
    public static Dictionary<int, int[]> TalentCosts => Cfg["talent_costs"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.A().Select(x => x.AsI()).ToArray());
    public static Dictionary<int, int> RoleLimits => Cfg["role_limits"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.AsI());
    public static int[] RelationCosts => Cfg["relation_costs"]!.A().Select(x => x.AsI()).ToArray();
    public static int[] AvatarRelationCosts => Cfg["avatar_relation_costs"]!.A().Select(x => x.AsI()).ToArray();
    public static Dictionary<int, int[]> Stories => Cfg["stories"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.A().Select(x => x.AsI()).ToArray());
    public static Dictionary<int, int> SiteBuffEvents => Cfg["site_buff_events"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.AsI());
    public static Dictionary<int, int> TeleportToSuit => Cfg["teleport_to_suit"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.AsI());
    public static Dictionary<int, int> SuitBuffEvent => Cfg["suit_buff_event"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.AsI());
    public static Dictionary<int, int> SuitPoolId => Cfg["suit_pool_id"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.AsI());
    public static HashSet<int> ExclusiveRoles => Cfg["exclusive_roles"]!.A().Select(x => x.AsI()).ToHashSet();
    public static Dictionary<int, int[]> ExclusiveSignets => Cfg["exclusive_signets"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.A().Select(x => x.AsI()).ToArray());
    public static Dictionary<int, int[]> ArmorSignets => Cfg["armor_signets"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.A().Select(x => x.AsI()).ToArray());
    public static HashSet<int> FlameChaserAvatars => Cfg["flame_chaser_avatars"]!.A().Select(x => x.AsI()).ToHashSet();
    public static HashSet<int> OpeningDoubleEgoPunishBuffs => Cfg["opening_double_ego_punish_buffs"]!.A().Select(x => x.AsI()).ToHashSet();
    public static HashSet<int> CombatOverallWhitelist => Cfg["combat_overall_whitelist"]!.A().Select(x => x.AsI()).ToHashSet();
    public static Dictionary<int, int[]> DeepShops => Cfg["deep_shops"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.A().Select(x => x.AsI()).ToArray());
    public static Dictionary<int, JObject> WeeklyBosses => Cfg["weekly_bosses"]!.O().Properties().ToDictionary(p => int.Parse(p.Name), p => p.Value.O());
    public static JObject InitialMaterials => Cfg["initial_materials"]!.O();
    public static int[] TeleportIds => Enumerable.Range(101, 13).ToArray();

    public static JArray CF(string key) => (Cfg["consts"]?[key] as JArray) ?? new JArray();
    public static HashSet<int> ShopStageIds => (Cfg["consts"]?["SHOP_STAGE_IDS"] as JArray ?? new JArray()).Select(x => x.AsI()).ToHashSet();
    public static HashSet<int> WeeklyStageIds => (Cfg["consts"]?["WEEKLY_STAGE_IDS"] as JArray ?? new JArray()).Select(x => x.AsI()).ToHashSet();

    // ------------------------------------------------------------ 通用工具

    public static List<int> Ids(IEnumerable<int> values)
    {
        var res = new List<int>();
        var seen = new HashSet<int>();
        foreach (int v in values)
            if (v > 0 && seen.Add(v)) res.Add(v);
        return res;
    }

    public static List<int> Ids(JToken? arr) => Ids(arr.AsInts());

    public static int MainAvatarId(JObject run)
    {
        var avatars = run.JO("challenge")?.JA("avatar_list");
        if (avatars == null || avatars.Count == 0) return 0;
        return avatars[0]?.O().I("avatar_id") ?? 0;
    }

    public static JObject BuffRow(int buffId) => BuffRowMap[buffId];

    public static int BuffMaxLevel(int buffId)
        => BuffRow(buffId).JA("levels")!.Select(x => x.AsI()).Max();

    public static int CoreBranch(int group) => group is 11 or 12 ? group - 10 : group;

    public static List<int> Sample(List<int> pool, int k, long seed)
    {
        var rng = new Random((int)(seed & 0x7fffffff));
        var arr = pool.ToList();
        int n = arr.Count;
        var res = new List<int>();
        for (int i = 0; i < k && n > 0; i++)
        {
            int j = rng.Next(n);
            res.Add(arr[j]);
            arr[j] = arr[n - 1];
            n--;
        }
        return res;
    }

    public static int RandInt(int min, int maxExclusive, long seed)
    {
        var rng = new Random((int)(seed & 0x7fffffff));
        return rng.Next(min, maxExclusive);
    }

    // ------------------------------------------------------------ 点位/路线（对应 godwar70.py helper）

    public static int[]? OverrideRoom(JObject run, int floor)
    {
        var ov = run.JO("room_overrides")?.JO(floor.ToString());
        if (ov != null)
            return new[] { ov.I("0", ov[0]?.AsI() ?? 0), ov.I("1", ov[1]?.AsI() ?? 0), ov.I("2", ov[2]?.AsI() ?? 0) };
        return null;
    }

    public static int[] OverrideRoomArr(JObject run, int floor)
    {
        var a = run.JO("room_overrides")?[floor.ToString()] as JArray;
        return a != null ? a.Select(x => x.AsI()).ToArray() : Array.Empty<int>();
    }

    public static List<int[]> RouteRows(int taleId, JObject run)
    {
        if (IsWeekly(run))
        {
            var rooms = run.JA("rooms") ?? new JArray();
            return rooms.Select(r => r.A().Select(x => x.AsI()).ToArray()).ToList();
        }
        var baseRooms = Rooms[taleId];
        var events = StageEvents[taleId];
        var outList = new List<int[]>();
        for (int i = 0; i < baseRooms.Length; i++)
            outList.Add(new[] { baseRooms[i][0], baseRooms[i][1], baseRooms[i][2], events[i] });
        return outList;
    }

    public static int RoomCount(int taleId, JObject run) => RouteRows(taleId, run).Count;

    public static bool IsWeekly(JObject run) => run.I("route_version") == 1 && (run["rooms"] is JArray { Count: > 0 });

    /// <summary>返回 (area/site, stage, follow, stage_event)。</summary>
    public static int[] Room(JObject run, int taleId)
    {
        int floor = run.I("floor");
        var ov = run.JO("room_overrides")?[floor.ToString()] as JArray;
        if (ov != null && ov.Count >= 4)
            return new[] { ov[0].AsI(), ov[1].AsI(), ov[2].AsI(), ov[3].AsI() };
        var row = RouteRows(taleId, run)[floor - 1];
        return new[] { row[0], row[1], row[2], row[3] };
    }

    public static int[] WeeklyShop(int floor)
    {
        if (DeepShops.TryGetValue(floor, out var r)) return r;
        return floor switch
        {
            6 => new[] { 175641, 401726, 560050161 },
            10 => new[] { 175643, 401730, 560051101 },
            14 => new[] { 175645, 401734, 560051141 },
            _ => Array.Empty<int>()
        };
    }

    public static bool RegularBossRoom(JObject run) => IsWeekly(run) && run.I("floor") == 17;

    public static bool IsShop(JObject run) => run.B("in_shop");

    public static int[] NextRoom(int taleId, JObject run, int portal)
    {
        int floor = run.I("floor") + 1;
        var rows = RouteRows(taleId, run);
        int[] row = rows[floor - 1];
        int site = row[0], stage = row[1], follow = row[2], stageEvent = row[3];
        var shop = IsWeekly(run) ? WeeklyShop(floor) : (DeepShops.TryGetValue(floor, out var ds) ? ds : Array.Empty<int>());
        if (taleId == 30 && portal == ShopTeleport && shop.Length > 0)
        {
            stage = shop[0]; follow = shop[1]; stageEvent = shop[2];
        }
        if (IsWeekly(run) && WeeklyBosses.TryGetValue(portal, out var boss))
        {
            stage = boss.I("stage"); follow = boss.I("follow"); stageEvent = boss.I("event");
        }
        return new[] { site, stage, follow, stageEvent };
    }

    public static int BuffEvent(int taleId, JObject run)
    {
        int floor = run.I("floor");
        if (IsWeekly(run))
            return Weekly.JO("buff_events")![Room(run, taleId)[0].ToString()]!.AsI();
        if (taleId == 1) return 200000 + Room(run, taleId)[0];
        if (taleId == 20 && floor >= 13) return new[] { 560004360, 560004361, 560004362, 560004372, 560004363 }[floor - 13];
        if (taleId == 30 && floor >= 16) return new[] { 560005037, 560005035 }[floor - 16];
        return SiteBuffEvents[taleId] + floor - 1;
    }

    public static JArray BuffRows(JObject run)
    {
        var arr = new JArray();
        var buffs = run.JO("buffs");
        if (buffs == null) return arr;
        foreach (var p in buffs.Properties())
            arr.Add(new JObject { ["buff_id"] = int.Parse(p.Name), ["buff_level"] = p.Value.AsI() });
        return arr;
    }

    public static int TeleportEvent(int teleport)
    {
        if (WeeklyBosses.TryGetValue(teleport, out var boss)) return boss.I("door_event");
        if (teleport == DeepBossTeleport) return 300301;
        return 300000 + teleport;
    }

    public static (int score, int coins) RoomReward(JObject run, int stage)
    {
        JObject? meta = IsWeekly(run) ? Weekly.JO("stage_meta")?.JO(stage.ToString()) : null;
        if (meta == null) return (100, 80);
        int ratio = Weekly.JO("score_ratios")!.Value<int>(run.I("punish_level").ToString());
        return (meta.I("Score") * ratio / 100, 40);
    }

    public static List<int> Portals(JObject run, int taleId, IEnumerable<int>? previous = null)
    {
        var res = new List<int>();
        if (run.I("floor") == RoomCount(taleId, run)) return res;
        if (RegularBossRoom(run)) return WeeklyBosses.Keys.ToList();
        if (taleId == 30 && run.I("floor") == 16) return new List<int> { DeepBossTeleport };
        int floor = run.I("floor");
        var rng = new Random((int)((run.JO("challenge")!.I("random_seed") + 31 * floor + run.I("portal_roll")) & 0x7fffffff));
        var excluded = new HashSet<int>();
        if (previous != null)
            foreach (int tp in previous)
                if (TeleportIds.Contains(tp)) excluded.Add(CurrentSuit(run, tp));
        var pool = TeleportIds.Where(tp => !excluded.Contains(CurrentSuit(run, tp))).ToList();
        var choices = new List<int>();
        {
            var arr = pool.ToList();
            int n = arr.Count;
            for (int i = 0; i < 3 && n > 0; i++)
            {
                int j = rng.Next(n);
                choices.Add(arr[j]);
                arr[j] = arr[n - 1];
                n--;
            }
        }
        if (taleId == 30 && floor == 15) return new List<int> { ShopTeleport };
        if (IsWeekly(run))
        {
            int f = floor + 1;
            int? period = f switch { 5 => 0, 6 => 0, 9 => 1, 10 => 1, 13 => 2, 14 => 2, _ => null };
            var periods = (run.JA("shop_periods") ?? new JArray()).Select(x => x.AsI()).ToList();
            if (period != null && !periods.Contains(period.Value))
                choices[choices.Count - 1] = ShopTeleport;
        }
        else if (floor is 4 or 8 or 12 || (taleId != 30 && floor == 16))
        {
            choices[choices.Count - 1] = ShopTeleport;
        }
        return choices;
    }

    public static int CurrentSuit(JObject run, int? teleport = null)
    {
        int tp = teleport ?? run.I("teleport");
        int suit = TeleportToSuit.TryGetValue(tp, out var s) ? s : 8;
        if (suit == 8 && !ExclusiveRoles.Contains(MainAvatarId(run))) return 1;
        return suit;
    }

    public static List<int> OpeningEgoChoices(JObject run)
    {
        var buffs = run.JO("challenge")?.JA("punish_buff_id_list")?.Select(x => x.AsI()).ToList() ?? new List<int>();
        bool hasWeatherDouble = buffs.Any(b => OpeningDoubleEgoPunishBuffs.Contains(b));
        bool flame = FlameChaserAvatars.Contains(MainAvatarId(run));
        int baseV = flame || hasWeatherDouble ? 2 : 1;
        return new List<int> { Math.Max(baseV, run.I("opening_ego_choices", 1)) };
    }

    public static JObject WeeklySchedule(long now, JObject data)
    {
        var schedules = Weekly.JA("schedules")!;
        var raw = data["gm_config"];
        int overrideId = data.I("godwar_weekly_schedule");
        if (overrideId != 0)
        {
            foreach (var row in schedules)
                if (row.O().I("id") == overrideId) return row.O();
        }
        int idx = (int)(((now - 1694980800) / 604800 % schedules.Count + schedules.Count) % schedules.Count);
        return schedules[idx].O();
    }

    public static List<int> ExclusivePool(JObject run)
    {
        int aid = MainAvatarId(run);
        int rank = Math.Max(0, Math.Min(15, run.I("armor_level", 1)));
        var armor = ArmorSignets.TryGetValue(aid, out var arr) ? arr : Array.Empty<int>();
        var unlocked = armor.Take(rank / 3).ToHashSet();
        var owned = run.JO("buffs") ?? new JObject();
        var pool = new List<int>();
        if (!ExclusiveSignets.TryGetValue(aid, out var bases)) return pool;
        foreach (int baseId in bases)
        {
            int enhanced = baseId + 10000;
            if (owned[baseId.ToString()] != null || owned[enhanced.ToString()] != null) continue;
            if (unlocked.Contains(baseId) && BuffRowMap.TryGetValue(enhanced, out var row)
                && row.I("group") == aid && row.I("quality") == 4 && row.I("suit") == 8)
                pool.Add(enhanced);
            else
                pool.Add(baseId);
        }
        return pool;
    }

    public static List<int> EligibleBuffIds(JObject run, int suit = 0, bool upgrades = false)
    {
        int avatar = MainAvatarId(run);
        var owned = new Dictionary<int, int>();
        var ownedObj = run.JO("buffs");
        if (ownedObj != null)
            foreach (var p in ownedObj.Properties())
                if (int.TryParse(p.Name, out int bid)) owned[bid] = p.Value.AsI();
        var exclusive = ExclusivePool(run).ToHashSet();
        var basics = new Dictionary<int, HashSet<string>>();
        var branches = new Dictionary<int, int>();
        foreach (int buff in owned.Keys.OrderBy(x => x))
        {
            if (!BuffRowMap.TryGetValue(buff, out var row)) continue;
            int q = row.I("quality");
            if (q == 1) { var st = basics.TryGetValue(row.I("suit"), out var hs) ? hs : basics[row.I("suit")] = new HashSet<string>(); st.Add(row.S("ability")); }
            else if (q == 3) branches[row.I("suit")] = CoreBranch(row.I("group"));
        }
        var variants = new Dictionary<string, int>();
        foreach (var kv in BuffRowMap.OrderBy(x => x.Key))
        {
            int buff = kv.Key; var row = kv.Value;
            int family = row.I("suit"), quality = row.I("quality"), group = row.I("group");
            if (suit != 0 && suit != family) continue;
            if (quality == 4) { if (!exclusive.Contains(buff)) continue; }
            else if (family == 8 || (group >= 100 && group != avatar)) continue;
            if (quality == 2 && (!branches.TryGetValue(family, out int br) || br != CoreBranch(group))) continue;
            if (quality == 3 && (branches.ContainsKey(family) || (basics.TryGetValue(family, out var bs) ? bs.Count : 0) < 3)) continue;
            string ability = row.S("ability");
            if (!variants.TryGetValue(ability, out int prev)) { variants[ability] = buff; continue; }
            bool prevOwned = owned.ContainsKey(prev), curOwned = owned.ContainsKey(buff);
            if ((!curOwned) .CompareTo(!prevOwned) < 0 || ((!curOwned) == (!prevOwned) && buff < prev)) variants[ability] = buff;
        }
        return variants.Values
            .Where(b => !owned.ContainsKey(b) || (upgrades && BuffRowMap[b].JA("levels")!.Any(x => x.AsI() == owned[b] + 1)))
            .OrderBy(x => x).ToList();
    }

    public static int AcquisitionLevel(JObject run, int buff)
    {
        var row = BuffRow(buff);
        int suit = row.I("suit");
        var challenge = run.JO("challenge") ?? new JObject();
        int bonus = 0;
        foreach (string slot in new[] { "extra_item_id", "assistant_extra_item_id" })
        {
            int item = challenge.I(slot);
            bool grants = (item >= 119314 && item <= 119319) || (item >= 119331 && item <= 119348 && item != 119332);
            if (grants && ExtraItemSuits.TryGetValue(item.ToString(), out var es) && es.AsI() == suit) bonus++;
        }
        var punish = challenge.JA("punish_buff_id_list")?.Select(x => x.AsI()).ToHashSet() ?? new HashSet<int>();
        if (row.I("quality") == 1 && ((punish.Contains(2433) && (suit == 11 || suit == 13)) || (punish.Contains(2449) && (suit == 4 || suit == 5))))
            bonus += 2;
        var levels = row.JA("levels")!.Select(x => x.AsI()).ToList();
        return levels.Where(l => l <= 1 + bonus).DefaultIfEmpty(levels.Min()).Max();
    }

    public static List<int> OrdinaryCandidates(JObject run, int suit = 0)
        => EligibleBuffIds(run, suit).Where(b => BuffRow(b).I("quality") != 3).ToList();

    public static bool RewardPending(JObject run)
    {
        if (run.B("finished")) return false;
        if (run.I("core_suit") != 0)
            return EligibleBuffIds(run, run.I("core_suit")).Any(b => BuffRow(b).I("quality") == 3);
        if (run.B("in_shop") || !run.B("stage_cleared") || (run.JA("portals")?.Count ?? 0) == 0) return false;
        return run.B("reward_remaining", (run.JA("candidates")?.Count ?? 0) > 0) && OrdinaryCandidates(run).Count > 0;
    }

    public static List<int> RollBuffs(JObject run, int teleport)
    {
        long seed = run.JO("challenge")!.I("random_seed") + 31L * run.I("floor") + 101L * run.I("buff_roll")
                    + 7879L * (run.JA("reward_selected")?.Count ?? 0);
        int suit = CurrentSuit(run, teleport);
        var pool = OrdinaryCandidates(run, suit);
        if (pool.Count == 0) pool = OrdinaryCandidates(run);
        return Sample(pool, Math.Min(3, pool.Count), seed);
    }

    public static HashSet<int> ShopEligibleBuffIds(JObject run)
        => EligibleBuffIds(run, upgrades: true).Where(b => BuffRow(b).I("suit") != 8 && BuffRow(b).I("quality") is 1 or 2).ToHashSet();

    public static int ShopBuffCost(int buff, int level)
    {
        int[] prices = BuffRow(buff).I("quality") == 2 ? new[] { 306, 102, 127, 153 } : new[] { 229, 76, 102, 127 };
        return prices[Math.Min(level, prices.Length - 1)];
    }

    public static int ShopPrice(JObject run, int baseCost)
        => baseCost * (run.JO("buffs")?["581108"] != null ? 90 : 100) / 100;

    public static int ShopRefreshCost(JObject run)
    {
        int free = run.JO("buffs")?["581107"] != null ? 2 : 1;
        int count = run.I("shop_refresh_count");
        return Math.Max(0, count - free + 1) * 80;
    }

    public static JObject UpgradeOffer(JObject run, int buff, int index)
    {
        int level = run.JO("buffs")!.I(buff.ToString());
        return new JObject
        {
            ["goods_type"] = 2, ["goods_num"] = 1, ["goods_idx"] = index,
            ["coin_cost"] = ShopPrice(run, ShopBuffCost(buff, level)),
            ["levelup_buff_goods"] = new JObject { ["buff_id"] = buff, ["buff_cur_level"] = level }
        };
    }

    public static JArray ShopStock(JObject run)
    {
        run["shop_revision"] = run.I("shop_revision") + 1;
        long baseV = run.I("shop_revision") * 128L;
        long shopRandom = run.L("shop_random");
        var rng = new Random((int)(shopRandom & 0x7fffffff));
        var eligible = ShopEligibleBuffIds(run).OrderBy(x => x).ToList();
        var ownedBuffs = run.JO("buffs") ?? new JObject();
        var available = eligible.Where(b => ownedBuffs[b.ToString()] == null).ToList();
        var stock = new JArray();
        int k = Math.Min(6, available.Count);
        var picked = new List<int>();
        {
            var arr = available.ToList(); int n = arr.Count;
            for (int i = 0; i < k && n > 0; i++) { int j = rng.Next(n); picked.Add(arr[j]); arr[j] = arr[n - 1]; n--; }
        }
        int idx = 1;
        foreach (int buff in picked)
        {
            stock.Add(new JObject
            {
                ["goods_type"] = 1, ["goods_num"] = 1, ["goods_idx"] = idx++,
                ["coin_cost"] = ShopPrice(run, ShopBuffCost(buff, 0)),
                ["buff_goods"] = new JObject { ["buff_id"] = buff, ["buff_init_level"] = AcquisitionLevel(run, buff) }
            });
        }
        foreach (int buff in eligible)
        {
            if (ownedBuffs[buff.ToString()] != null)
                stock.Add(UpgradeOffer(run, buff, stock.Count + 1));
        }
        if (stock.Count == 0)
        {
            int avatar = MainAvatarId(run);
            var soldOut = ownedBuffs.Properties().Select(p => int.Parse(p.Name))
                .Where(b => BuffRowMap.ContainsKey(b) && BuffRow(b).I("quality") == 1 && BuffRow(b).I("suit") != 8
                            && (BuffRow(b).I("group") < 100 || BuffRow(b).I("group") == avatar))
                .OrderBy(x => x).Take(6).ToList();
            idx = 1;
            foreach (int buff in soldOut)
                stock.Add(new JObject
                {
                    ["goods_type"] = 1, ["goods_num"] = 0, ["goods_idx"] = idx++,
                    ["coin_cost"] = ShopPrice(run, ShopBuffCost(buff, 0)),
                    ["buff_goods"] = new JObject { ["buff_id"] = buff, ["buff_init_level"] = ownedBuffs.I(buff.ToString()) }
                });
        }
        foreach (var item in stock)
            item.O()["goods_idx"] = item.O().I("goods_idx") + baseV;
        return stock;
    }

    // ------------------------------------------------------------ 玩家状态辅助

    public static JObject LoadState(PlayerInstance player)
    {
        if (string.IsNullOrWhiteSpace(player.Data.GodWarData))
            return new JObject();
        try { return JObject.Parse(player.Data.GodWarData!); }
        catch { return new JObject(); }
    }

    public static void SaveState(PlayerInstance player, JObject state)
    {
        player.Data.GodWarData = state.ToString(Newtonsoft.Json.Formatting.None);
        KianaBH.Database.DatabaseHelper.MarkDirty(player.Uid);
    }

    public static HashSet<int> OwnedAvatars(PlayerInstance player)
    {
        var res = new HashSet<int>();
        try
        {
            var av = player.AvatarManager?.AvatarData?.Avatars;
            if (av != null)
                foreach (var a in av) res.Add(a.AvatarId);
        }
        catch { }
        res.Remove(316); res.Remove(805);
        return res;
    }
}
