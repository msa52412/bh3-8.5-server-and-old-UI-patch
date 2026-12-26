using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using KianaBH.Database.Player;
using KianaBH.GameServer.Game.Abyss;
using KianaBH.Util;
using Microsoft.AspNetCore.Mvc;

namespace KianaBH.SdkServer.Handlers.Gm;

/// <summary>
/// 网页 GM —— 「舰桥天气」区块（参考 7.0 GmWeatherController，主界面天气，不是爬塔那个天气）。
///
///   GET  /gm/api/weather   查当前模式 + 上次取数结果
///   POST /gm/api/weather   {mode, condition, region, auto_ip, temp}
///
/// 两种模式（下拉切换）：
///   锁定 lock = 固定一个 WeatherType，24 小时全一样
///   自动 auto = 填地区（留空/勾自动则按本机 IP），服务端请求真实天气接口后映射给客户端
///
/// 落盘 Config\Data\weather.json，WeatherTuning 按文本比对热加载，改完下一次客户端请求就生效。
/// 同时：客户端主界面天气场景读的是 WarshipThemeData.WeatherIdx（不是这个 HTTP 接口），
/// 所以保存后直接调 WarshipSettings.ApplyWeatherToAll 把所有玩家的舰桥设成对应天气，
/// 并刷新客户端本地 PlayerPrefs 天气缓存（注册表），避免登录闪旧天气。
/// 客户端要回标题重登一次才看得到。
/// </summary>
[ApiController]
public class GmWeatherController : ControllerBase
{
    private static readonly Logger Log = new("GM");

    private static readonly JsonSerializerOptions RespJson = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>8.5 客户端（game_key = bh3_usa）的 PlayerPrefs 注册表根。</summary>
    private const string ClientRegRoot = @"Software\miHoYo\Honkai Impact 3rd";

    // ---------------------------------------------------------------- 查询

    [HttpGet("/gm/api/weather")]
    public IActionResult GetState()
    {
        if (!IsAllowed()) return Deny();

        WeatherTuning.Settings s = WeatherTuning.Current();
        WeatherTuning.Probe p = WeatherTuning.LastProbe();
        bool hasProbe = p.At != DateTime.MinValue;

        object last = hasProbe
            ? new Dictionary<string, object?>
            {
                ["ok"] = p.Ok,
                ["error"] = p.Error,
                ["place"] = p.Place,
                ["condition"] = p.Condition,
                ["conditionName"] = WeatherTuning.ConditionName(p.Condition),
                ["temp"] = p.Temp,
                ["source"] = p.Source,
                ["at"] = p.At.ToString("HH:mm:ss")
            }
            : new Dictionary<string, object?>();

        return Json(new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["mode"] = s.Mode,
            ["condition"] = s.Condition,
            ["conditionName"] = WeatherTuning.ConditionName(s.Condition),
            ["region"] = s.Region,
            ["autoIp"] = s.AutoIp,
            ["temp"] = s.Temp,
            ["cacheSeconds"] = s.CacheSeconds,
            ["file"] = WeatherTuning.FilePath,
            ["last"] = last
        });
    }

    // ---------------------------------------------------------------- 保存

    [HttpPost("/gm/api/weather")]
    public async Task<IActionResult> Save()
    {
        if (!IsAllowed()) return Deny();

        var body = await ReadBody();
        if (body == null) return Fail("请求体不是合法 JSON");

        WeatherTuning.Settings old = WeatherTuning.Current();

        string mode = TryGetString(body.Value, "mode", out string m) &&
                      string.Equals(m.Trim(), "auto", StringComparison.OrdinalIgnoreCase)
            ? "auto"
            : "lock";

        if (!TryGetInt(body.Value, "condition", out int condition)) condition = 1;
        condition = Math.Clamp(condition, 0, 8);

        string region = TryGetString(body.Value, "region", out string r) ? r.Trim() : "";
        bool autoIp = TryGetBool(body.Value, "auto_ip", out bool ai) ? ai : true;
        int temp = TryGetInt(body.Value, "temp", out int t) ? t : old.Temp;

        WeatherTuning.Settings s = new()
        {
            Mode = mode,
            Condition = condition,
            Region = region,
            AutoIp = autoIp,
            Temp = temp,
            CacheSeconds = old.CacheSeconds
        };
        WeatherTuning.Save(s);

        StringBuilder sb = new();
        if (s.Mode == "lock")
        {
            sb.AppendLine("已保存：锁定模式，天气 = " + WeatherTuning.ConditionName(s.Condition)
                + "，温度 " + s.Temp + "°C（24 小时固定）");
            WeatherTuning.Refresh();   // lock 不联网，只是让面板的「上次」显示当前锁定值
            uint wid = WarshipSettings.WeatherIdOf(s.Condition);
            int n = WarshipSettings.ApplyWeatherToAll(true, wid);
            sb.AppendLine($"已同步到舰桥天气：WeatherIdx={wid}（IsWeatherFixed=true），共 {n} 名玩家");
        }
        else
        {
            sb.AppendLine("已保存：自动模式，"
                + (s.AutoIp || string.IsNullOrEmpty(s.Region) ? "按本机 IP 定位" : "地区 = " + s.Region));
            // 立刻查一次，把结果回给面板，省得再点一次
            WeatherTuning.Probe p = WeatherTuning.Refresh();
            if (p.Ok)
            {
                sb.AppendLine("取数成功：" + p.Place + " · " + WeatherTuning.ConditionName(p.Condition)
                    + " · " + p.Temp + "°C（坐标 " + p.Source + "）");
                uint wid = WarshipSettings.WeatherIdOf(p.Condition);
                int n = WarshipSettings.ApplyWeatherToAll(true, wid);
                sb.AppendLine($"已同步到舰桥天气：WeatherIdx={wid}（IsWeatherFixed=true），共 {n} 名玩家");
            }
            else
            {
                sb.AppendLine("取数失败，已回退固定值：" + p.Error);
            }
        }
        sb.AppendLine("已写入 " + WeatherTuning.FilePath + "。");
        sb.AppendLine("客户端主界面天气读的是舰桥设置（WeatherIdx），改完要回标题重登一次才看得到。");

        // 登录那几秒还会闪一下旧天气：客户端在 PlayerPrefs（注册表）里缓存了
        //   USD_V2_<uid>_LastWeatherInfo_h...  {"temperature":..,"weatherType":"..",..}
        // 启动时先用它渲染，等 GetWarshipDataRsp 到了才切。这里把这个缓存一并刷掉。
        WeatherTuning.Probe latest = WeatherTuning.LastProbe();
        int probeCond = s.Mode == "lock" ? s.Condition : latest.Condition;
        int probeTemp = s.Mode == "lock" ? s.Temp : latest.Temp;
        string cacheNote = SyncClientCache(probeCond, probeTemp);
        if (cacheNote.Length > 0)
        {
            sb.AppendLine(cacheNote);
        }

        Log.Info($"[GM] weather save mode={s.Mode} condition={s.Condition} region={s.Region} autoIp={s.AutoIp} temp={s.Temp}");
        return Json(new Dictionary<string, object?> { ["ok"] = true, ["output"] = sb.ToString() });
    }

    // ---------------------------------------------------------------- 客户端本地缓存

    /// <summary>
    /// 刷客户端本地的天气缓存（PlayerPrefs，落在注册表
    /// `HKCU\Software\miHoYo\Honkai Impact 3rd` 下的 `USD_V2_&lt;uid&gt;_LastWeatherInfo_*` 与
    /// `USD_V2_&lt;uid&gt;_CurrentWeatherConfigPath_*`）。
    /// 8.5 的 PlayerPrefs 字符串是 REG_BINARY：UTF-8 JSON + 结尾 '\0'。
    /// 只对跑服务端的这台机器有效 —— 私服场景够了。失败不影响主流程。
    /// </summary>
    private static string SyncClientCache(int weatherType, int temp)
    {
        if (!OperatingSystem.IsWindows())
        {
            return "";
        }
        try
        {
            using Microsoft.Win32.RegistryKey? root =
                Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ClientRegRoot, true);
            if (root == null)
            {
                return "";
            }

            string name = WeatherTypeName(weatherType);
            string json = "{\"temperature\":" + temp + ".0,\"weatherType\":\"" + name
                + "\",\"extraInfo\":null,\"infoTime\":\""
                + DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffffffzzz")
                + "\"}";
            byte[] bytes = Encoding.UTF8.GetBytes(json + "\0");

            int n = 0;
            foreach (string key in root.GetValueNames())
            {
                if (key.Contains("_LastWeatherInfo_"))
                {
                    root.SetValue(key, bytes, Microsoft.Win32.RegistryValueKind.Binary);
                    n++;
                }
            }

            // 大气配置路径缓存（客户端启动时先按它加载天空盒/大气；只覆盖有对应大气配置的天气，
            // 雨/雪/风走 ReplacePrefab，不在这里改）
            string atm = AtmospherePathOf(weatherType);
            int m = 0;
            if (atm.Length > 0)
            {
                byte[] atmBytes = Encoding.UTF8.GetBytes(atm + "\0");
                foreach (string key in root.GetValueNames())
                {
                    if (key.Contains("_CurrentWeatherConfigPath_"))
                    {
                        root.SetValue(key, atmBytes, Microsoft.Win32.RegistryValueKind.Binary);
                        m++;
                    }
                }
            }

            StringBuilder sb = new();
            if (n > 0)
            {
                sb.AppendLine("已刷新客户端本地天气缓存 " + n + " 处（weatherType=" + name + "），登录不再闪旧天气。");
            }
            if (m > 0)
            {
                sb.AppendLine("已刷新客户端大气配置缓存 " + m + " 处（" + atm + "）。");
            }
            return sb.ToString().TrimEnd();
        }
        catch (Exception ex)
        {
            return "刷新客户端本地缓存失败（不影响使用）：" + ex.Message;
        }
    }

    /// <summary>condition(0~8) -> 客户端 WeatherType 的枚举名（Unity 序列化用的是名字）。</summary>
    private static string WeatherTypeName(int c)
    {
        switch (c)
        {
            case 0: return "None";
            case 1: return "Sunny";
            case 2: return "Cloudy";
            case 3: return "HeavyCloudy";
            case 4: return "Rainy";
            case 5: return "Snowy";
            case 6: return "Windy";
            case 7: return "Lightning";
            case 8: return "Extreme";
            default: return "Sunny";
        }
    }

    /// <summary>condition(0~8) -> ThemeWeatherAtmosphere 的大气配置路径（无对应大气配置返回空串）。</summary>
    private static string AtmospherePathOf(int c)
    {
        switch (c)
        {
            case 1: return "Data/Rendering/MainMenuAtmosphereConfig/Default";
            case 2:
            case 3: return "Data/Rendering/MainMenuAtmosphereConfig/Cloudy";
            case 7:
            case 8: return "Data/Rendering/MainMenuAtmosphereConfig/Lightning";
            default: return "";
        }
    }

    // ---------------------------------------------------------------- 工具

    private bool IsAllowed()
    {
        if (OwTuning.AllowRemote) return true;
        IPAddress? ip = HttpContext.Connection.RemoteIpAddress;
        if (ip == null) return true;
        if (IPAddress.IsLoopback(ip)) return true;
        return ip.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(ip.MapToIPv4());
    }

    private IActionResult Deny() => Json(new Dictionary<string, object?>
    {
        ["ok"] = false,
        ["output"] = "GM 控制台只允许本机访问（abyss_ow.json 里 allow_remote=true 可放开）"
    });

    private IActionResult Fail(string message) => Json(new Dictionary<string, object?>
    {
        ["ok"] = false,
        ["output"] = message
    });

    private IActionResult Json(object payload) =>
        Content(JsonSerializer.Serialize(payload, RespJson), "application/json; charset=utf-8");

    private async Task<JsonElement?> ReadBody()
    {
        try
        {
            using var reader = new StreamReader(Request.Body, Encoding.UTF8);
            string raw = await reader.ReadToEndAsync();
            if (string.IsNullOrWhiteSpace(raw)) return null;
            using var doc = JsonDocument.Parse(raw);
            return doc.RootElement.Clone();
        }
        catch
        {
            return null;
        }
    }

    private static bool TryGetString(JsonElement obj, string name, out string value)
    {
        value = "";
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var v)) return false;
        switch (v.ValueKind)
        {
            case JsonValueKind.String:
                value = v.GetString() ?? "";
                return true;
            case JsonValueKind.Number:
                value = v.GetRawText();
                return true;
            default:
                return false;
        }
    }

    private static bool TryGetInt(JsonElement obj, string name, out int value)
    {
        value = 0;
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var v)) return false;
        switch (v.ValueKind)
        {
            case JsonValueKind.Number:
                return v.TryGetInt32(out value);
            case JsonValueKind.String:
                return int.TryParse((v.GetString() ?? "").Trim(), out value);
            default:
                return false;
        }
    }

    private static bool TryGetBool(JsonElement obj, string name, out bool value)
    {
        value = false;
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var v)) return false;
        switch (v.ValueKind)
        {
            case JsonValueKind.True:
                value = true;
                return true;
            case JsonValueKind.False:
                value = false;
                return true;
            case JsonValueKind.Number:
                if (v.TryGetInt32(out int n))
                {
                    value = n != 0;
                    return true;
                }
                return false;
            case JsonValueKind.String:
            {
                string s = (v.GetString() ?? "").Trim().ToLowerInvariant();
                if (s is "true" or "1") { value = true; return true; }
                if (s is "false" or "0") { value = false; return true; }
                return false;
            }
            default:
                return false;
        }
    }
}
