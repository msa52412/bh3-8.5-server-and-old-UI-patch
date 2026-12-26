using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using KianaBH.GameServer.Game.Abyss;
using KianaBH.Util;
using Microsoft.AspNetCore.Mvc;

namespace KianaBH.SdkServer.Handlers.Gm;

/// <summary>
/// 7.0 GM 页面里除「迪拉克之海」以外的区块：UI 照抄保留（暂留），后端先给占位数据，
/// 让页面能正常加载、空状态显示正常；功能本身后续再实现。
///   /gm/api/sessions、/gm/api/commands、/gm/api/exec
///   /gm/api/tower*（后崩坏书 1/2 爬塔）
///   （外部命令 /gm/api/hooks、/gm/api/hook 已实现在 GmHookController）
///   （舰桥天气 / EVA 舰桥已分别实现在 GmWeatherController / GmWarshipController）
///   /gm/api/endless/ultra、/gm/api/endless/single*（超弦 / 单人无限深渊）
///   /gm/config/{key}（迪拉克 = 配置列表页；其余 = 暂未实现占位页）
/// </summary>
[ApiController]
public class GmPlaceholderController : ControllerBase
{
    private static readonly Logger Log = new("GM");

    private static readonly JsonSerializerOptions RespJson = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    // ---------------------------------------------------------------- 与会话/命令相关的占位

    [HttpGet("/gm/api/sessions")]
    public IActionResult Sessions()
    {
        if (!IsAllowed()) return Deny();
        var list = new List<Dictionary<string, object?>>();
        try
        {
            foreach (var conn in KianaBH.KcpSharp.KcpListener.Connections.Values)
            {
                if (conn is KianaBH.GameServer.Server.Connection c && c.Player != null)
                {
                    var pd = c.Player.Data;
                    list.Add(new Dictionary<string, object?>
                    {
                        ["id"] = c.RemoteEndPoint?.ToString() ?? ("uid:" + pd.Uid),
                        ["uid"] = pd.Uid,
                        ["nick"] = string.IsNullOrEmpty(pd.Name) ? ("uid" + pd.Uid) : pd.Name,
                        ["level"] = pd.Level,
                        ["online"] = true,
                    });
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[GM] sessions failed: " + ex.Message);
        }
        return Json(new Dictionary<string, object?> { ["sessions"] = list });
    }

    [HttpGet("/gm/api/commands")]
    public IActionResult Commands()
    {
        if (!IsAllowed()) return Deny();
        return Json(new Dictionary<string, object?> { ["commands"] = Array.Empty<object>() });
    }

    [HttpPost("/gm/api/exec")]
    public IActionResult Exec() => NotImplemented("控制台命令");

    // ---------------------------------------------------------------- 爬塔（暂留）

    [HttpGet("/gm/api/tower")]
    public IActionResult Tower()
    {
        if (!IsAllowed()) return Deny();
        var empty = new Dictionary<string, object?>
        {
            ["weather"] = 0,
            ["effWeather"] = 0,
            ["effScheduleId"] = 0,
            ["configType"] = 0,
            ["maxFloor"] = 0,
            ["start"] = "—",
            ["end"] = "—",
        };
        return Json(new Dictionary<string, object?>
        {
            ["dlc"] = empty,
            ["scdlc"] = empty,
            ["progress"] = new Dictionary<string, object?>(),
        });
    }

    [HttpPost("/gm/api/tower/{**rest}")]
    public IActionResult TowerPost(string? rest) => NotImplemented("后崩坏书爬塔");

    // ---------------------------------------------------------------- 单人无限深渊（暂留）

    [HttpPost("/gm/api/endless/single")]
    public IActionResult SingleReset() => NotImplemented("单人无限深渊");

    [HttpPost("/gm/api/endless/single/{**rest}")]
    public IActionResult SinglePost(string? rest) => NotImplemented("单人无限深渊");

    // ---------------------------------------------------------------- 配置列表页（三套深渊，从 7.0 照抄的静态页面 + 原始 xlsx）

    /// <summary>key → (页面文件, 原始表文件名, 下载用 ASCII 名)。</summary>
    private static readonly Dictionary<string, (string Page, string Xlsx, string DownloadAs)> AbyssConfigPages =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["dirac"] = ("gm_config.html", "迪拉克之海天气boss配置表.xlsx", "dirac.xlsx"),
            ["quantum"] = ("gm_config_quantum.html", "量子奇点_配置表_分区域.xlsx", "quantum.xlsx"),
            ["ultra"] = ("gm_config_ultra.html", "超弦空间_天气boss配置表.xlsx", "ultra.xlsx"),
        };

    [HttpGet("/gm/config/{key}/xlsx")]
    public IActionResult AbyssConfigXlsx(string key)
    {
        if (!IsAllowed()) return HtmlPage("<h3>403</h3><p>只允许本机访问</p>", 403);
        if (!AbyssConfigPages.TryGetValue(key, out var info))
            return HtmlPage("<h3>未知的配置表</h3><p>" + key + "（支持 dirac / quantum / ultra）</p>", 200);
        string path = Path.Combine(ConfigManager.Config.Path.DataPath, info.Xlsx);
        if (!System.IO.File.Exists(path))
            return HtmlPage("<h3>缺少原始表</h3><p>把 " + info.Xlsx + " 放到 <code>" + path + "</code></p>", 200);
        // 文件名含中文：与 7.0 一致用 RFC 5987 filename*（ASCII 兜底 filename）
        Response.Headers["Content-Disposition"] =
            "attachment; filename=\"" + info.DownloadAs + "\"; filename*=UTF-8''" +
            Uri.EscapeDataString(info.Xlsx);
        return File(System.IO.File.ReadAllBytes(path),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    [HttpGet("/gm/config/{key}")]
    public IActionResult ConfigPage(string key)
    {
        if (!IsAllowed()) return HtmlPage("<h3>403</h3><p>只允许本机访问</p>", 403);
        if (AbyssConfigPages.TryGetValue(key, out var info))
        {
            string path = Path.Combine(ConfigManager.Config.Path.DataPath, info.Page);
            if (System.IO.File.Exists(path))
                return ContentPage(System.IO.File.ReadAllText(path, Encoding.UTF8));
            return HtmlPage("<h3>缺少页面文件</h3><p>把 " + info.Page + " 放到 <code>" + path + "</code></p>", 200);
        }
        return HtmlPage("<h3>" + key + " 配置表</h3><p>该功能在 8.5 暂留，后续实现。</p>", 200);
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

    private IActionResult NotImplemented(string feature)
    {
        if (!IsAllowed()) return Deny();
        Log.Info($"[GM] not implemented: {feature}");
        return Json(new Dictionary<string, object?>
        {
            ["ok"] = false,
            ["output"] = feature + " 在 8.5 暂留，后续实现。"
        });
    }

    private IActionResult Deny() => Json(new Dictionary<string, object?>
    {
        ["ok"] = false,
        ["output"] = "GM 控制台只允许本机访问（abyss_ow.json 里 allow_remote=true 可放开）"
    });

    private IActionResult Json(object payload) =>
        Content(JsonSerializer.Serialize(payload, RespJson), "application/json; charset=utf-8");

    private IActionResult HtmlPage(string html, int status)
    {
        Response.StatusCode = status;
        return Content("<html><body style=\"background:#12141a;color:#e6e9ef;font:14px/1.6 monospace;padding:20px\">" +
                       html + "</body></html>", "text/html; charset=utf-8");
    }

    private IActionResult ContentPage(string html)
    {
        Response.StatusCode = 200;
        return Content(html, "text/html; charset=utf-8");
    }
}
