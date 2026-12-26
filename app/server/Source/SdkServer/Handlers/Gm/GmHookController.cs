using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using KianaBH.GameServer.Game.Abyss;
using KianaBH.Util;
using Microsoft.AspNetCore.Mvc;

namespace KianaBH.SdkServer.Handlers.Gm;

/// <summary>
/// 网页 GM —— 「外部命令（gm_hooks.json）」（参考 7.0 GmController 的 ListHooks / RunHook）。
///
///   GET  /gm/api/hooks   列出 gm_hooks.json 里的 hook（name / desc / cmd）
///   POST /gm/api/hook    { name } 同步执行对应 cmd，把 stdout/stderr 原样回给面板
///
/// 文件：服务端工作目录下的 gm_hooks.json（8.5 即 app\server\gm_hooks.json），按文本比对热加载：
///   { "allow_remote": false,
///     "hooks": [ { "name": "_keqing-m43-wave", "desc": "...", "cmd": "...", "cwd": ".", "timeout": 120 } ] }
/// cwd 相对服务端目录；cmd 经 `cmd.exe /c chcp 65001 &amp; ...` 执行（UTF-8 输出）。
/// 页面里「刻晴 M43 剑气」区块就是调这里的 _keqing-m43-wave / _keqing-m43-status 两个 hook。
/// </summary>
[ApiController]
public class GmHookController : ControllerBase
{
    private static readonly Logger Log = new("GM");

    private static readonly JsonSerializerOptions RespJson = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public sealed class Hook
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("desc")] public string Desc { get; set; } = "";
        [JsonPropertyName("cmd")] public string Cmd { get; set; } = "";
        [JsonPropertyName("cwd")] public string Cwd { get; set; } = "";
        [JsonPropertyName("timeout")] public int Timeout { get; set; }
    }

    private sealed class HooksFile
    {
        [JsonPropertyName("allow_remote")] public bool AllowRemote { get; set; }
        [JsonPropertyName("hooks")] public List<Hook> Hooks { get; set; } = [];
    }

    private static readonly object FileGate = new();
    private static HooksFile _hooks = new();
    private static string? _lastText;

    private static string HookPath => Path.Combine(Directory.GetCurrentDirectory(), "gm_hooks.json");

    private static HooksFile LoadHooks()
    {
        lock (FileGate)
        {
            try
            {
                string path = HookPath;
                if (System.IO.File.Exists(path))
                {
                    string text = System.IO.File.ReadAllText(path);
                    if (!string.Equals(text, _lastText, StringComparison.Ordinal))
                    {
                        var parsed = JsonSerializer.Deserialize<HooksFile>(text,
                            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        _hooks = parsed ?? new HooksFile();
                        _hooks.Hooks ??= [];
                        _lastText = text;
                        Log.Info($"[GM] loaded gm_hooks.json -> {_hooks.Hooks.Count} hook(s)");
                    }
                }
                else if (_lastText != null)
                {
                    _hooks = new HooksFile();
                    _lastText = null;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[GM] load gm_hooks.json failed: " + ex.Message);
            }
            return _hooks;
        }
    }

    // ---------------------------------------------------------------- 列表

    [HttpGet("/gm/api/hooks")]
    public IActionResult ListHooks()
    {
        if (!IsAllowed()) return Deny();
        var list = LoadHooks().Hooks
            .Select(h => new Dictionary<string, object?>
            {
                ["name"] = h.Name,
                ["desc"] = h.Desc,
                ["cmd"] = h.Cmd
            })
            .ToList();
        return Json(new Dictionary<string, object?> { ["ok"] = true, ["hooks"] = list });
    }

    // ---------------------------------------------------------------- 执行

    [HttpPost("/gm/api/hook")]
    public async Task<IActionResult> RunHook()
    {
        if (!IsAllowed()) return Deny();

        string name = "";
        try
        {
            using var reader = new StreamReader(Request.Body, Encoding.UTF8);
            string raw = await reader.ReadToEndAsync();
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
            {
                name = (n.GetString() ?? "").Trim();
            }
        }
        catch (Exception ex)
        {
            return Json(new Dictionary<string, object?>
            {
                ["ok"] = false,
                ["output"] = "请求体不是合法 JSON：" + ex.Message
            });
        }

        Hook? hook = LoadHooks().Hooks.FirstOrDefault(h =>
            string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase));
        if (hook == null)
        {
            return Json(new Dictionary<string, object?> { ["ok"] = false, ["output"] = "没有这个 hook：" + name });
        }
        if (string.IsNullOrWhiteSpace(hook.Cmd))
        {
            return Json(new Dictionary<string, object?> { ["ok"] = false, ["output"] = "hook 没配 cmd：" + name });
        }

        string baseDir = Directory.GetCurrentDirectory();
        string workDir = string.IsNullOrWhiteSpace(hook.Cwd)
            ? baseDir
            : Path.GetFullPath(Path.Combine(baseDir, hook.Cwd));
        int timeoutSec = hook.Timeout > 0 ? hook.Timeout : 120;

        StringBuilder sb = new();
        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = "cmd.exe",
                // 先 chcp 65001：cmd 内置命令和多数控制台程序会按当前代码页输出，
                // 默认是 936(GBK)，用 UTF-8 解码就成了乱码。
                Arguments = "/c chcp 65001 >nul & " + hook.Cmd,
                WorkingDirectory = workDir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            // python 自己的 stdout 编码跟控制台无关，单独钉成 utf-8
            psi.Environment["PYTHONIOENCODING"] = "utf-8";

            using Process? p = Process.Start(psi);
            if (p == null)
            {
                sb.AppendLine("启动失败：Process.Start 返回 null");
            }
            else
            {
                Task<string> outTask = p.StandardOutput.ReadToEndAsync();
                Task<string> errTask = p.StandardError.ReadToEndAsync();

                bool exited = p.WaitForExit(timeoutSec * 1000);
                if (!exited)
                {
                    try { p.Kill(true); } catch { }
                    sb.AppendLine("[超时 " + timeoutSec + "s，已强杀]");
                }

                sb.Append(await outTask);
                string err = await errTask;
                if (!string.IsNullOrWhiteSpace(err))
                {
                    sb.AppendLine();
                    sb.AppendLine("[stderr]");
                    sb.Append(err);
                }
                sb.AppendLine();
                sb.AppendLine("[exit=" + (exited ? p.ExitCode.ToString() : "killed") + "]");
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine("启动失败：" + ex.Message);
        }

        Log.Info($"[GM] hook {name} finished ({sb.Length} chars)");
        return Json(new Dictionary<string, object?> { ["ok"] = true, ["output"] = sb.ToString() });
    }

    // ---------------------------------------------------------------- 工具

    private bool IsAllowed()
    {
        if (OwTuning.AllowRemote || LoadHooks().AllowRemote) return true;
        IPAddress? ip = HttpContext.Connection.RemoteIpAddress;
        if (ip == null) return true;
        if (IPAddress.IsLoopback(ip)) return true;
        return ip.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(ip.MapToIPv4());
    }

    private IActionResult Deny() => Json(new Dictionary<string, object?>
    {
        ["ok"] = false,
        ["output"] = "GM 控制台只允许本机访问（gm_hooks.json 里 allow_remote=true 可放开）"
    });

    private IActionResult Json(object payload) =>
        Content(JsonSerializer.Serialize(payload, RespJson), "application/json; charset=utf-8");
}
