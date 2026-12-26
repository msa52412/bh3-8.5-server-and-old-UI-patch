using KianaBH.Util;
using Newtonsoft.Json;

namespace KianaBH.Database.Inventory;

/// <summary>
/// 武器同调（Homology / 精炼）批量拉满 —— 8.5 新武器系统。
///
/// 客户端把武器同调等级放在 <c>Weapon.homology_level</c>(tag 10) 里下发，
/// 只有客户端本地同调表里登记过的新武器才会显示/生效（其它武器忽略该字段）。
/// 服务端 InventoryData.ItemData 已有 <c>Homology</c> 列，但旧代码既没写进 proto 也没设值，
/// 导致新武器同调一直是 0。这里按 Config/Data/homology.json 热配置批量设满。
///
/// 配置（Config/Data/homology.json，文本比对热加载，改完无需重启服务端）：
///   enabled    : 开关，默认 true
///   max_level  : 同调等级上限（客户端表最大档，默认 3；界面显示 X/Y 不对就改这里）
///   weapon_ids : 要设满的武器 ID 列表；空数组 = 所有武器（没有同调表的武器客户端会忽略）
/// </summary>
public static class WeaponHomologyService
{
    private sealed class Tuning
    {
        [JsonProperty("enabled")] public bool Enabled { get; set; } = true;
        [JsonProperty("max_level")] public int MaxLevel { get; set; } = 3;
        [JsonProperty("weapon_ids")] public int[]? WeaponIds { get; set; }
    }

    private static readonly object Gate = new();
    private static string _cfgKey = "";
    private static Tuning _tuning = new();

    private static Tuning LoadTuning()
    {
        try
        {
            string path = Path.Combine(ConfigManager.Config.Path.DataPath, "homology.json");
            if (!File.Exists(path))
            {
                _cfgKey = "";
                _tuning = new Tuning();
                return _tuning;
            }
            string text = File.ReadAllText(path);
            if (text == _cfgKey) return _tuning;
            _tuning = JsonConvert.DeserializeObject<Tuning>(text) ?? new Tuning();
            _cfgKey = text;
            return _tuning;
        }
        catch
        {
            _cfgKey = "";
            _tuning = new Tuning();
            return _tuning;
        }
    }

    /// <summary>按配置把武器同调等级设满；有改动时 MarkDirty。返回是否改动了数据。</summary>
    public static bool Apply(InventoryData data, int uid)
    {
        lock (Gate)
        {
            Tuning t = LoadTuning();
            if (!t.Enabled || t.MaxLevel <= 0) return false;

            HashSet<int>? ids = t.WeaponIds is { Length: > 0 } ? [.. t.WeaponIds] : null;
            bool dirty = false;
            foreach (ItemData w in data.WeaponItems)
            {
                if (ids != null && !ids.Contains(w.ItemId)) continue;
                if (w.Homology == t.MaxLevel) continue;
                w.Homology = t.MaxLevel;
                dirty = true;
            }
            if (dirty) DatabaseHelper.MarkDirty(uid);
            return dirty;
        }
    }
}
