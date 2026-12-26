using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using KianaBH.Data;
using KianaBH.GameServer.Game.Abyss;
using KianaBH.Util;
using Microsoft.AspNetCore.Mvc;

namespace KianaBH.SdkServer.Handlers.Gm;

/// <summary>
/// 网页 GM —— 三套深渊（迪拉克之海 type=2 / 量子奇点 type=3 / 超弦空间 type=4）调参面板。
/// 参考 7.0 的 GmEndlessController，8.5 实现：
///   GET  /gm                        页面（Config/Data/gm.html）
///   GET  /gm/api/endless            当前调参 + 生效配置 + 四层结构 + 进度（含超弦）
///   GET  /gm/api/endless/configs    指定 type 的 BattleConfig 列表（旧深渊 2/3，供前端搜索）
///   POST /gm/api/endless/dirac      {id, temp} 写 abyss_ow.json（文本热加载，无需重启）
///   POST /gm/api/endless/quantum    {id, temp}
///   POST /gm/api/endless/ultra      {id: "110"|"110,165", temp} 写 ultra_endless.json
///   POST /gm/api/endless/select     {mode} 切换当前深渊模式（dirac/quantum/ultra 或 2/3/4）
///   POST /gm/api/endless/reset      {uid, mode} 清空进度（内存 + abyss_state.json / ultra_endless_state.json）
///
/// 鉴权与 7.0 一致：只允许本机访问；abyss_ow.json 里 allow_remote=true 可放开。
/// 返回一律手动 JsonSerializer.Serialize，避免 MVC 的 SnakeCaseLower 命名策略
/// 改变匿名对象的字段名。
/// </summary>
[ApiController]
public class GmEndlessController : ControllerBase
{
    private static readonly Logger Log = new("GM");

    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    private static readonly JsonSerializerOptions RespJson = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    // ---------------------------------------------------------------- 页面

    [HttpGet("/gm")]
    public IActionResult Page()
    {
        if (!IsAllowed()) return ContentPage("<h3>403</h3><p>GM 控制台只允许本机访问（abyss_ow.json 里 allow_remote=true 可放开）</p>", 403);
        string path = Path.Combine(ConfigManager.Config.Path.DataPath, "gm.html");
        if (!System.IO.File.Exists(path))
            return ContentPage("<h3>缺少页面文件</h3><p>把 gm.html 放到 <code>" + path + "</code></p>", 200);
        return Content(System.IO.File.ReadAllText(path, Encoding.UTF8), "text/html; charset=utf-8");
    }

    private ContentResult ContentPage(string html, int status)
    {
        Response.StatusCode = status;
        return Content("<html><body style=\"background:#111;color:#eee;font:14px/1.6 monospace\">" + html + "</body></html>",
            "text/html; charset=utf-8");
    }

    // ---------------------------------------------------------------- 查询

    [HttpGet("/gm/api/endless")]
    public IActionResult GetState()
    {
        if (!IsAllowed()) return Deny();

        var diracGroup = OwEndlessConfig.ResolveGroup(2, OwEndlessConfig.DefaultGroupLevel(2));
        uint diracCfg = OwEndlessConfig.ResolveRequestedBattleConfigId(2,
            OwEndlessConfig.BattleHardLevel(2, (uint)diracGroup.GroupHardLevel));
        uint diracHard = OwEndlessConfig.EffectiveHardLevel(2, (uint)diracGroup.GroupHardLevel);

        var qtGroup = OwEndlessConfig.ResolveGroup(3, OwEndlessConfig.DefaultGroupLevel(3));
        uint qtCfg = OwEndlessConfig.ResolveRequestedBattleConfigId(3,
            OwEndlessConfig.BattleHardLevel(3, (uint)qtGroup.GroupHardLevel));
        uint qtHard = OwEndlessConfig.EffectiveHardLevel(3, (uint)qtGroup.GroupHardLevel);

        var payload = new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["selected"] = OwEndlessConfig.SelectedType,
            ["file"] = OwTuning.FilePath,
            ["allow_remote"] = OwTuning.AllowRemote,
            ["dirac"] = new Dictionary<string, object?>
            {
                // 7.0 前端直接用 id/temp 回填输入框：这里给「当前生效值」
                // （文件里 0=默认时也显示 52144/460，而不是 0）
                ["id"] = diracCfg,
                ["temp"] = diracHard,
                ["groupLevel"] = diracGroup.GroupLevel,
                ["file_id"] = OwTuning.BattleConfigId,
                ["file_temp"] = OwTuning.HardLevel,
                ["group_level"] = OwTuning.GroupLevel,
                ["effective_id"] = diracCfg,
                ["effective_temp"] = diracHard,
                ["effective_group_level"] = diracGroup.GroupLevel,
                ["default_id"] = OwEndlessConfig.DefaultDiracBattleConfigId,
                ["default_temp"] = OwEndlessConfig.DisplayHardLevel,
                ["default_group_level"] = OwEndlessConfig.DefaultDiracGroupLevel,
            },
            ["quantum"] = new Dictionary<string, object?>
            {
                ["id"] = qtCfg,
                ["temp"] = qtHard,
                ["fallbackTemp"] = diracHard,
                ["file_id"] = OwTuning.QtBattleConfigId,
                ["file_temp"] = OwTuning.QtHardLevel,
                ["effective_id"] = qtCfg,
                ["effective_temp"] = qtHard,
                ["effective_group_level"] = qtGroup.GroupLevel,
                ["default_id"] = OwEndlessConfig.DefaultQuantumBattleConfigId,
            },
            // 超弦空间：id = 组号列表（site_groups，逗号分隔），temp = dynamic_hard_level 覆盖（0/null = 用存档）
            ["ultra"] = BuildUltraState(),
            ["layers"] = BuildLayers(2, diracCfg),
            ["progress"] = ReadProgress(),
        };
        return Json(payload);
    }

    [HttpGet("/gm/api/endless/configs")]
    public IActionResult GetConfigs([FromQuery] int type = 2)
    {
        if (!IsAllowed()) return Deny();
        if (type != 2 && type != 3) type = 2;

        var list = OwEndlessTables.BattleConfigs
            .Where(r => r.EndlessConfigType == type && r.AreaIDList is { Length: > 0 })
            .OrderBy(r => r.BattleConfigID)
            .Select(r => new Dictionary<string, object?>
            {
                ["id"] = r.BattleConfigID,
                ["area_score_config_id"] = r.AreaScoreConfigID,
                ["map_id"] = r.MapID,
                ["areas"] = r.AreaIDList,
                ["boss_areas"] = r.BossAreaIDList ?? Array.Empty<int>(),
                ["envs"] = r.EnvironmentIDList ?? Array.Empty<int>(),
            })
            .ToList();

        return Json(new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["type"] = type,
            ["count"] = list.Count,
            ["configs"] = list,
        });
    }

    // ---------------------------------------------------------------- 修改配置

    [HttpPost("/gm/api/endless/dirac")]
    public async Task<IActionResult> SetDirac()
    {
        if (!IsAllowed()) return Deny();
        return await ApplyMode("dirac", 2);
    }

    [HttpPost("/gm/api/endless/quantum")]
    public async Task<IActionResult> SetQuantum()
    {
        if (!IsAllowed()) return Deny();
        return await ApplyMode("quantum", 3);
    }

    /// <summary>
    /// 超弦空间调参（参考 7.0 SetUltra）：写 Config/Data/ultra_endless.json。
    ///   id   = 组号列表（site_groups，例如 110 或 110,165；每个组必须能解析出完整 Area1~4 链）
    ///   temp = dynamic_hard_level 覆盖（0 = 不改）
    /// 组号变更时清空全部超弦进度（换盘 = 重来，与迪拉克/量子换配置 ID 一致）。
    /// </summary>
    [HttpPost("/gm/api/endless/ultra")]
    public async Task<IActionResult> SetUltra()
    {
        if (!IsAllowed()) return Deny();
        var body = await ReadBody();
        if (body == null) return Fail("请求体不是合法 JSON");

        if (!TryGetString(body.Value, "id", out string idText))
            return Fail("ID 必须是组号（超弦空间的 site_groups，例如 110；多个用逗号分隔）");
        List<int> groups = ParseGroups(idText);
        if (groups.Count == 0)
            return Fail("ID 必须是组号（超弦空间的 site_groups，例如 110；多个用逗号分隔）");
        if (!TryGetUInt(body.Value, "temp", out uint temp))
            return Fail("temp 必须是数字（0 = 不改温度）");
        if (temp > 1_000_000u)
            return Fail("temp 过大");

        // 校验每个组都能在 UltraEndlessSite 表里解析出完整的四关链（含楼层数据）
        foreach (int g in groups)
        {
            if (!UltraEndlessSites.TryResolveGroup(g, out var chain) || !UltraEndlessSites.Playable(chain))
                return Fail($"超弦组 {g} 在 UltraEndlessSite 表里找不到完整的 Area1/2/3/4 前置链（可用的如 110、165），换个组号试试");
        }

        int[] oldGroups = UltraTuning.EffectiveSiteGroups;
        uint? newTemp = temp > 0u ? temp : UltraTuning.DynamicHardLevel;
        UltraTuning.Save(groups.ToArray(), UltraTuning.ScheduleId, UltraTuning.GroupLevel, newTemp);

        bool groupsChanged = !oldGroups.SequenceEqual(groups);
        int cleared = groupsChanged ? UltraEndlessState.ResetAll() : 0;

        var sites = UltraEndlessSites.Active();
        var sb = new StringBuilder();
        sb.AppendLine($"超弦空间 -> 组 [{string.Join(",", groups)}]，温度 {(temp > 0u ? temp.ToString() : "(未改)")}");
        sb.AppendLine($"已写入 {UltraTuning.FilePath}（只改配置，不切换当前深渊；切换请用「深渊切换」）。");
        sb.AppendLine("客户端退出深渊界面重新进即可看到新配置。");
        sb.AppendLine("生效站点：" + string.Join(" ", sites.Select(s =>
            $"{s.SiteID}({s.SiteNodeName}/{s.SiteName}/stage {s.StageID})")));
        sb.AppendLine($"排期号 {UltraEndlessState.EffectiveScheduleId}（换期请改 ultra_endless.json 的 schedule_id）。");
        if (groupsChanged)
            sb.AppendLine($"组号变更（[{string.Join(",", oldGroups)}] -> [{string.Join(",", groups)}]）：已清空超弦进度（{cleared} 条）");
        else
            sb.AppendLine("组号未变化：进度保留。");
        Log.Info($"[GM] 超弦空间 config -> groups=[{string.Join(",", groups)}] temp={temp} " +
                 $"oldGroups=[{string.Join(",", oldGroups)}] cleared={cleared}");
        return Json(new Dictionary<string, object?> { ["ok"] = true, ["output"] = sb.ToString() });
    }

    private async Task<IActionResult> ApplyMode(string mode, int type)
    {
        var body = await ReadBody();
        if (body == null) return Fail("请求体不是合法 JSON");

        if (!TryGetUInt(body.Value, "id", out uint id) || id == 0u)
            return Fail(type == 2
                ? "ID 必须是数字（迪拉克之海填 OWEndlessBattleConfig 里的 BattleConfigID，例如 52144）"
                : "ID 必须是数字（量子奇点填 type=3 的 BattleConfigID，例如 100033）");
        if (!TryGetUInt(body.Value, "temp", out uint temp))
            return Fail("temp 必须是数字（0 = 不改温度）");
        if (temp > 1_000_000u)
            return Fail("temp 过大");

        string name = type == 2 ? "迪拉克之海" : "量子奇点";
        var cfg = OwEndlessTables.BattleConfigs.FirstOrDefault(r => r.BattleConfigID == (int)id);
        if (cfg == null)
            return Fail($"配置 {id} 不在 OWEndlessBattleConfig 表里，换个 ID 试试");
        if (cfg.EndlessConfigType != type)
            return Fail($"配置 {id} 属于 type={cfg.EndlessConfigType}，不能用在{name}上");

        // 记下切换前的生效配置：配置 ID 变了就清空当前进度（换盘 = 重来）
        var oldGroup = OwEndlessConfig.ResolveGroup(type, OwEndlessConfig.DefaultGroupLevel(type));
        uint oldCfg = OwEndlessConfig.ResolveRequestedBattleConfigId(type,
            OwEndlessConfig.BattleHardLevel(type, (uint)oldGroup.GroupHardLevel));

        string idKey = type == 2 ? "battle_config_id" : "qt_battle_config_id";
        string tempKey = type == 2 ? "hard_level" : "qt_hard_level";

        var file = ReadConfigFile();
        file[idKey] = id;
        if (temp > 0u) file[tempKey] = temp;
        // 上方只负责配置：不在这里改 selected_type（切模式走左侧「深渊切换」/gm/api/endless/select）
        WriteConfigFile(file);

        var newGroup = OwEndlessConfig.ResolveGroup(type, OwEndlessConfig.DefaultGroupLevel(type));
        uint newCfg = OwEndlessConfig.ResolveRequestedBattleConfigId(type,
            OwEndlessConfig.BattleHardLevel(type, (uint)newGroup.GroupHardLevel));
        int cleared = 0;
        if (oldCfg != newCfg) cleared = OwEndlessState.ResetType(type);

        var sb = new StringBuilder();
        sb.AppendLine($"{name} -> 配置 {id}，温度 {(temp > 0u ? temp.ToString() : "(未改)")}");
        sb.AppendLine($"已写入 {OwTuning.FilePath}（只改配置，不切换当前深渊；切换请用「深渊切换」）。");
        sb.AppendLine("客户端退出深渊界面重新进即可看到新配置。");
        sb.AppendLine($"该配置：AreaScoreConfigID={cfg.AreaScoreConfigID} MapID={cfg.MapID} " +
                      $"AreaIDList=[{string.Join(",", cfg.AreaIDList ?? [])}]");
        if (oldCfg != newCfg)
            sb.AppendLine($"配置 ID 变更（{oldCfg} -> {newCfg}）：已清空当前进度（{cleared} 条）");
        else
            sb.AppendLine("配置 ID 未变化：进度保留。");
        Log.Info($"[GM] {name} config -> id={id} temp={temp} oldCfg={oldCfg} newCfg={newCfg} cleared={cleared}");
        return Json(new Dictionary<string, object?> { ["ok"] = true, ["output"] = sb.ToString() });
    }

    [HttpPost("/gm/api/endless/select")]
    public async Task<IActionResult> SelectMode()
    {
        if (!IsAllowed()) return Deny();
        var body = await ReadBody();
        if (body == null || !TryGetString(body.Value, "mode", out string mode))
            return Fail("mode 只支持 dirac / quantum / ultra 或 2 / 3 / 4");

        int type = mode.Trim().ToLowerInvariant() switch
        {
            "dirac" or "2" => 2,
            "quantum" or "3" => 3,
            "ultra" or "4" => 4,
            _ => 0
        };
        if (type == 0) return Fail("mode 只支持 dirac / quantum / ultra 或 2 / 3 / 4");
        OwEndlessConfig.SelectedType = type;
        OwTuning.SaveSelectedType((uint)type);   // 持久化 selected_type，客户端 3433 cur_status 跟随
        string modeName = type == 2 ? "迪拉克之海" : type == 3 ? "量子奇点" : "超弦空间";
        return Json(new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["output"] = $"当前深渊已切到{modeName}（配置号未改动）。\n" +
                         $"已写入 {OwTuning.FilePath} 的 selected_type={type}，客户端收到 3433 后入口模式自动跟随。"
        });
    }

    [HttpPost("/gm/api/endless/reset")]
    public async Task<IActionResult> ResetProgress()
    {
        if (!IsAllowed()) return Deny();
        var body = await ReadBody();
        if (body == null) return Fail("请求体不是合法 JSON");
        if (!TryGetUInt(body.Value, "uid", out uint uid) || uid == 0u)
            return Fail("缺少 uid（例如 100001）");
        if (!TryGetString(body.Value, "mode", out string mode)) mode = "dirac";
        mode = mode.Trim().ToLowerInvariant();
        int type = mode switch
        {
            "dirac" or "2" => 2,
            "quantum" or "3" => 3,
            "ultra" or "4" => 4,
            _ => 0
        };
        if (type == 0) return Fail("mode 只接受 dirac / quantum / ultra（或 2 / 3 / 4）");

        if (type == 4)
        {
            bool ultraRemoved = UltraEndlessState.Reset((int)uid);
            return Json(new Dictionary<string, object?>
            {
                ["ok"] = true,
                ["output"] = $"超弦空间 uid={uid}：{(ultraRemoved ? "已清空" : "本来就没有记录")}\n" +
                             "（同时清理内存与 ultra_endless_state.json，客户端退出对应界面重新进即可。）"
            });
        }

        bool removed = OwEndlessState.Reset((int)uid, type);
        string name = type == 2 ? "迪拉克之海" : "量子奇点";
        return Json(new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["output"] = $"{name} uid={uid}：{(removed ? "已清空" : "本来就没有记录")}\n" +
                         "（同时清理内存与 abyss_state.json，客户端退出对应界面重新进即可。）"
        });
    }

    // ---------------------------------------------------------------- 层结构

    /// <summary>
    /// 迪拉克四层结构：每层有小怪组 + 1 个 BOSS 计分组（BossScoreConfig[layer]）。
    /// 打完 BOSS 时服务端把「本层及以下」所有未完成组一次性标记完成并加分；
    /// 最后一层 BOSS 的额外分（3424 req.extra_score）按组历史最高计入 GroupBonus。
    /// </summary>
    private static object? BuildLayers(int type, uint cfgId)
    {
        try
        {
            var asc = OwEndlessConfig.AreaScoreConfig(type, cfgId);
            if (asc == null) return null;
            var splits = OwEndlessConfig.SplitBattles(type, cfgId);

            var layers = new List<object>();
            int cumulative = 0;
            foreach (int lid in splits.Select(s => s.LayerId).Distinct().OrderBy(x => x))
            {
                var groups = new List<object>();
                int layerScore = 0;
                foreach (var sp in splits.Where(s => s.LayerId == lid))
                {
                    uint rid = OwEndlessConfig.ReportedGroupId(type, cfgId, sp);
                    uint score = OwEndlessConfig.GroupScore(rid);
                    layerScore += (int)score;
                    groups.Add(new Dictionary<string, object?>
                    {
                        ["id"] = rid,
                        ["score"] = score,
                        ["is_boss"] = sp.IsBoss,
                    });
                }
                cumulative += layerScore;
                layers.Add(new Dictionary<string, object?>
                {
                    ["layer"] = lid + 1,
                    ["groups"] = groups,
                    ["layer_score"] = layerScore,
                    ["cumulative"] = cumulative,
                });
            }

            return new Dictionary<string, object?>
            {
                ["battle_config_id"] = cfgId,
                ["area_score_config_id"] = asc.AreaScoreConfigID,
                ["boss_score_config"] = asc.BossScoreConfig ?? Array.Empty<int>(),
                ["layers"] = layers,
                ["total_score"] = cumulative,
            };
        }
        catch (Exception ex)
        {
            return new Dictionary<string, object?> { ["error"] = ex.Message };
        }
    }

    // ---------------------------------------------------------------- 超弦空间状态

    /// <summary>给 7.0 前端回填用的超弦状态：id = 生效组号列表（逗号分隔），temp = dynamic_hard_level 覆盖。</summary>
    private static Dictionary<string, object?> BuildUltraState()
    {
        int[] groups = UltraTuning.EffectiveSiteGroups;
        uint? fileTemp = UltraTuning.DynamicHardLevel;
        uint schedule = UltraEndlessState.EffectiveScheduleId;
        var sites = UltraEndlessSites.Active();

        var siteList = new List<Dictionary<string, object?>>();
        long maxScoreSum = 0;
        foreach (var s in sites)
        {
            int floorCount = 0;
            long maxScore = 0;
            if (GameData.UltraEndlessFloorData.TryGetValue(s.StageID, out var floors))
            {
                floorCount = floors.Count;
                maxScore = floors.Sum(f => (long)Math.Max(0, f.MaxScore));
            }
            maxScoreSum += maxScore;
            siteList.Add(new Dictionary<string, object?>
            {
                ["site_id"] = s.SiteID,
                ["stage_id"] = s.StageID,
                ["node"] = s.SiteNodeName,
                ["name"] = s.SiteName,
                ["buff_id"] = s.BuffID,
                ["floors"] = floorCount,
                ["max_score"] = maxScore,
            });
        }

        return new Dictionary<string, object?>
        {
            ["id"] = string.Join(",", groups),
            ["temp"] = fileTemp ?? 0u,
            ["scheduleId"] = schedule,
            ["schedule_id"] = UltraTuning.ScheduleId,
            ["groupLevel"] = UltraTuning.GroupLevel,
            ["file_groups"] = UltraTuning.SiteGroups ?? Array.Empty<int>(),
            ["file_temp"] = fileTemp,
            ["effective_id"] = string.Join(",", groups),
            ["effective_temp"] = fileTemp ?? 0u,
            ["effective_schedule_id"] = schedule,
            ["default_id"] = string.Join(",", UltraTuning.DefaultSiteGroups),
            ["default_schedule_id"] = UltraTuning.DefaultScheduleId,
            ["sites"] = siteList,
            ["max_score"] = maxScoreSum,
            ["file"] = UltraTuning.FilePath,
        };
    }

    /// <summary>解析 "110,165" 这类组号列表；任一非法片段返回空列表。</summary>
    private static List<int> ParseGroups(string? text)
    {
        var list = new List<int>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        string[] parts = text.Split(new[] { ',', '，', ' ', ';', '；', '|', '/' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string part in parts)
        {
            if (!int.TryParse(part, out int g) || g <= 0) return new List<int>();
            if (!list.Contains(g)) list.Add(g);
        }
        return list;
    }

    // ---------------------------------------------------------------- 进度

    private static object ReadProgress()
    {
        try
        {
            string path = Path.Combine(ConfigManager.Config.Path.DataPath, "abyss_state.json");
            var result = new Dictionary<string, object?>();
            if (System.IO.File.Exists(path))
            {
                using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(path));
                ReadAbyssProgress(doc.RootElement, result);
            }
            ReadUltraProgress(result);
            return result;
        }
        catch (Exception ex)
        {
            return new Dictionary<string, object?> { ["error"] = ex.Message };
        }
    }

    private static void ReadAbyssProgress(JsonElement root, Dictionary<string, object?> result)
    {
        foreach (var uidProp in root.EnumerateObject())
        {
            var perType = new Dictionary<string, object?>();
            foreach (var typeProp in uidProp.Value.EnumerateObject())
            {
                var st = typeProp.Value;
                var entry = new Dictionary<string, object?>
                {
                    ["score"] = UIntOf(st, "Score"),
                    ["max_score"] = UIntOf(st, "MaxScore"),
                    ["cur_group"] = UIntOf(st, "CurGroupId"),
                    ["monster_progress"] = UIntOf(st, "MonsterProgress"),
                    ["split_index"] = UIntOf(st, "SplitIndex"),
                    ["battle_config_id"] = UIntOf(st, "BattleConfigId"),
                    ["group_level"] = UIntOf(st, "GroupLevel"),
                    ["finished_groups"] = UIntArrayOf(st, "FinishedGroups"),
                    ["group_progress"] = DictOf(st, "GroupProgress"),
                    ["group_bonus"] = DictOf(st, "GroupBonus"),
                };
                perType[typeProp.Name] = entry;
                // 兼容 7.0 前端 progress[uid].abyss2 / abyss3 结构
                if (typeProp.Name is "2" or "3")
                {
                    perType["abyss" + typeProp.Name] = new Dictionary<string, object?>
                    {
                        ["score"] = entry["score"],
                        ["finished"] = ((List<uint>)entry["finished_groups"]!).Count,
                        ["curGroup"] = entry["cur_group"],
                        ["splitIndex"] = entry["split_index"],
                    };
                }
            }
            if (result.TryGetValue(uidProp.Name, out var exist) && exist is Dictionary<string, object?> merged)
            {
                foreach (var kv in perType) merged[kv.Key] = kv.Value;
            }
            else
            {
                result[uidProp.Name] = perType;
            }
        }
    }

    /// <summary>读超弦进度（Config/Data/ultra_endless_state.json），合并成 7.0 前端认的 progress[uid].ultra。</summary>
    private static void ReadUltraProgress(Dictionary<string, object?> result)
    {
        string path = Path.Combine(ConfigManager.Config.Path.DataPath, "ultra_endless_state.json");
        if (!System.IO.File.Exists(path)) return;
        using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(path));
        foreach (var uidProp in doc.RootElement.EnumerateObject())
        {
            if (!result.TryGetValue(uidProp.Name, out var exist) || exist is not Dictionary<string, object?> entry)
            {
                entry = new Dictionary<string, object?>();
                result[uidProp.Name] = entry;
            }
            var st = uidProp.Value;
            long total = 0;
            var sites = new Dictionary<string, object?>();
            if (st.ValueKind == JsonValueKind.Object &&
                st.TryGetProperty("Sites", out var sitesEl) && sitesEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var siteEl in sitesEl.EnumerateObject())
                {
                    long siteTotal = 0;
                    var floors = new Dictionary<string, uint>();
                    if (siteEl.Value.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var f in siteEl.Value.EnumerateObject())
                        {
                            uint sc = f.Value.ValueKind == JsonValueKind.Number && f.Value.TryGetUInt32(out uint v) ? v : 0u;
                            floors[f.Name] = sc;
                            siteTotal += sc;
                        }
                    }
                    total += siteTotal;
                    sites[siteEl.Name] = new Dictionary<string, object?>
                    {
                        ["score"] = siteTotal,
                        ["floors"] = floors,
                    };
                }
            }
            entry["ultra"] = new Dictionary<string, object?>
            {
                ["totalScore"] = total,
                ["scheduleId"] = UIntOf(st, "ScheduleId"),
                ["sites"] = sites,
            };
        }
    }

    private static uint UIntOf(JsonElement obj, string name)
    {
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v))
        {
            if (v.ValueKind == JsonValueKind.Number && v.TryGetUInt32(out uint n)) return n;
            if (v.ValueKind == JsonValueKind.String && uint.TryParse(v.GetString(), out n)) return n;
        }
        return 0u;
    }

    private static List<uint> UIntArrayOf(JsonElement obj, string name)
    {
        var list = new List<uint>();
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var arr) &&
            arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in arr.EnumerateArray())
                if (e.ValueKind == JsonValueKind.Number && e.TryGetUInt32(out uint n)) list.Add(n);
        }
        return list;
    }

    private static Dictionary<string, uint> DictOf(JsonElement obj, string name)
    {
        var dict = new Dictionary<string, uint>();
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var o) &&
            o.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in o.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetUInt32(out uint n))
                    dict[p.Name] = n;
        }
        return dict;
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

    private static bool TryGetUInt(JsonElement obj, string name, out uint value)
    {
        value = 0u;
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var v)) return true; // 缺省 = 0
        switch (v.ValueKind)
        {
            case JsonValueKind.Number:
                return v.TryGetUInt32(out value);
            case JsonValueKind.String:
            {
                string s = (v.GetString() ?? "").Trim();
                if (s.Length == 0) { value = 0u; return true; }
                return uint.TryParse(s, out value);
            }
            case JsonValueKind.Null:
                value = 0u;
                return true;
            default:
                return false;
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

    private static JsonObject ReadConfigFile()
    {
        string path = OwTuning.FilePath;
        try
        {
            if (System.IO.File.Exists(path))
            {
                var node = JsonNode.Parse(System.IO.File.ReadAllText(path));
                if (node is JsonObject obj) return obj;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("[GM] read abyss_ow.json failed: " + ex.Message);
        }
        return new JsonObject();
    }

    private static void WriteConfigFile(JsonObject obj)
    {
        string path = OwTuning.FilePath;
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
        System.IO.File.WriteAllText(path, obj.ToJsonString(Pretty), new UTF8Encoding(false));
    }
}
