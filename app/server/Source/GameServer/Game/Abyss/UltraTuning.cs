using KianaBH.Util;
using Newtonsoft.Json;

namespace KianaBH.GameServer.Game.Abyss;

/// <summary>
/// 超弦空间（UltraEndless）的运行期调参（参考 7.0 的 UltraTuning），改文件即生效，不用重启。
/// 8.5 文件放在 Config/Data/ultra_endless.json。
///
/// 字段（0 / 省略 / null = 用默认或存档）：
///   site_groups          组号数组（SiteID / 10），按 PreSiteList 解析完整 Area1~4 关卡链；默认 [110]
///   schedule_id          排期号（0 = 默认 1028）；改它就等于换期，玩家分数自动清零
///   group_level          段位覆盖 1..9（0 = 用存档 Abyss.GroupLevel；非法值兜底 8 红莲）
///   dynamic_hard_level   扰动覆盖（null = 用存档 Abyss.DynamicHard）
/// </summary>
public static class UltraTuning
{
    private static readonly Logger Log = new("Ultra");

    public const uint DefaultScheduleId = 1028u;
    public const uint DefaultGroupLevel = 8u;
    public static readonly int[] DefaultSiteGroups = [110];

    private sealed class Dto
    {
        [JsonProperty("site_groups")] public int[]? SiteGroups { get; set; }
        [JsonProperty("schedule_id")] public uint ScheduleId { get; set; }
        [JsonProperty("group_level")] public uint GroupLevel { get; set; }
        [JsonProperty("dynamic_hard_level")] public uint? DynamicHardLevel { get; set; }
    }

    private static readonly object Gate = new();
    private static string? _lastText;
    private static Dto _dto = new();

    public static string FilePath =>
        Path.Combine(ConfigManager.Config.Path.DataPath, "ultra_endless.json");

    private static Dto Load()
    {
        lock (Gate)
        {
            try
            {
                string path = FilePath;
                if (!File.Exists(path))
                {
                    if (_lastText != null)
                    {
                        _lastText = null;
                        _dto = new Dto();
                        Log.Info("[Ultra] ultra_endless.json removed -> using defaults");
                    }
                    return _dto;
                }
                string text = File.ReadAllText(path);
                if (text == _lastText) return _dto;

                var dto = JsonConvert.DeserializeObject<Dto>(text) ?? new Dto();
                _dto = dto;
                _lastText = text;
                Log.Info($"[Ultra] loaded ultra_endless.json -> site_groups=[{string.Join(",", dto.SiteGroups ?? [])}] " +
                         $"schedule_id={dto.ScheduleId} group_level={dto.GroupLevel} " +
                         $"dynamic_hard_level={(dto.DynamicHardLevel.HasValue ? dto.DynamicHardLevel.Value.ToString() : "(存档)")}");
                return _dto;
            }
            catch (Exception ex)
            {
                Log.Warn("[Ultra] load ultra_endless.json failed: " + ex.Message);
                return _dto;
            }
        }
    }

    /// <summary>文件里配置的组号（没配返回 null）。</summary>
    public static int[]? SiteGroups => Load().SiteGroups is { Length: > 0 } g ? g : null;

    /// <summary>实际生效的组号：文件优先，没配用默认 [110]。</summary>
    public static int[] EffectiveSiteGroups => SiteGroups ?? DefaultSiteGroups;

    /// <summary>文件里的排期号（0 = 未设置）。</summary>
    public static uint ScheduleId => Load().ScheduleId;

    /// <summary>实际生效的排期号（文件值合法时优先，否则 1028）。客户端内部 (ushort) 截断，超 65535 会查不到排期表。</summary>
    public static uint EffectiveScheduleId
    {
        get
        {
            uint id = ScheduleId;
            if (id == 0u) return DefaultScheduleId;
            if (id > ushort.MaxValue)
            {
                Log.Warn($"[Ultra] schedule_id={id} 超出 0..65535，已忽略并使用默认 {DefaultScheduleId}");
                return DefaultScheduleId;
            }
            return id;
        }
    }

    /// <summary>段位覆盖值（0 = 用存档）。</summary>
    public static uint GroupLevel => Load().GroupLevel;

    /// <summary>扰动覆盖值（null = 用存档）。</summary>
    public static uint? DynamicHardLevel => Load().DynamicHardLevel;

    /// <summary>解析某玩家本次生效的段位：文件覆盖 > 存档 > 非法兜底 8（红莲）。</summary>
    public static uint ResolveGroupLevel(uint storedLevel)
    {
        uint level = GroupLevel != 0u ? GroupLevel : storedLevel;
        if (level < 1u || level > 9u) level = DefaultGroupLevel;
        return level;
    }

    /// <summary>写回 ultra_endless.json（GM 面板用）。</summary>
    public static void Save(int[]? siteGroups, uint scheduleId, uint groupLevel, uint? dynamicHardLevel)
    {
        lock (Gate)
        {
            Dto dto = new()
            {
                SiteGroups = siteGroups is { Length: > 0 } ? siteGroups : null,
                ScheduleId = scheduleId,
                GroupLevel = groupLevel,
                DynamicHardLevel = dynamicHardLevel
            };
            string json = JsonConvert.SerializeObject(dto, Formatting.Indented);
            string path = FilePath;
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, json, new System.Text.UTF8Encoding(false));
            _dto = dto;
            _lastText = json;
        }
    }
}
