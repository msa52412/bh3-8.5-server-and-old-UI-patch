using KianaBH.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace KianaBH.GameServer.Game.Abyss;

/// <summary>
/// 旧深渊（迪拉克之海 Type=2 / 量子奇点 Type=3）的运行期调参，改文件即生效，不用重启服务端。
/// 参考 7.0 的 OwTuning（run\abyss_ow.json），8.5 文件放在 Config/Data/abyss_ow.json。
///
/// 字段（0 = 用默认）：
///   battle_config_id      迪拉克之海的 BattleConfigID（默认 52144）
///   hard_level            迪拉克之海的扰动温度（默认 460）
///   group_level           分组等级（默认 34；会被夹进客户端安全白名单）
///   qt_battle_config_id   量子奇点覆盖（默认 400061）
///   qt_hard_level         量子奇点扰动温度（默认回退 hard_level）
///   allow_remote          网页 GM 是否允许非本机访问
/// </summary>
public static class OwTuning
{
    private static readonly Logger Log = new("AbyssTuning");

    private sealed class Dto
    {
        [JsonProperty("battle_config_id")] public uint BattleConfigId { get; set; }
        [JsonProperty("hard_level")] public uint HardLevel { get; set; }
        [JsonProperty("group_level")] public uint GroupLevel { get; set; }
        [JsonProperty("qt_battle_config_id")] public uint QtBattleConfigId { get; set; }
        [JsonProperty("qt_hard_level")] public uint QtHardLevel { get; set; }
        [JsonProperty("allow_remote")] public bool AllowRemote { get; set; }
        /// <summary>当前选中的深渊（2=迪拉克 / 3=量子），参考 7.0 abyss_ow.json 的 selected_type。
        /// GM 页面 / 3462 切换时写回，重启后保留。</summary>
        [JsonProperty("selected_type")] public uint SelectedType { get; set; }
    }

    // 小文件直接每次读文本比对，避免 mtime 同秒精度导致「改完不生效」
    private static string? _lastText;
    private static Dto _dto = new();

    public static string FilePath =>
        Path.Combine(ConfigManager.Config.Path.DataPath, "abyss_ow.json");

    public static uint BattleConfigId => Load().BattleConfigId;
    public static uint HardLevel => Load().HardLevel;
    public static uint GroupLevel => Load().GroupLevel;
    public static uint QtBattleConfigId => Load().QtBattleConfigId;
    public static uint QtHardLevel => Load().QtHardLevel;
    public static bool AllowRemote => Load().AllowRemote;
    public static uint SelectedType => Load().SelectedType;

    /// <summary>把当前选中的深渊类型写回 abyss_ow.json（保留其它键），供重启后恢复。</summary>
    public static void SaveSelectedType(uint type)
    {
        try
        {
            string path = FilePath;
            JObject obj;
            if (File.Exists(path))
            {
                try { obj = JObject.Parse(File.ReadAllText(path)); }
                catch { obj = new JObject(); }
            }
            else obj = new JObject();
            obj["selected_type"] = type;
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, obj.ToString(Formatting.Indented), new System.Text.UTF8Encoding(false));
            Log.Info($"[Abyss] selected_type={type} saved to abyss_ow.json");
        }
        catch (Exception ex)
        {
            Log.Warn($"[Abyss] save selected_type failed: {ex.Message}");
        }
    }

    private static Dto Load()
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
                    Log.Info("[Abyss] abyss_ow.json removed -> using defaults");
                }
                return _dto;
            }
            string text = File.ReadAllText(path);
            if (text == _lastText) return _dto;

            var dto = JsonConvert.DeserializeObject<Dto>(text) ?? new Dto();
            _dto = dto;
            _lastText = text;
            Log.Info($"[Abyss] loaded abyss_ow.json -> battle_config_id={dto.BattleConfigId} " +
                     $"hard_level={dto.HardLevel} group_level={dto.GroupLevel} " +
                     $"qt_battle_config_id={dto.QtBattleConfigId} qt_hard_level={dto.QtHardLevel} " +
                     $"allow_remote={dto.AllowRemote}");
        }
        catch (Exception ex)
        {
            _dto = new Dto();
            _lastText = null;
            Log.Warn($"[Abyss] load abyss_ow.json failed: {ex.Message}");
        }
        return _dto;
    }
}
