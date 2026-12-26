using KianaBH.Util;
using Newtonsoft.Json;

namespace KianaBH.GameServer.Game.Adventure;

/// <summary>
/// 家园小队（Adventure Group）等级 —— 舰桥 → 家园 → 家园小队，3900/3901。
/// 参考 7.0 服务端 AdventureGroupService / GetAdventureGroupReqHandler。
///
/// 与宿舍（Dorm，601 等）不是一套：家园小队主页走 Adventure 系列页面，
/// 等级来自 GetAdventureGroupRsp。8.5 生成协议里字段名已经对齐：
///   tag 2  old_level 旧等级（兼容旧模型，保留同值）
///   tag 18 level     当前等级（界面显示的就是这个）
///   tag 19 badge / tag 20 extra_badge_cost_num
/// 7.0 当时只能靠 IExtensible 补写 18/19/20，8.5 的 BH3.cs 已有 Level/Badge/ExtraBadgeCostNum。
///
/// 配置：Config/Data/adventure.json（每次请求按文件文本热加载，改完不用重启）：
///   {
///     "default_level": 45,
///     "min_level": 1,
///     "max_level": 45,
///     "player_levels": { "100001": 45 }
///   }
/// 未配置账号取 default_level（默认满级 45）；最终夹到 [min_level, max_level]。
/// </summary>
public static class AdventureGroupService
{
    private const uint DefaultLevel = 45u;
    private const uint DefaultMin = 1u;
    private const uint DefaultMax = 45u;

    private sealed class Dto
    {
        [JsonProperty("default_level")]
        public uint? DefaultLevel { get; set; }

        [JsonProperty("min_level")]
        public uint MinLevel { get; set; }

        [JsonProperty("max_level")]
        public uint MaxLevel { get; set; }

        [JsonProperty("player_levels")]
        public Dictionary<string, uint>? PlayerLevels { get; set; }
    }

    private static readonly object Sync = new();
    private static string _key = "";
    private static Dto _dto = new();

    public static string FilePath => Path.Combine(ConfigManager.Config.Path.DataPath, "adventure.json");

    /// <summary>取某个账号的家园小队等级（已夹紧到配置区间）。</summary>
    public static uint LevelFor(uint uid)
    {
        Dto dto = Load();
        uint level = dto.DefaultLevel ?? DefaultLevel;
        if (dto.PlayerLevels != null && dto.PlayerLevels.TryGetValue(uid.ToString(), out uint configured))
        {
            level = configured;
        }

        uint min = dto.MinLevel == 0u ? DefaultMin : dto.MinLevel;
        uint max = dto.MaxLevel == 0u ? DefaultMax : dto.MaxLevel;
        if (max < min) max = min;
        if (level < min) level = min;
        if (level > max) level = max;
        return level;
    }

    private static Dto Load()
    {
        lock (Sync)
        {
            try
            {
                string path = FilePath;
                if (!File.Exists(path))
                {
                    _key = "";
                    _dto = new Dto();
                    return _dto;
                }

                string text = File.ReadAllText(path);
                if (text == _key) return _dto;

                _dto = JsonConvert.DeserializeObject<Dto>(text) ?? new Dto();
                _key = text;
                return _dto;
            }
            catch
            {
                // 配置写坏就当没配，不让 json 异常拖垮请求
                _key = "";
                _dto = new Dto();
                return _dto;
            }
        }
    }
}
