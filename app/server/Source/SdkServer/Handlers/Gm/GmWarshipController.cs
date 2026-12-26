using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using KianaBH.Database;
using KianaBH.Database.Player;
using KianaBH.GameServer.Game.Abyss;
using KianaBH.GameServer.Game.Player;
using KianaBH.GameServer.Server;
using KianaBH.GameServer.Server.Packet.Send.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;
using KianaBH.Util;
using Microsoft.AspNetCore.Mvc;

namespace KianaBH.SdkServer.Handlers.Gm;

/// <summary>
/// 网页 GM —— 「EVA 舰桥」强开开关（参考 7.0 GmWarshipController）。
///
/// 原理（见 7.0 docs\舰桥隐藏主题-EVA联动排查.md）：
///   客户端主界面加载哪个场景只看 PlayerData.WarshipId；
///   而 SetWarshipReqHandler 没有任何校验，直接 WarshipId = req.WarshipId，
///   然后回一个带 WarshipTheme 的 GetMainDataRsp，客户端当场按 id 切场景。
///   EVA 主题（400001）在客户端 EntryThemeData 里 Display=false，选择列表里点不到，
///   但按 id 加载不受 Display 影响，所以从服务端强改即可（不用重登）。
///
///   GET  /gm/api/warship     玩家列表（uid / nick / warship_id / online / eva）
///   POST /gm/api/warship     { uid, warship_id } 改 + 在线则立即推包
///
/// 在线：改运行时对象 + 推 GetMainDataRsp + SetWarshipRsp；离线：只写库，下次登录生效。
/// </summary>
[ApiController]
public class GmWarshipController : ControllerBase
{
    /// <summary>EVA 联动主题的协议 id（EntryThemeItemData.ThemeItemID / SpaceShipConfig 100）。</summary>
    public const int EvaWarshipId = 400001;

    private static readonly Logger Log = new("GM");

    private static readonly JsonSerializerOptions RespJson = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    // ---------------------------------------------------------------- 查询

    [HttpGet("/gm/api/warship")]
    public IActionResult List()
    {
        if (!IsAllowed()) return Deny();

        // 在线连接：uid -> Connection
        var live = new Dictionary<int, Connection>();
        try
        {
            foreach (var c in KcpListener.Connections.Values)
            {
                if (c is Connection conn && conn.Player != null)
                {
                    live[conn.Player.Data.Uid] = conn;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[GM] warship list online failed: " + ex.Message);
        }

        var players = new List<Dictionary<string, object?>>();
        var seen = new HashSet<int>();
        foreach (int uid in DatabaseHelper.UidInstanceMap.Keys.OrderBy(x => x))
        {
            try
            {
                PlayerData? pd = DatabaseHelper.GetInstance<PlayerData>(uid);
                if (pd == null || !seen.Add(pd.Uid)) continue;
                players.Add(new Dictionary<string, object?>
                {
                    ["uid"] = pd.Uid,
                    ["nick"] = pd.Name ?? "",
                    ["warship_id"] = pd.WarshipId,
                    ["online"] = live.ContainsKey(pd.Uid),
                    ["eva"] = pd.WarshipId == EvaWarshipId
                });
            }
            catch (Exception ex)
            {
                Log.Warn($"[GM] warship list uid={uid} failed: {ex.Message}");
            }
        }

        return Json(new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["eva_id"] = EvaWarshipId,
            ["players"] = players
        });
    }

    // ---------------------------------------------------------------- 修改

    [HttpPost("/gm/api/warship")]
    public async Task<IActionResult> Save()
    {
        if (!IsAllowed()) return Deny();
        var body = await ReadBody();
        if (body == null) return Fail("请求体不是合法 JSON");

        if (!TryGetUInt(body.Value, "uid", out uint uid) || uid == 0u)
            return Fail("缺少 uid");
        if (!TryGetInt(body.Value, "warship_id", out int warshipId) || warshipId < 0)
            return Fail("缺少 warship_id（EVA 舰桥 = 400001，休伯利安 = 0）");

        Connection? live = FindLive((int)uid);
        string note;

        if (live != null && live.Player != null)
        {
            // 在线：改运行时对象 + 立刻推包，客户端当场换场景（不用重登）
            PlayerInstance player = live.Player;
            int old = player.Data.WarshipId;
            player.Data.WarshipId = warshipId;
            DatabaseHelper.MarkDirty(player.Data.Uid);

            // 和 SetWarshipReqHandler 完全一致：GetMainDataRsp(带 WarshipTheme) + SetWarshipRsp
            await live.SendPacket(new PacketGetMainDataRsp(player, (uint)warshipId));
            await live.SendPacket(CmdIds.SetWarshipRsp);

            note = $"在线玩家 uid={uid} WarshipId {old} -> {warshipId}，"
                + "GetMainDataRsp 已推送，客户端应该当场切场景。";
            Log.Info($"[Warship] uid={uid} {old} -> {warshipId}（在线，已推包）");
        }
        else
        {
            // 离线：只能写库，下次登录生效
            PlayerData? pd = DatabaseHelper.GetInstance<PlayerData>((int)uid);
            if (pd == null)
            {
                return Fail("找不到 uid=" + uid);
            }
            int old = pd.WarshipId;
            pd.WarshipId = warshipId;
            DatabaseHelper.MarkDirty(pd.Uid);
            note = $"玩家不在线，uid={uid} WarshipId {old} -> {warshipId} 已写入存档，"
                + "下次登录生效。";
            Log.Info($"[Warship] uid={uid} {old} -> {warshipId}（离线，只写库）");
        }

        return Json(new Dictionary<string, object?> { ["ok"] = true, ["output"] = note });
    }

    // ---------------------------------------------------------------- 工具

    private static Connection? FindLive(int uid)
    {
        try
        {
            foreach (var c in KcpListener.Connections.Values)
            {
                if (c is Connection conn && conn.Player != null && conn.Player.Data.Uid == uid)
                {
                    return conn;
                }
            }
        }
        catch
        {
            // GameServer 还没起
        }
        return null;
    }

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

    private static bool TryGetUInt(JsonElement obj, string name, out uint value)
    {
        value = 0u;
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var v)) return false;
        switch (v.ValueKind)
        {
            case JsonValueKind.Number:
                return v.TryGetUInt32(out value);
            case JsonValueKind.String:
                return uint.TryParse((v.GetString() ?? "").Trim(), out value);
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
}
