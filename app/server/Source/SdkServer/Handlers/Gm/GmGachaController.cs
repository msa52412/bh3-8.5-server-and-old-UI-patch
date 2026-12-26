using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using KianaBH.Data;
using KianaBH.GameServer.Game.Abyss;
using KianaBH.GameServer.Game.Gacha;
using KianaBH.Util;
using Microsoft.AspNetCore.Mvc;
using NJ = Newtonsoft.Json;

namespace KianaBH.SdkServer.Handlers.Gm;

/// <summary>
/// 网页 GM —— 「卡池设置」（参考 7.0 server-v2 Server/Http/Controllers/GmGachaController.cs）。
///
///   GET  /gm/gacha              编辑页（Config/Data/gacha.html）
///   GET  /gm/api/gacha/index    候选清单（Config/Data/gm_gacha_index.json：角色/武器/圣痕/完整套装）
///   GET  /gm/api/gacha/state    两个池当前生效的阵容（读 GachaCatalog 合并后的池）
///   POST /gm/api/gacha/pool1    {s, a:[4]}                      扩充池 UP S + 4 个 A 级角色
///   POST /gm/api/gacha/pool2    {upWeapon, weapons:[6], upStigmata:[3], sets:[[3]x4]}  精准池
///
/// 写文件：Config/Data/gacha_pool_1.json / gacha_pool_2.json（只存 featured/pity 特殊掉落 + 池元数据）。
/// GachaCatalog.Load 按「基础池普通掉落 + 覆盖文件特殊掉落」合并并热加载（文本比对），
/// 保存后客户端退出补给页再进一次即可看到新阵容，不用重启服务端也不用重登。
/// 写前会把旧覆盖文件备份到 Config/Data/gacha_backups/。
/// </summary>
[ApiController]
public class GmGachaController : ControllerBase
{
    private static readonly Logger Log = new("GM");
    private static readonly JsonSerializerOptions RespJson = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private static readonly object WriteLock = new();

    private const int Pool1Id = 1;
    private const int Pool2Id = 2;
    private const string BaseConfigName = "gacha_85.json";
    private const string IndexName = "gm_gacha_index.json";

    private static string DataPath => ConfigManager.Config.Path.DataPath;
    private static string BaseConfigPath => Path.Combine(DataPath, BaseConfigName);
    private static string IndexPath => Path.Combine(DataPath, IndexName);
    private static string PagePath => Path.Combine(DataPath, "gacha.html");
    private static string OverridePath(int poolId) => Path.Combine(DataPath, $"gacha_pool_{poolId}.json");
    private static string BackupDir => Path.Combine(DataPath, "gacha_backups");

    // ---------------------------------------------------------------- 页面 / 索引

    [HttpGet("/gm/gacha")]
    public IActionResult Page()
    {
        if (!IsAllowed()) return ContentPage("<h3>403</h3><p>GM 控制台只允许本机访问（abyss_ow.json 里 allow_remote=true 可放开）</p>", 403);
        if (!System.IO.File.Exists(PagePath))
            return ContentPage("<h3>缺少页面文件</h3><p>把 gacha.html 放到 <code>" + PagePath + "</code></p>", 200);
        return Content(System.IO.File.ReadAllText(PagePath, Encoding.UTF8), "text/html; charset=utf-8");
    }

    private ContentResult ContentPage(string html, int status)
    {
        Response.StatusCode = status;
        return Content("<html><body style=\"background:#111;color:#eee;font:14px/1.6 monospace\">" + html + "</body></html>",
            "text/html; charset=utf-8");
    }

    [HttpGet("/gm/api/gacha/index")]
    public IActionResult GetIndex()
    {
        if (!IsAllowed()) return Deny();
        try
        {
            if (!System.IO.File.Exists(IndexPath))
                return Fail("候选清单不存在：" + IndexPath + "（先运行 app/tools/gen_gacha_index_85.py --apply）");
            return Content(System.IO.File.ReadAllText(IndexPath, Encoding.UTF8), "application/json; charset=utf-8");
        }
        catch (Exception ex)
        {
            return Fail("读取候选清单失败：" + ex.Message);
        }
    }

    // ---------------------------------------------------------------- 查询

    [HttpGet("/gm/api/gacha/state")]
    public IActionResult GetState()
    {
        if (!IsAllowed()) return Deny();
        try
        {
            GachaIndex idx = LoadIndex();
            List<GachaPool> pools = GachaCatalog.Pools;
            GachaPool? p1 = pools.FirstOrDefault(p => p.Id == Pool1Id) ?? pools.FirstOrDefault(p => p.GachaType == 5u);
            GachaPool? p2 = pools.FirstOrDefault(p => p.Id == Pool2Id) ?? pools.FirstOrDefault(p => p.GachaType == 3u);

            // ---- 扩充池：只读 GM 特殊掉落（featured/pity）；featured 角色卡 = UP S 级，其余 = A 级
            var sList = new List<int>();
            var aList = new List<int>();
            if (p1 != null)
            {
                foreach (GachaDrop d in p1.Drops.Where(d => d.Featured || d.Pity))
                {
                    if (!IsKind(d, "avatarCard")) continue;
                    GachaIdxAvatar? av = idx.AvatarByCard((int)d.Id);
                    if (av == null) continue;
                    if (d.Featured) sList.Add(av.Id); else aList.Add(av.Id);
                }
            }

            // ---- 精准池
            int upWeapon = 0;
            var weapons = new List<int>();
            var upStigma = new List<int>();
            var sets = new List<List<int>>();
            var byBase = new Dictionary<string, List<int>>();
            var baseOrder = new List<string>();
            if (p2 != null)
            {
                foreach (GachaDrop d in p2.Drops.Where(d => d.Featured || d.Pity))
                {
                    int id = (int)d.Id;
                    if (IsKind(d, "weapon"))
                    {
                        if (d.Featured) upWeapon = id; else weapons.Add(id);
                    }
                    else if (IsKind(d, "stigmata"))
                    {
                        if (d.Featured)
                        {
                            upStigma.Add(id);
                        }
                        else
                        {
                            GachaIdxItem? it = idx.StigmataById(id);
                            string b = it?.BaseName ?? ("?" + id);
                            if (!byBase.ContainsKey(b)) { byBase[b] = new List<int>(); baseOrder.Add(b); }
                            byBase[b].Add(id);
                        }
                    }
                }
            }
            foreach (string b in baseOrder) sets.Add(byBase[b]);
            upStigma = upStigma.OrderBy(x => idx.StigmataById(x)?.PosRank ?? 9).ToList();

            int p1Special = p1 == null ? 0 : p1.Drops.Count(d => d.Featured || d.Pity);
            int p2Special = p2 == null ? 0 : p2.Drops.Count(d => d.Featured || d.Pity);

            var payload = new Dictionary<string, object?>
            {
                ["ok"] = true,
                ["effective"] = EffectiveSummary(),
                ["index"] = new Dictionary<string, object?>
                {
                    ["avatars"] = idx.Avatars.Count,
                    ["weapons"] = idx.Weapons.Count,
                    ["stigmata"] = idx.Stigmata.Count,
                    ["sets"] = idx.Sets.Count,
                    ["generated"] = idx.Generated
                },
                ["pool1"] = new Dictionary<string, object?>
                {
                    ["file"] = "gacha_pool_1.json",
                    ["title"] = p1?.Title ?? "",
                    ["type"] = p1?.GachaType ?? 0u,
                    ["s"] = sList.FirstOrDefault(),
                    ["a"] = aList,
                    ["content"] = p1?.Content ?? "",
                    ["drops"] = p1Special
                },
                ["pool2"] = new Dictionary<string, object?>
                {
                    ["file"] = "gacha_pool_2.json",
                    ["title"] = p2?.Title ?? "",
                    ["type"] = p2?.GachaType ?? 0u,
                    ["upWeapon"] = upWeapon,
                    ["weapons"] = weapons,
                    ["upStigmata"] = upStigma,
                    ["sets"] = sets,
                    ["content"] = p2?.Content ?? "",
                    ["drops"] = p2Special
                }
            };
            return Json(payload);
        }
        catch (Exception ex)
        {
            Log.Warn("[GM] [卡池] 读取 state 失败：" + ex);
            return Fail("读取卡池状态失败：" + ex.Message);
        }
    }

    private static string EffectiveSummary()
    {
        var parts = new List<string>();
        foreach (GachaPool p in GachaCatalog.Pools)
        {
            int sp = p.Drops.Count(d => d.Featured || d.Pity);
            parts.Add($"池{p.Id}[{p.Title} type={p.GachaType} 特殊掉落={sp} UP={p.UpAvatarId}]");
        }
        return parts.Count == 0 ? "（无卡池）" : string.Join("; ", parts);
    }

    // ---------------------------------------------------------------- 保存：扩充池

    [HttpPost("/gm/api/gacha/pool1")]
    public async Task<IActionResult> SavePool1()
    {
        if (!IsAllowed()) return Deny();
        try
        {
            JsonElement? body = await ReadBody();
            if (body == null || body.Value.ValueKind != JsonValueKind.Object) return Fail("请求体不是合法 JSON");
            JsonElement root = body.Value;
            if (!TryGetInt(root, "s", out int sId) || sId <= 0) return Fail("缺少 UP 的 S 级角色（s）");
            List<int> aIds = GetIntArray(root, "a").Where(x => x != 0).ToList();

            GachaIndex idx = LoadIndex();
            GachaIdxAvatar? up = idx.Avatars.FirstOrDefault(x => x.Id == sId);
            if (up == null) return Fail("S 级角色 " + sId + " 不在候选清单里（先在页面上从下拉里选）");
            if (up.Star != "S") return Fail("角色 " + sId + " " + up.Name + " 是 " + up.Star + " 级，UP 位只能放 S 级");
            if (aIds.Count != 4) return Fail("A 级角色要正好 4 个，现在 " + aIds.Count + " 个");
            if (aIds.Distinct().Count() != aIds.Count) return Fail("A 级角色有重复：" + string.Join(", ", aIds));
            if (aIds.Contains(sId)) return Fail("A 级里不能放 UP 的那个 S 级角色");

            var badA = new List<string>();
            var namesA = new List<string>();
            foreach (int id in aIds)
            {
                GachaIdxAvatar? av = idx.Avatars.FirstOrDefault(x => x.Id == id);
                if (av == null) { badA.Add(id + "（清单里没有）"); continue; }
                if (av.Star != "A") { badA.Add(id + " " + av.Name + " 是 " + av.Star + " 级"); continue; }
                namesA.Add(av.Name);
            }
            if (badA.Count > 0) return Fail("A 级角色不合法：" + string.Join("；", badA));

            GachaPool pool = LoadBasePool(Pool1Id);
            GachaPool effPool = GachaCatalog.Pools.FirstOrDefault(p => p.Id == Pool1Id) ?? pool;
            int upW = ItemWeight(effPool, "avatarCard", (uint)up.Card, true, 57);

            var drops = new List<GachaDrop>
            {
                new() { Kind = "avatarCard", Id = (uint)up.Card, Rarity = 3, Num = 1, Weight = upW, Featured = true, Pity = false }
            };
            foreach (int id in aIds)
            {
                GachaIdxAvatar av = idx.Avatars.First(x => x.Id == id);
                drops.Add(new GachaDrop
                {
                    Kind = "avatarCard", Id = (uint)av.Card, Rarity = 2, Num = 1,
                    Weight = ItemWeight(effPool, "avatarCard", (uint)av.Card, false, 202),
                    Featured = false, Pity = true
                });
            }

            pool.Drops = drops;
            pool.Content = "本期 UP：" + up.Name;
            pool.UpAvatarId = (uint)sId;
            pool.DisplayVideoAvatar = (uint)sId;
            // 对齐 7.0 server-v2：觉醒角色（avatar_type=1）碎片兑换用 ex_id=2 / 100 能量，否则 ex_id=1 / 210
            bool awakened = (GachaCatalog.Avatar((uint)sId)?.AvatarType ?? 0u) == 1u;
            pool.ExId = awakened ? 2u : 1u;
            pool.ExEnergyNeed = awakened ? 100u : 210u;
            pool.ExEnergyPerDraw = 50u;

            WriteOverride(Pool1Id, pool);

            var sb = new StringBuilder();
            sb.AppendLine("扩充池已保存（gacha_pool_1.json）");
            sb.AppendLine("  UP S级：" + up.Name + "（avatarID " + sId + " → 角色卡 " + up.Card + "，权重 " + upW + "）");
            sb.AppendLine("  A 级  ：" + string.Join(" / ", namesA));
            sb.AppendLine("  保底次数没动，现有物品保留独立权重。客户端退出补给页再进一次即可看到。");
            Log.Info($"[GM] [卡池] 扩充池保存 UP={sId}({up.Name}) A=[{string.Join(",", aIds)}]");
            return Json(new Dictionary<string, object?> { ["ok"] = true, ["output"] = sb.ToString() });
        }
        catch (Exception ex)
        {
            Log.Warn("[GM] [卡池] 保存扩充池失败：" + ex);
            return Fail("保存失败：" + ex.Message);
        }
    }

    // ---------------------------------------------------------------- 保存：精准池

    [HttpPost("/gm/api/gacha/pool2")]
    public async Task<IActionResult> SavePool2()
    {
        if (!IsAllowed()) return Deny();
        try
        {
            JsonElement? body = await ReadBody();
            if (body == null || body.Value.ValueKind != JsonValueKind.Object) return Fail("请求体不是合法 JSON");
            JsonElement root = body.Value;
            if (!TryGetInt(root, "upWeapon", out int upWeapon) || upWeapon <= 0) return Fail("缺少 UP 武器（upWeapon）");
            List<int> weapons = GetIntArray(root, "weapons").Where(x => x != 0).ToList();
            List<int> upStigma = GetIntArray(root, "upStigmata").Where(x => x != 0).ToList();
            List<List<int>> sets = GetIntMatrix(root, "sets")
                .Select(x => x.Where(i => i != 0).ToList())
                .Where(x => x.Count > 0)
                .ToList();

            GachaIndex idx = LoadIndex();

            GachaIdxItem? upWItem = idx.WeaponById(upWeapon);
            if (upWItem == null) return Fail("UP 武器 " + upWeapon + " 不在候选清单里");
            if (weapons.Count != 6) return Fail("其他武器要正好 6 个，现在 " + weapons.Count + " 个");
            var badW = new List<string>();
            foreach (int id in weapons)
                if (idx.WeaponById(id) == null) badW.Add(id + "（清单里没有）");
            if (badW.Count > 0) return Fail("其他武器不合法：" + string.Join("；", badW));
            var allWeapon = new List<int> { upWeapon };
            allWeapon.AddRange(weapons);
            if (allWeapon.Distinct().Count() != allWeapon.Count) return Fail("武器有重复：UP 和「其他」里不能放同一把");

            if (upStigma.Count != 3) return Fail("UP 圣痕要正好 3 件（上/中/下），现在 " + upStigma.Count + " 件");
            string[] wantPos = ["T", "M", "B"];
            string[] posCn = ["上", "中", "下"];
            var badS = new List<string>();
            for (int i = 0; i < 3; i++)
            {
                GachaIdxItem? it = idx.StigmataById(upStigma[i]);
                if (it == null) { badS.Add(upStigma[i] + "（清单里没有）"); continue; }
                if (it.Pos != wantPos[i]) badS.Add("第 " + (i + 1) + " 个应是「" + posCn[i] + "」，填的是 " + it.Name);
            }
            if (badS.Count > 0) return Fail("UP 圣痕不合法：" + string.Join("；", badS));

            if (sets.Count != 4) return Fail("其他圣痕要正好 4 套，现在 " + sets.Count + " 套");
            var badSet = new List<string>();
            for (int i = 0; i < sets.Count; i++)
            {
                if (sets[i].Count != 3) { badSet.Add("第 " + (i + 1) + " 套不是 3 件"); continue; }
                var bases = new List<string>();
                var setIds = new List<int>();
                foreach (int id in sets[i])
                {
                    GachaIdxItem? it = idx.StigmataById(id);
                    if (it == null) { badSet.Add("第 " + (i + 1) + " 套里的 " + id + " 清单里没有"); continue; }
                    bases.Add(it.BaseName);
                    if (it.SetId != 0) setIds.Add(it.SetId);
                }
                if (bases.Count != 3) continue;
                bool sameSet = setIds.Count == 3 && setIds.Distinct().Count() == 1;
                bool sameName = bases.Distinct().Count() == 1;
                if (!sameSet && !sameName)
                    badSet.Add("第 " + (i + 1) + " 套的三件既不同名也不属于同一套装：" + string.Join(" / ", bases));
            }
            if (badSet.Count > 0) return Fail("其他圣痕不合法：" + string.Join("；", badSet));

            var allStigma = new List<int>(upStigma);
            foreach (List<int> s in sets) allStigma.AddRange(s);
            if (allStigma.Distinct().Count() != allStigma.Count) return Fail("圣痕有重复：UP 和其他套之间、或套与套之间不能放同一件");

            GachaPool pool = LoadBasePool(Pool2Id);
            GachaPool effPool = GachaCatalog.Pools.FirstOrDefault(p => p.Id == Pool2Id) ?? pool;
            int upWt = ItemWeight(effPool, "weapon", (uint)upWeapon, true, 64);

            var drops = new List<GachaDrop>
            {
                new() { Kind = "weapon", Id = (uint)upWeapon, Rarity = (uint)upWItem.DropRarity, Num = 1, Weight = upWt, Featured = true, Pity = true }
            };
            foreach (int id in weapons)
            {
                GachaIdxItem it = idx.WeaponById(id)!;
                drops.Add(new GachaDrop
                {
                    Kind = "weapon", Id = (uint)id, Rarity = (uint)it.DropRarity, Num = 1,
                    Weight = ItemWeight(effPool, "weapon", (uint)id, false, 32), Featured = false, Pity = true
                });
            }
            foreach (int id in upStigma)
            {
                GachaIdxItem it = idx.StigmataById(id)!;
                drops.Add(new GachaDrop
                {
                    Kind = "stigmata", Id = (uint)id, Rarity = (uint)it.DropRarity, Num = 1,
                    Weight = ItemWeight(effPool, "stigmata", (uint)id, true, 64), Featured = true, Pity = true
                });
            }
            var setNames = new List<string>();
            foreach (List<int> s in sets)
            {
                GachaIdxItem? first = idx.StigmataById(s[0]);
                setNames.Add(first?.BaseName ?? s[0].ToString());
                foreach (int id in s)
                {
                    GachaIdxItem it = idx.StigmataById(id)!;
                    drops.Add(new GachaDrop
                    {
                        Kind = "stigmata", Id = (uint)id, Rarity = (uint)it.DropRarity, Num = 1,
                        Weight = ItemWeight(effPool, "stigmata", (uint)id, false, 32), Featured = false, Pity = true
                    });
                }
            }

            pool.Drops = drops;
            pool.Content = "本期 UP：" + upWItem.Name + " + " + UpSetName(idx, upStigma) + "（上/中/下）";

            WriteOverride(Pool2Id, pool);

            var sb = new StringBuilder();
            sb.AppendLine("精准池已保存（gacha_pool_2.json）");
            sb.AppendLine("  UP 武器：" + upWItem.Name + "（权重 " + upWt + "）");
            sb.AppendLine("  其他武器 " + weapons.Count + " 把：" + string.Join(" / ", weapons.Select(x => idx.WeaponById(x)!.Name)));
            sb.AppendLine("  UP 圣痕：" + string.Join(" / ", upStigma.Select(x => idx.StigmataById(x)!.Name)));
            sb.AppendLine("  其他圣痕 " + sets.Count + " 套：" + string.Join(" / ", setNames));
            sb.AppendLine("  共 " + drops.Count + " 条掉落，保底次数没动。客户端退出补给页再进一次即可看到。");
            Log.Info($"[GM] [卡池] 精准池保存 UP武器={upWeapon} 武器=[{string.Join(",", weapons)}] UP圣痕=[{string.Join(",", upStigma)}] 套装=[{string.Join(",", setNames)}]");
            return Json(new Dictionary<string, object?> { ["ok"] = true, ["output"] = sb.ToString() });
        }
        catch (Exception ex)
        {
            Log.Warn("[GM] [卡池] 保存精准池失败：" + ex);
            return Fail("保存失败：" + ex.Message);
        }
    }

    /// <summary>UP 圣痕的套名（去掉「（上）」这类后缀）。</summary>
    private static string UpSetName(GachaIndex idx, List<int> upStigma)
    {
        var bases = upStigma
            .Select(x => idx.StigmataById(x)?.BaseName)
            .Where(x => !string.IsNullOrEmpty(x))
            .Distinct()
            .ToList();
        return bases.Count == 0 ? "圣痕" : string.Join(" + ", bases);
    }

    // ---------------------------------------------------------------- 读写池文件

    /// <summary>从 gacha_85.json 读取基础池（作为元数据模板：标题/图片/视频/保底次数等原样保留）。</summary>
    private static GachaPool LoadBasePool(int poolId)
    {
        if (!System.IO.File.Exists(BaseConfigPath))
            throw new InvalidOperationException("基础卡池文件不存在：" + BaseConfigPath);
        GachaCatalogFile file = NJ.JsonConvert.DeserializeObject<GachaCatalogFile>(
            System.IO.File.ReadAllText(BaseConfigPath, Encoding.UTF8)) ?? new GachaCatalogFile();
        GachaPool? pool = file.Pools.FirstOrDefault(p => p.Id == poolId);
        return pool ?? throw new InvalidOperationException(BaseConfigName + " 里找不到卡池 id=" + poolId);
    }

    /// <summary>只写覆盖文件 gacha_pool_N.json；GachaCatalog 按文本热加载并与基础池普通掉落合并。</summary>
    private static void WriteOverride(int poolId, GachaPool pool)
    {
        string path = OverridePath(poolId);
        lock (WriteLock)
        {
            string json = NJ.JsonConvert.SerializeObject(pool, NJ.Formatting.Indented);
            // 写前自检，别把覆写文件写坏
            GachaPool? check = NJ.JsonConvert.DeserializeObject<GachaPool>(json);
            if (check == null || check.Drops == null || check.Drops.Count == 0)
                throw new InvalidOperationException("生成的 drops 是空的，拒绝写入");
            try
            {
                Directory.CreateDirectory(BackupDir);
                if (System.IO.File.Exists(path))
                {
                    string bak = Path.Combine(BackupDir,
                        $"gacha_pool_{poolId}.json.{DateTime.Now:yyyyMMdd_HHmmss_fff}.bak");
                    System.IO.File.Copy(path, bak, true);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("[GM] [卡池] 备份失败（继续写）：" + ex.Message);
            }
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(path, json, new UTF8Encoding(false));
        }
        Log.Info($"[GM] [卡池] 已写入 gacha_pool_{poolId}.json（{pool.Drops.Count} 条掉落）");
    }

    private static GachaIndex LoadIndex()
    {
        if (!System.IO.File.Exists(IndexPath))
            throw new InvalidOperationException("候选清单不存在：" + IndexPath + "（先运行 app/tools/gen_gacha_index_85.py --apply）");
        GachaIndex idx = NJ.JsonConvert.DeserializeObject<GachaIndex>(
            System.IO.File.ReadAllText(IndexPath, Encoding.UTF8)) ?? throw new InvalidOperationException("候选清单解析成空");
        idx.Normalize();
        return idx;
    }

    /// <summary>保留同种类、同 UP 分类、同物品的独立权重；新物品沿用同分类第一个正权重，没有再兜底。</summary>
    private static int ItemWeight(GachaPool pool, string kind, uint id, bool featured, int fallback)
    {
        var category = pool.Drops
            .Where(d => IsKind(d, kind) && d.Featured == featured && (d.Pity || d.Featured))
            .ToList();
        GachaDrop? exact = category.FirstOrDefault(d => d.Id == id);
        if (exact != null && exact.Weight >= 0) return exact.Weight;
        foreach (GachaDrop d in category)
            if (d.Weight > 0) return d.Weight;
        return fallback;
    }

    private static bool IsKind(GachaDrop d, string kind)
        => string.Equals(d.Kind ?? "", kind, StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- 鉴权 / 响应 / 解析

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
        Content(System.Text.Json.JsonSerializer.Serialize(payload, RespJson), "application/json; charset=utf-8");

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
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out JsonElement v)) return false;
        if (v.ValueKind == JsonValueKind.Number) return v.TryGetInt32(out value);
        if (v.ValueKind == JsonValueKind.String) return int.TryParse((v.GetString() ?? "").Trim(), out value);
        return false;
    }

    private static List<int> GetIntArray(JsonElement obj, string name)
    {
        var list = new List<int>();
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out JsonElement v)) return list;
        if (v.ValueKind != JsonValueKind.Array) return list;
        foreach (JsonElement e in v.EnumerateArray())
        {
            if (e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out int x)) list.Add(x);
            else if (e.ValueKind == JsonValueKind.String && int.TryParse(e.GetString(), out int y)) list.Add(y);
        }
        return list;
    }

    private static List<List<int>> GetIntMatrix(JsonElement obj, string name)
    {
        var list = new List<List<int>>();
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out JsonElement v)) return list;
        if (v.ValueKind != JsonValueKind.Array) return list;
        foreach (JsonElement row in v.EnumerateArray())
        {
            var inner = new List<int>();
            if (row.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement e in row.EnumerateArray())
                {
                    if (e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out int x)) inner.Add(x);
                    else if (e.ValueKind == JsonValueKind.String && int.TryParse(e.GetString(), out int y)) inner.Add(y);
                }
            }
            list.Add(inner);
        }
        return list;
    }

    // ---------------------------------------------------------------- 候选清单 DTO（字段对齐 gm_gacha_index.json）

    public sealed class GachaIdxAvatar
    {
        [NJ.JsonProperty("id")] public int Id { get; set; }
        [NJ.JsonProperty("card")] public int Card { get; set; }
        [NJ.JsonProperty("name")] public string Name { get; set; } = "";
        [NJ.JsonProperty("alias")] public string Alias { get; set; } = "";
        [NJ.JsonProperty("star")] public string Star { get; set; } = "";
    }

    public sealed class GachaIdxItem
    {
        [NJ.JsonProperty("id")] public int Id { get; set; }
        [NJ.JsonProperty("name")] public string Name { get; set; } = "";
        [NJ.JsonProperty("star")] public int Star { get; set; }
        [NJ.JsonProperty("ids")] public List<int>? Ids { get; set; }
        [NJ.JsonProperty("ph")] public bool Placeholder { get; set; }
        [NJ.JsonProperty("pos")] public string? Pos { get; set; }
        [NJ.JsonProperty("base")] public string? BaseName { get; set; }
        [NJ.JsonProperty("set")] public int SetId { get; set; }

        internal int PosRank => Pos == "T" ? 0 : Pos == "M" ? 1 : Pos == "B" ? 2 : 9;
        internal int DropRarity => Star > 0 ? Star : 5;
    }

    public sealed class GachaIdxSet
    {
        [NJ.JsonProperty("name")] public string Name { get; set; } = "";
        [NJ.JsonProperty("star")] public int Star { get; set; }
        [NJ.JsonProperty("set")] public int SetId { get; set; }
        [NJ.JsonProperty("mix")] public bool Mix { get; set; }
        [NJ.JsonProperty("parts")] public List<string>? Parts { get; set; }
        [NJ.JsonProperty("t")] public int T { get; set; }
        [NJ.JsonProperty("m")] public int M { get; set; }
        [NJ.JsonProperty("b")] public int B { get; set; }
    }

    public sealed class GachaIndex
    {
        [NJ.JsonProperty("generated")] public string Generated { get; set; } = "";
        [NJ.JsonProperty("avatars")] public List<GachaIdxAvatar> Avatars { get; set; } = [];
        [NJ.JsonProperty("weapons")] public List<GachaIdxItem> Weapons { get; set; } = [];
        [NJ.JsonProperty("stigmata")] public List<GachaIdxItem> Stigmata { get; set; } = [];
        [NJ.JsonProperty("sets")] public List<GachaIdxSet> Sets { get; set; } = [];

        private Dictionary<int, GachaIdxAvatar>? _byCard;
        private Dictionary<int, GachaIdxItem>? _weaponById;
        private Dictionary<int, GachaIdxItem>? _stigmaById;

        internal void Normalize()
        {
            Avatars ??= [];
            Weapons ??= [];
            Stigmata ??= [];
            Sets ??= [];

            _byCard = new Dictionary<int, GachaIdxAvatar>();
            foreach (GachaIdxAvatar a in Avatars)
                if (a.Card != 0) _byCard[a.Card] = a;

            _weaponById = new Dictionary<int, GachaIdxItem>();
            foreach (GachaIdxItem it in Weapons)
            {
                foreach (int id in it.Ids ?? [it.Id]) _weaponById[id] = it;
                _weaponById[it.Id] = it;
            }

            _stigmaById = new Dictionary<int, GachaIdxItem>();
            foreach (GachaIdxItem it in Stigmata)
            {
                foreach (int id in it.Ids ?? [it.Id]) _stigmaById[id] = it;
                _stigmaById[it.Id] = it;
            }
        }

        internal GachaIdxAvatar? AvatarByCard(int card)
            => _byCard != null && _byCard.TryGetValue(card, out GachaIdxAvatar? a) ? a : null;

        internal GachaIdxItem? WeaponById(int id)
            => _weaponById != null && _weaponById.TryGetValue(id, out GachaIdxItem? it) ? it : null;

        internal GachaIdxItem? StigmataById(int id)
            => _stigmaById != null && _stigmaById.TryGetValue(id, out GachaIdxItem? it) ? it : null;
    }
}
