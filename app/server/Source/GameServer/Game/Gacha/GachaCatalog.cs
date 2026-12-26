using KianaBH.Data;
using KianaBH.Util;
using Newtonsoft.Json;

namespace KianaBH.GameServer.Game.Gacha;

/// <summary>一条掉落规则（对齐 7.0 run\gacha*.json 的 drop 结构）。</summary>
public class GachaDrop
{
    [JsonProperty("kind")] public string Kind { get; set; } = "";
    [JsonProperty("id")] public uint Id { get; set; }
    [JsonProperty("rarity")] public uint Rarity { get; set; }
    [JsonProperty("num")] public uint Num { get; set; } = 1;
    [JsonProperty("weight")] public int Weight { get; set; }
    [JsonProperty("featured")] public bool Featured { get; set; }
    [JsonProperty("pity")] public bool Pity { get; set; }
}

/// <summary>一个卡池（对齐 7.0 池配置字段）。</summary>
public class GachaPool
{
    [JsonProperty("id")] public int Id { get; set; }
    [JsonProperty("gacha_type")] public uint GachaType { get; set; }
    [JsonProperty("title")] public string Title { get; set; } = "";
    [JsonProperty("content")] public string Content { get; set; } = "";
    [JsonProperty("title_image")] public string TitleImage { get; set; } = "";
    [JsonProperty("bg_image")] public string BgImage { get; set; } = "";
    [JsonProperty("video_cg_key")] public string VideoCgKey { get; set; } = "";
    [JsonProperty("display_video_avatar")] public uint DisplayVideoAvatar { get; set; }
    [JsonProperty("gacha_id")] public uint GachaId { get; set; }
    [JsonProperty("ticket_hcoin_cost")] public uint TicketHcoinCost { get; set; } = 280;
    [JsonProperty("ticket_material_id")] public uint TicketMaterialId { get; set; }
    [JsonProperty("display_max_times")] public uint DisplayMaxTimes { get; set; } = 100;
    [JsonProperty("guarantee_count")] public uint GuaranteeCount { get; set; }
    [JsonProperty("guarantee_up_count")] public uint GuaranteeUpCount { get; set; }
    [JsonProperty("ex_id")] public uint ExId { get; set; }
    [JsonProperty("ex_energy_need")] public uint ExEnergyNeed { get; set; } = 210;
    [JsonProperty("ex_energy_per_draw")] public uint ExEnergyPerDraw { get; set; } = 50;
    [JsonProperty("up_avatar_id")] public uint UpAvatarId { get; set; }
    [JsonProperty("drops")] public List<GachaDrop> Drops { get; set; } = [];
}

public class GachaEquipRow
{
    [JsonProperty("rarity")] public uint Rarity { get; set; }
    [JsonProperty("max_rarity")] public uint MaxRarity { get; set; }
}

public class GachaAvatarRow
{
    public uint AvatarId { get; set; }
    [JsonProperty("unlock_star")] public uint UnlockStar { get; set; }
    [JsonProperty("card_id")] public uint AvatarCardId { get; set; }
    [JsonProperty("fragment_id")] public uint AvatarFragmentId { get; set; }
    [JsonProperty("initial_weapon")] public uint InitialWeapon { get; set; }
    [JsonProperty("avatar_type")] public uint AvatarType { get; set; }
}

public class GachaFragmentRow
{
    [JsonProperty("gacha_display_rarity")] public uint GachaDisplayRarity { get; set; }
    [JsonProperty("avatar_id")] public uint AvatarId { get; set; }
}

public class GachaCatalogFile
{
    [JsonProperty("ticket_material_id")] public uint TicketMaterialId { get; set; } = 1103;
    [JsonProperty("ticket_keep")] public uint TicketKeep { get; set; } = 999;
    [JsonProperty("pools")] public List<GachaPool> Pools { get; set; } = [];
    [JsonProperty("weapons")] public Dictionary<string, GachaEquipRow> Weapons { get; set; } = [];
    [JsonProperty("stigmata")] public Dictionary<string, GachaEquipRow> Stigmata { get; set; } = [];
    [JsonProperty("avatars")] public Dictionary<string, GachaAvatarRow> Avatars { get; set; } = [];
    [JsonProperty("card_to_avatar")] public Dictionary<string, uint> CardToAvatar { get; set; } = [];
    [JsonProperty("fragments")] public Dictionary<string, GachaFragmentRow> Fragments { get; set; } = [];
    [JsonProperty("materials")] public List<uint> Materials { get; set; } = [];
}

/// <summary>
/// 补给卡池配置（Config/Data/gacha_85.json，文本比对热加载，改完退出再进补给页即可生效）。
/// 结构对齐 7.0apk 的 gacha_catalog.json：池子 + 装备/角色/卡/碎片/材料目录。
/// </summary>
public static class GachaCatalog
{
    private static readonly Logger Log = new("Gacha");
    private static readonly object Gate = new();
    private static string _lastText = "";
    private static GachaCatalogFile _cfg = new();

    public static string FilePath => Path.Combine(ConfigManager.Config.Path.DataPath, "gacha_85.json");

    /// <summary>GM 卡池设置写出的覆盖文件（gacha_pool_&lt;池id&gt;.json，只存 featured/pity 特殊掉落 + 池元数据）。</summary>
    public static string OverridePath(int poolId)
        => Path.Combine(ConfigManager.Config.Path.DataPath, $"gacha_pool_{poolId}.json");

    private static GachaCatalogFile Load()
    {
        lock (Gate)
        {
            try
            {
                string path = FilePath;
                if (!File.Exists(path))
                {
                    if (_lastText != "") { _lastText = ""; _cfg = new GachaCatalogFile(); }
                    return _cfg;
                }
                string text = File.ReadAllText(path);
                // GM 覆盖文件参与热加载判定：改 gacha_pool_N.json 或 gacha_85.json 都会重读
                var overrides = new SortedDictionary<int, string>();
                foreach (string f in Directory.GetFiles(Path.GetDirectoryName(path)!, "gacha_pool_*.json"))
                {
                    string name = Path.GetFileName(f);
                    string mid = name.Substring("gacha_pool_".Length, name.Length - "gacha_pool_".Length - ".json".Length);
                    if (!int.TryParse(mid, out int pid)) continue;
                    try { overrides[pid] = File.ReadAllText(f); }
                    catch (Exception ex) { Log.Warn($"[Gacha] read {name} failed: {ex.Message}"); }
                }
                string cacheKey = text;
                foreach (var kv in overrides) cacheKey += $"\n###pool{kv.Key}###{kv.Value}";
                if (cacheKey == _lastText) return _cfg;

                var loaded = JsonConvert.DeserializeObject<GachaCatalogFile>(text) ?? new GachaCatalogFile();
                loaded.Pools ??= [];
                loaded.Avatars ??= [];
                loaded.Weapons ??= [];
                loaded.Stigmata ??= [];
                loaded.CardToAvatar ??= [];
                loaded.Fragments ??= [];
                loaded.Materials ??= [];
                // 对齐 7.0apk gm70.py 的合并规则：基础池普通掉落（非 featured 非 pity）保留，
                // 只把 GM 保存的特殊掉落（featured/pity）替换进来；池元数据以覆盖文件为准。
                for (int i = 0; i < loaded.Pools.Count; i++)
                {
                    GachaPool pool = loaded.Pools[i];
                    if (!overrides.TryGetValue(pool.Id, out string? ovText)) continue;
                    GachaPool? ov = null;
                    try { ov = JsonConvert.DeserializeObject<GachaPool>(ovText); }
                    catch (Exception ex) { Log.Warn($"[Gacha] gacha_pool_{pool.Id}.json parse failed, ignored: {ex.Message}"); }
                    if (ov == null) continue;
                    var normal = pool.Drops.Where(d => !d.Featured && !d.Pity).ToList();
                    var special = (ov.Drops ?? []).Where(d => d.Featured || d.Pity).ToList();
                    ov.Drops = normal.Concat(special).ToList();
                    loaded.Pools[i] = ov;
                    Log.Info($"[Gacha] applied gacha_pool_{pool.Id}.json -> special={special.Count}, normal={normal.Count}");
                }
                _cfg = loaded;
                _lastText = cacheKey;
                // 目录里 avatarId 是字典键，回填到行里方便反查（卡 -> 角色、碎片 -> 角色）
                foreach (var kv in _cfg.Avatars)
                    if (uint.TryParse(kv.Key, out var aid)) kv.Value.AvatarId = aid;
                Log.Info($"[Gacha] loaded gacha_85.json -> {_cfg.Pools.Count} pool(s)");
                return _cfg;
            }
            catch (Exception ex)
            {
                Log.Warn($"[Gacha] load gacha_85.json failed: {ex.Message}");
                return _cfg;
            }
        }
    }

    public static uint TicketMaterialId => Load().TicketMaterialId;
    public static uint TicketKeep => Load().TicketKeep;

    public static List<GachaPool> Pools => Load().Pools ?? [];

    public static GachaPool? Pool(uint gachaType)
    {
        foreach (var p in Pools)
            if (p.GachaType == gachaType) return p;
        return null;
    }

    public static uint TicketFor(GachaPool pool)
        => pool.TicketMaterialId != 0 ? pool.TicketMaterialId : TicketMaterialId;

    /// <summary>补给卡（1101~1115 段）按 7.0 锁定 999，不做扣除也不拦数量。</summary>
    public static bool IsTicket(uint materialId) => materialId is >= 1101 and <= 1115;

    public static bool EquipExists(string kind, uint id)
    {
        var cfg = Load();
        var key = id.ToString();
        return kind == "weapon" ? cfg.Weapons.ContainsKey(key)
            : kind == "stigmata" ? cfg.Stigmata.ContainsKey(key)
            : false;
    }

    public static GachaEquipRow? Equip(string kind, uint id)
    {
        var cfg = Load();
        var key = id.ToString();
        if (kind == "weapon") return cfg.Weapons.GetValueOrDefault(key);
        if (kind == "stigmata") return cfg.Stigmata.GetValueOrDefault(key);
        return null;
    }

    public static List<uint> EquipIds(string kind)
    {
        var cfg = Load();
        var src = kind == "weapon" ? cfg.Weapons : cfg.Stigmata;
        var ids = new List<uint>(src.Count);
        foreach (var k in src.Keys)
            if (uint.TryParse(k, out var id) && id > 0) ids.Add(id);
        return ids;
    }

    public static bool MaterialExists(uint id) => Load().Materials.Contains(id);

    public static GachaAvatarRow? Avatar(uint avatarId)
        => Load().Avatars.GetValueOrDefault(avatarId.ToString());

    public static bool TryGetAvatarByCard(uint cardId, out GachaAvatarRow? row)
    {
        var cfg = Load();
        row = null;
        if (!cfg.CardToAvatar.TryGetValue(cardId.ToString(), out var avatarId)) return false;
        row = cfg.Avatars.GetValueOrDefault(avatarId.ToString());
        return row != null;
    }

    public static GachaFragmentRow? Fragment(uint fragmentId)
        => Load().Fragments.GetValueOrDefault(fragmentId.ToString());

    public static bool Exists(string kind, uint id) => kind switch
    {
        "weapon" => EquipExists("weapon", id),
        "stigmata" => EquipExists("stigmata", id),
        "avatar" => Avatar(id) != null,
        "avatarcard" => TryGetAvatarByCard(id, out _),
        "avatarfragment" => Fragment(id) != null,
        "material" => MaterialExists(id) || GameData.MaterialData.ContainsKey((int)id),
        _ => false
    };

    /// <summary>稀有掉落判据（对齐 7.0：按表里品级字段，不按 id 段猜）。</summary>
    public static bool IsRare(string kind, uint id) => kind switch
    {
        "avatar" => (Avatar(id)?.UnlockStar ?? 0) >= 3,
        "avatarcard" => TryGetAvatarByCard(id, out var row) && (row?.UnlockStar ?? 0) >= 3,
        "avatarfragment" => (Fragment(id)?.GachaDisplayRarity ?? 0) >= 15,
        "weapon" => (Equip("weapon", id)?.MaxRarity ?? 0) >= 5,
        "stigmata" => (Equip("stigmata", id)?.MaxRarity ?? 0) >= 5,
        _ => false
    };
}
