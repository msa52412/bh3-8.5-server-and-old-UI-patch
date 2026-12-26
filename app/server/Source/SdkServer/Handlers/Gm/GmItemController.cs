using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using KianaBH.Data;
using KianaBH.Enums.Item;
using KianaBH.GameServer.Game.Abyss;
using KianaBH.GameServer.Game.Player;
using KianaBH.GameServer.Server;
using KianaBH.KcpSharp;
using KianaBH.Util;
using Microsoft.AspNetCore.Mvc;

namespace KianaBH.SdkServer.Handlers.Gm;

/// <summary>
/// 网页 GM —— 「道具发放（按 ID）」（2026-12-23）：
///   GET  /gm/api/item_info?id=30310         查 ID 对应物品（中文名来自 doc/装备物品ID表_8.5.xlsx 生成的 item_catalog_85.json）
///   POST /gm/api/give_item                   { uid, id, count, type?, level? } 给在线玩家发道具
///
/// 自动识别顺序（与 ID 表分类一致，重叠 ID 取“道具”优先）：
///   圣痕(stigmata) -> 武器(weapon) -> 材料(material) -> 角色(avatar)
/// 也支持显式 type=weapon/stigmata/material/avatar 消除歧义（如 20001 既是武器 id 也是角色 id）。
/// 武器/圣痕默认发满级（conf.MaxLv），角色默认 1 级且已拥有则跳过；材料叠加数量。
/// </summary>
[ApiController]
public class GmItemController : ControllerBase
{
    private static readonly Logger Log = new("GM");
    private static readonly JsonSerializerOptions RespJson = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    // ---------------------------------------------------------------- 目录（xlsx 导出）

    private sealed class ItemCatalog
    {
        public Dictionary<string, Dictionary<string, string[]>>? Categories { get; set; }
    }

    private static readonly object CatalogGate = new();
    private static ItemCatalog? _catalog;

    private static ItemCatalog LoadCatalog()
    {
        lock (CatalogGate)
        {
            if (_catalog != null) return _catalog;
            try
            {
                string path = Path.Combine(ConfigManager.Config.Path.DataPath, "item_catalog_85.json");
                if (System.IO.File.Exists(path))
                {
                    var cat = JsonSerializer.Deserialize<ItemCatalog>(
                        System.IO.File.ReadAllText(path, Encoding.UTF8),
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    _catalog = cat ?? new ItemCatalog();
                }
                else
                {
                    _catalog = new ItemCatalog();
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[GM] load item_catalog_85.json failed: " + ex.Message);
                _catalog = new ItemCatalog();
            }
            return _catalog;
        }
    }

    private static string? CatalogName(string type, int id)
    {
        var cats = LoadCatalog().Categories;
        if (cats == null || !cats.TryGetValue(type, out var map)) return null;
        return map.TryGetValue(id.ToString(), out var row) && row.Length > 0 ? row[0] : null;
    }

    private static bool CatalogHas(string type, int id)
    {
        var cats = LoadCatalog().Categories;
        return cats != null && cats.TryGetValue(type, out var map) && map.ContainsKey(id.ToString());
    }

    private static string TypeCn(string type) => type switch
    {
        "stigmata" => "圣痕",
        "weapon" => "武器",
        "material" => "材料",
        "avatar" => "角色",
        _ => type
    };

    private static string NormalizeType(string? raw)
    {
        var t = (raw ?? "").Trim().ToLowerInvariant();
        return t switch
        {
            "weapon" or "武器" => "weapon",
            "stigmata" or "圣痕" => "stigmata",
            "material" or "材料" => "material",
            "avatar" or "character" or "角色" => "avatar",
            _ => "auto"
        };
    }

    private static bool IsLoaded(string type, int id) => type switch
    {
        "weapon" => GameData.WeaponData.ContainsKey(id),
        "stigmata" => GameData.StigmataData.ContainsKey(id),
        "material" => GameData.MaterialData.ContainsKey(id),
        "avatar" => GameData.AvatarData.ContainsKey(id),
        _ => false
    };

    private static readonly string[] AutoOrder = ["stigmata", "weapon", "material", "avatar"];

    // ---------------------------------------------------------------- 查询

    [HttpGet("/gm/api/item_info")]
    public IActionResult ItemInfo(int id)
    {
        if (!IsAllowed()) return Deny();
        if (id <= 0) return Fail("缺少 id");

        var matches = new List<Dictionary<string, object?>>();
        foreach (var type in AutoOrder)
        {
            bool loaded = IsLoaded(type, id);
            string? name = CatalogName(type, id);
            if (!loaded && name == null) continue;
            matches.Add(new Dictionary<string, object?>
            {
                ["type"] = type,
                ["type_cn"] = TypeCn(type),
                ["name"] = name ?? "",
                ["loaded"] = loaded
            });
        }

        return Json(new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["id"] = id,
            ["matches"] = matches
        });
    }

    // ---------------------------------------------------------------- 发放

    [HttpPost("/gm/api/give_item")]
    public async Task<IActionResult> GiveItem()
    {
        if (!IsAllowed()) return Deny();
        var body = await ReadBody();
        if (body == null) return Fail("请求体不是合法 JSON");

        if (!TryGetInt(body.Value, "uid", out int uid) || uid <= 0) return Fail("缺少 uid（先在左侧选中在线会话）");
        if (!TryGetInt(body.Value, "id", out int id) || id <= 0) return Fail("缺少道具 ID");
        if (!TryGetInt(body.Value, "count", out int count) || count <= 0) count = 1;
        if (count > 9999) return Fail("单次数量上限 9999");
        int level = 0;
        if (body.Value.ValueKind == JsonValueKind.Object && body.Value.TryGetProperty("level", out _))
            TryGetInt(body.Value, "level", out level);
        string typeReq = "auto";
        if (body.Value.ValueKind == JsonValueKind.Object &&
            body.Value.TryGetProperty("type", out var tv) && tv.ValueKind == JsonValueKind.String)
            typeReq = NormalizeType(tv.GetString());

        // 解析类型
        string type = typeReq;
        if (type == "auto")
        {
            type = AutoOrder.FirstOrDefault(t => IsLoaded(t, id)) ?? "";
            if (type == "")
            {
                var catTypes = AutoOrder.Where(t => CatalogHas(t, id)).Select(TypeCn).ToList();
                if (catTypes.Count > 0)
                    return Fail($"ID {id} 在物品表中属于「{string.Join("/", catTypes)}」，但服务端配置未加载（可能是试用/特殊角色或无数据条目）");
                return Fail($"找不到 ID={id}（核对清单：圣痕/武器/材料/角色表均无此 ID）");
            }
        }
        else if (!IsLoaded(type, id))
        {
            return Fail($"ID {id} 不是有效的{TypeCn(type)}（服务端 {TypeCn(type)}配置里没有该 ID）");
        }

        Connection? live = FindLive(uid);
        if (live == null || live.Player == null)
            return Fail($"玩家 uid={uid} 不在线：请先在客户端登录，并在 GM 页面左侧选中该会话");

        PlayerInstance player = live.Player;
        string display = CatalogName(type, id) ?? $"ID {id}";
        string detail;
        try
        {
            switch (type)
            {
                case "weapon":
                {
                    var conf = GameData.WeaponData[id];
                    int lv = level > 0 ? Math.Clamp(level, 1, conf.MaxLv) : conf.MaxLv;
                    int before = player.InventoryManager!.Data.WeaponItems.Count;
                    for (int i = 0; i < count; i++)
                        await player.InventoryManager!.AddItem(id, 1, ItemMainTypeEnum.Weapon, lv, 0, sync: false);
                    int added = player.InventoryManager!.Data.WeaponItems.Count - before;
                    await player.SyncInventory();
                    detail = $"已发放 {display}（武器 ID={id}）× {added}，等级 {lv}"
                           + (added < count ? $"（背包上限/重复导致实际 {added}/{count}）" : "");
                    break;
                }
                case "stigmata":
                {
                    var conf = GameData.StigmataData[id];
                    int lv = level > 0 ? Math.Clamp(level, 1, conf.MaxLv) : conf.MaxLv;
                    int before = player.InventoryManager!.Data.StigmataItems.Count;
                    for (int i = 0; i < count; i++)
                        await player.InventoryManager!.AddItem(id, 1, ItemMainTypeEnum.Stigmata, lv, 0, sync: false);
                    int added = player.InventoryManager!.Data.StigmataItems.Count - before;
                    await player.SyncInventory();
                    detail = $"已发放 {display}（圣痕 ID={id}）× {added}，等级 {lv}"
                           + (added < count ? $"（背包上限导致实际 {added}/{count}）" : "");
                    break;
                }
                case "material":
                {
                    var old = player.InventoryManager!.Data.MaterialItems.Find(x => x.ItemId == id);
                    int before = old?.Count ?? 0;
                    await player.InventoryManager!.AddItem(id, count, ItemMainTypeEnum.Material, 0, 0, sync: false);
                    int after = player.InventoryManager!.Data.MaterialItems.Find(x => x.ItemId == id)?.Count ?? 0;
                    await player.SyncInventory();
                    detail = $"已发放 {display}（材料 ID={id}）× {count}：{before} -> {after}";
                    break;
                }
                case "avatar":
                {
                    if (player.AvatarManager!.GetAvatar(id) != null)
                        return Fail($"角色 {display}（ID={id}）已拥有，未重复发放");
                    int lv = level > 0 ? Math.Clamp(level, 1, 80) : 1;
                    var added = await player.AvatarManager!.AddAvatar(id, lv, null, sync: true);
                    if (added == null) return Fail($"角色 ID={id} 发放失败（服务端未加载或创建失败）");
                    await player.SyncInventory();
                    detail = $"已发放角色 {display}（ID={id}），等级 {lv}";
                    break;
                }
                default:
                    return Fail("未知类型：" + type);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[GM] give_item uid={uid} id={id} type={type} failed: {ex.Message}");
            return Fail("发放失败：" + ex.Message);
        }

        Log.Info($"[GM] give_item uid={uid} type={type} id={id} count={count}: {detail}");
        return Json(new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["output"] = detail,
            ["item"] = new Dictionary<string, object?>
            {
                ["type"] = type,
                ["type_cn"] = TypeCn(type),
                ["id"] = id,
                ["name"] = display,
                ["count"] = count
            }
        });
    }

    // ---------------------------------------------------------------- 工具

    private static Connection? FindLive(int uid)
    {
        try
        {
            foreach (var c in KcpListener.Connections.Values)
            {
                if (c is Connection conn && conn.Player != null && conn.Player.Data.Uid == uid)
                    return conn;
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
