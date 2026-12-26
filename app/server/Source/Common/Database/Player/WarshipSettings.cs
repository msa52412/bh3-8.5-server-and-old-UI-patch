using KianaBH.Data;
using KianaBH.Proto;
using KianaBH.Util;
using SqlSugar;

namespace KianaBH.Database.Player;

/// <summary>
/// 舰桥（主界面）设置：每个舰桥的 BGM 播放模式 + 天气是否锁定（参考 7.0 的 WarshipSettings）。
///
/// 客户端主界面右上角有个「实时天气」开关。切换时发 SetWarshipSettingReq（5460）：
///   setting_type = 1 (BGM_PLAY_MODE) -> bgm_play_mode
///   setting_type = 2 (BGM_WEATHER)    -> is_weather_fixed + weather_idx
/// 服务端原来完全没实现这个包，而 GetWarshipDataRsp / GetMainDataRsp 又把天气写死/缺省，
/// 玩家开了实时天气一重登就变回去。现在按玩家落库（表 WarshipSettings，按 Uid 存 JSON 列表），
/// GetMainDataRsp / GetWarshipDataRsp / SetWarship 回包三处都读这里的值。
///
/// 主界面天气场景拿 WarshipThemeData.WeatherIdx 去查 ThemeWeatherConfig
/// （1=Sunny 2=Cloudy 3=Lightning 4/8/11=Cerah 5/6=Malam 7=Hujan），
/// 几乎不主动拉 /game_weather/...；所以 GM 面板改天气时直接改这里（ApplyWeatherToAll）。
/// </summary>
[SugarTable("WarshipSettings")]
public class WarshipSettingsData : BaseDatabaseDataHelper
{
    [SugarColumn(IsJson = true)] public List<WarshipThemeSetting> Themes { get; set; } = [];
}

public class WarshipThemeSetting
{
    public uint WarshipId { get; set; }
    public uint BgmPlayMode { get; set; } = 1u;
    public bool IsWeatherFixed { get; set; }
    public uint WeatherIdx { get; set; } = 1u;
}

public static class WarshipSettings
{
    private static readonly Logger Log = new("Warship");
    private static readonly object Sync = new();

    /// <summary>兜底舰桥 id（和客户端主界面能选的一致；正常情况下取 EntryThemeData 的全部 id）。</summary>
    public static readonly uint[] DefaultWarshipIds = [0u, 400002u, 400003u, 400004u, 400006u];

    /// <summary>全部舰桥 id：优先用配置表 EntryThemeData，表还没加载时回退默认列表。</summary>
    public static List<uint> AllWarshipIds()
    {
        List<uint> ids = [];
        try
        {
            foreach (int id in GameData.EntryThemeData.Keys)
            {
                ids.Add((uint)id);
            }
        }
        catch
        {
            // 资源表还没加载完
        }
        if (ids.Count == 0)
        {
            ids.AddRange(DefaultWarshipIds);
        }
        return ids;
    }

    /// <summary>
    /// 客户端的 WeatherType（0=None 1=晴 2=多云 3=阴 4=雨 5=雪 6=风 7=雷 8=极端）
    /// -> ThemeWeatherConfig 的 WeatherID。
    /// 主题表里只有 Sunny/Cloudy/Lightning/Cerah/Malam/Hujan 这几种，剩下的就近映射（与 7.0 一致）。
    /// </summary>
    public static uint WeatherIdOf(int weatherType)
    {
        switch (weatherType)
        {
            case 1: return 1u;   // 晴      -> Sunny
            case 2: return 2u;   // 多云    -> Cloudy
            case 3: return 2u;   // 阴      -> Cloudy（没有独立的「阴」）
            case 4: return 7u;   // 雨      -> Hujan
            case 5: return 2u;   // 雪      -> Cloudy（没有雪）
            case 6: return 2u;   // 风      -> Cloudy
            case 7: return 3u;   // 雷      -> Lightning
            case 8: return 3u;   // 极端    -> Lightning
            default: return 1u;  // None    -> Sunny
        }
    }

    public static WarshipSettingsData GetOrCreate(uint uid)
    {
        lock (Sync)
        {
            WarshipSettingsData data = DatabaseHelper.GetInstanceOrCreateNew<WarshipSettingsData>((int)uid);
            data.Themes ??= [];
            return data;
        }
    }

    /// <summary>
    /// 新舰桥的默认值：跟随 weather.json 当前模式 ——
    ///   lock 模式 -> 固定成 GM 选的天气（新玩家/新舰桥也能直接看到 GM 设的天气）
    ///   auto 模式 -> 不固定（走实时天气，客户端会去拉 /game_weather）
    /// 玩家在游戏里自己切过「实时天气」后，这里存的就是显式值，不会被默认值覆盖。
    /// </summary>
    private static WarshipThemeSetting DefaultTheme(uint warshipId)
    {
        WeatherTuning.Settings s = WeatherTuning.Current();
        if (s.Mode == "lock")
        {
            return new WarshipThemeSetting
            {
                WarshipId = warshipId,
                BgmPlayMode = 1u,
                IsWeatherFixed = true,
                WeatherIdx = WeatherIdOf(s.Condition)
            };
        }
        return new WarshipThemeSetting
        {
            WarshipId = warshipId,
            BgmPlayMode = 1u,
            IsWeatherFixed = false,
            WeatherIdx = 1u
        };
    }

    /// <summary>取某舰桥的设置；没有就补一条默认的。</summary>
    public static WarshipThemeSetting Ensure(WarshipSettingsData scheme, uint warshipId)
    {
        lock (Sync)
        {
            scheme.Themes ??= [];
            WarshipThemeSetting? theme = scheme.Themes.FirstOrDefault(t => t.WarshipId == warshipId);
            if (theme != null)
            {
                if (theme.WeatherIdx == 0u)
                {
                    theme.WeatherIdx = 1u;   // WeatherIdx=0 在客户端是非法值
                }
                return theme;
            }
            theme = DefaultTheme(warshipId);
            scheme.Themes.Add(theme);
            DatabaseHelper.MarkDirty((int)scheme.Uid);
            return theme;
        }
    }

    /// <summary>
    /// 取某玩家某舰桥的天气/设置，组装成可以直接塞进回包的副本。
    /// 三处下发 WarshipThemeData 必须读同一份数据：
    ///   1. GetMainDataRsp.WarshipTheme   —— 登录最先到
    ///   2. GetWarshipDataRsp.WarshipList —— 进舰桥页面时补
    ///   3. SetWarship 回包里的 GetMainDataRsp —— 切舰桥时
    /// </summary>
    public static WarshipThemeData ThemeOf(uint uid, uint warshipId)
    {
        WarshipSettingsData scheme = GetOrCreate(uid);
        WarshipThemeSetting stored = Ensure(scheme, warshipId);
        return new WarshipThemeData
        {
            WarshipId = warshipId,
            BgmPlayMode = stored.BgmPlayMode,
            IsWeatherFixed = stored.IsWeatherFixed,
            WeatherIdx = stored.WeatherIdx
        };
    }

    /// <summary>SetWarshipSettingReq（5460）落库。setting_type 只有两种，别混着写。</summary>
    public static WarshipThemeSetting SetSetting(uint uid, uint warshipId, WarshipSettingType settingType,
        uint bgmPlayMode, bool isWeatherFixed, uint weatherIdx)
    {
        WarshipSettingsData scheme = GetOrCreate(uid);
        WarshipThemeSetting theme = Ensure(scheme, warshipId);
        lock (Sync)
        {
            if (settingType == WarshipSettingType.WarshipSettingBgmPlayMode)
            {
                theme.BgmPlayMode = bgmPlayMode;
            }
            else
            {
                theme.IsWeatherFixed = isWeatherFixed;
                if (weatherIdx > 0u)
                {
                    theme.WeatherIdx = weatherIdx;
                }
                else if (theme.WeatherIdx == 0u)
                {
                    theme.WeatherIdx = 1u;
                }
            }
            DatabaseHelper.MarkDirty((int)uid);
        }
        return theme;
    }

    /// <summary>
    /// 把所有玩家的所有舰桥天气设成同一档（GM 面板「应用」时调用）。
    /// 走内存里的缓存实例（UidInstanceMap）改，在线/离线玩家下次读到的都是新值，
    /// 再 MarkDirty 交给落盘线程写库。返回处理的玩家数。
    /// </summary>
    public static int ApplyWeatherToAll(bool isFixed, uint weatherIdx)
    {
        if (weatherIdx == 0u)
        {
            weatherIdx = 1u;
        }
        List<uint> ids = AllWarshipIds();
        int players = 0;
        foreach (int uid in DatabaseHelper.UidInstanceMap.Keys.ToList())
        {
            try
            {
                WarshipSettingsData scheme = GetOrCreate((uint)uid);
                lock (Sync)
                {
                    scheme.Themes ??= [];
                    foreach (uint id in ids)
                    {
                        WarshipThemeSetting? theme = scheme.Themes.FirstOrDefault(t => t.WarshipId == id);
                        if (theme == null)
                        {
                            theme = new WarshipThemeSetting { WarshipId = id, BgmPlayMode = 1u };
                            scheme.Themes.Add(theme);
                        }
                        theme.IsWeatherFixed = isFixed;
                        theme.WeatherIdx = weatherIdx;
                    }
                }
                DatabaseHelper.MarkDirty(uid);
                players++;
            }
            catch (Exception ex)
            {
                Log.Warn($"[Warship] ApplyWeatherToAll uid={uid} 失败：{ex.Message}");
            }
        }
        Log.Info($"[Warship] ApplyWeatherToAll fixed={isFixed} weatherIdx={weatherIdx} -> {players} 名玩家");
        return players;
    }
}
