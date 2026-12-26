using KianaBH.Database;
using KianaBH.Database.Player;
using KianaBH.GameServer.Game.Player;
using KianaBH.Proto;
using KianaBH.Util;
using Newtonsoft.Json;

namespace KianaBH.GameServer.Game.OpenWorld;

/// <summary>
/// 开放世界四张地图（樱色轮回 1 / 天命总部 2 / 后崩坏书 401 / 后崩坏书第二章 601）的 7.0apk 对齐实现。
/// 配置 Config/Data/ow_70.json 由 7.0apk server70 的 ow_quests.json / block7_catalog.json /
/// block9_catalog.json / save70.sqlite3 导出；协议行为对齐 block7_70.py 与 block9_70.py。
/// </summary>
public static class OwOpenWorld70
{
    private static readonly Logger Log = new("OpenWorld70");
    private static Ow70Config? _cfg;

    // 7.0apk block7_70.py::_SHOW_MAPS
    // 8.5 客户端原有用表：只列四张主图 + 现有 301/701/801/1001。
    // 7.0apk 的 111~114/302/303/501/901~903/2001 在 8.5 会触发开放世界活动(AiCyber/4562)加载，
    // 导致 8.5 客户端 NRE，且不属于四张主图范围，故不放入 map_list。
    public static readonly uint[] ShowMaps = { 1, 2, 301, 401, 601, 701, 801, 1001 };

    // 7.0apk block7_70.py::_OW_AUTO_UNLOCK
    private static readonly (uint Skill, uint Need)[] AutoUnlockMap1 =
    {
        (1, 1), (2, 1), (10, 2), (11, 4), (8, 6), (3, 10), (12, 12),
        (7, 14), (4, 16), (13, 18), (5, 20), (14, 23), (6, 26)
    };

    private static readonly (uint Skill, uint Need)[] AutoUnlockMap2 =
    {
        (101, 1), (104, 1), (102, 3), (103, 9)
    };

    // 旧版 8.5 服务端 PacketGetNewOpenworldRsp 里硬编码的科技默认值（樱色轮回 Lv27 / 天命总部 Lv20）。
    // 7.0apk 的 ow_quests.json sakura_tech 只有 Lv1，直接照搬会让客户端显示等级 1，这里保留 8.5 原值。
    private static readonly uint[] LegacyUnlockMap1 =
    {
        1, 2, 10, 11, 8, 3, 12, 7, 4, 13, 5, 14, 6
    };

    private static readonly uint[] LegacyUnlockMap2 =
    {
        101, 104, 301, 102, 302, 304, 305, 307, 308, 309, 103, 303,
        306, 201, 203, 204, 206, 207, 209, 202, 210, 205, 208, 310
    };

    private static void ApplyLegacyTech(OpenWorldMapStateRecord st)
    {
        if (st.MapId == 1)
        {
            st.TechLevel = 27;
            st.TechExp = 17940;
            st.TechSkillPoint = 0;
            st.NextCollectTime = 82800;
            st.UnlockSkillList = LegacyUnlockMap1.ToList();
        }
        else if (st.MapId == 2)
        {
            st.TechLevel = 20;
            st.TechExp = 60500;
            st.TechSkillPoint = 0;
            st.NextCollectTime = 82800;
            st.UnlockSkillList = LegacyUnlockMap2.ToList();
        }
    }

    public class Ow70Config
    {
        [JsonProperty("quests")] public Dictionary<string, List<List<int>>> Quests { get; set; } = new();
        [JsonProperty("cycles")] public Dictionary<string, uint> Cycles { get; set; } = new();
        [JsonProperty("switch_points")] public Dictionary<string, List<string>> SwitchPoints { get; set; } = new();
        [JsonProperty("dlc_avatars")] public List<DlcAvatarDefault> DlcAvatars { get; set; } = new();
        [JsonProperty("dlc_talent_types")] public Dictionary<string, uint> DlcTalentTypes { get; set; } = new();
        [JsonProperty("scdlc_avatars")] public List<ScDlcAvatarDefault> ScDlcAvatars { get; set; } = new();
        [JsonProperty("dlc_tower_schedule")] public TowerSchedule DlcTowerSchedule { get; set; } = new();
        [JsonProperty("scdlc_tower_schedule")] public TowerSchedule ScDlcTowerSchedule { get; set; } = new();
        // 7.0apk block7_catalog.json::ow_story_ids（1337 条，含后崩坏书第二章 201415 等 8.5 OpenWorldStoryData 缺失的剧情）
        [JsonProperty("story_ids")] public List<uint> StoryIds { get; set; } = new();
        // 各图默认出生点与实体解锁状态（mapId -> {spawn_point, entity_states:[[area,entity,state],...]}），
        // 取自 7.0apk save70.sqlite3 的 OpenWorlds 行（601 有 22 个实体，含福斯湾 60132 区域）。
        [JsonProperty("map_defaults")] public Dictionary<string, MapDefaults> MapDefaults { get; set; } = new();
    }

    public class MapDefaults
    {
        [JsonProperty("spawn_point")] public string SpawnPoint { get; set; } = "";
        [JsonProperty("entity_states")] public List<List<uint>> EntityStates { get; set; } = new();
    }

    public class DlcAvatarDefault
    {
        [JsonProperty("avatar_id")] public uint AvatarId { get; set; }
        [JsonProperty("talents")] public List<DlcTalentDefault> Talents { get; set; } = new();
        [JsonProperty("equipped")] public List<uint> Equipped { get; set; } = new();
    }

    public class DlcTalentDefault
    {
        [JsonProperty("talent_id")] public uint TalentId { get; set; }
        [JsonProperty("level")] public uint Level { get; set; }
        [JsonProperty("affix_set_id")] public uint AffixSetId { get; set; }
        [JsonProperty("wait_affix_set_id")] public uint WaitAffixSetId { get; set; }
    }

    public class ScDlcAvatarDefault
    {
        [JsonProperty("avatar_id")] public uint AvatarId { get; set; }
        [JsonProperty("level")] public uint Level { get; set; }
        [JsonProperty("talents")] public List<ScDlcTalentDefault> Talents { get; set; } = new();
        [JsonProperty("equipped")] public List<uint> Equipped { get; set; } = new();
    }

    public class ScDlcTalentDefault
    {
        [JsonProperty("talent_id")] public uint TalentId { get; set; }
        [JsonProperty("talent_level")] public uint TalentLevel { get; set; }
    }

    public class TowerSchedule
    {
        [JsonProperty("id")] public uint Id { get; set; }
        [JsonProperty("max_floor")] public uint MaxFloor { get; set; }
    }

    public static Ow70Config Config
    {
        get
        {
            if (_cfg != null) return _cfg;
            try
            {
                string path = Path.Combine(ConfigManager.Config.Path.DataPath, "ow_70.json");
                _cfg = JsonConvert.DeserializeObject<Ow70Config>(File.ReadAllText(path)) ?? new Ow70Config();
            }
            catch (Exception ex)
            {
                Log.Warn($"[OW70] load ow_70.json failed: {ex.Message}");
                _cfg = new Ow70Config();
            }
            return _cfg;
        }
    }

    #region 普通开放世界状态

    private static void SeedMapDefaults(OpenWorldMapStateRecord st)
    {
        if (!Config.MapDefaults.TryGetValue(st.MapId.ToString(), out var def) || def == null) return;
        bool changed = false;
        if (string.IsNullOrWhiteSpace(st.SpawnPoint) && !string.IsNullOrWhiteSpace(def.SpawnPoint))
        {
            st.SpawnPoint = def.SpawnPoint;
            changed = true;
        }
        st.EntityStates ??= [];
        if (st.EntityStates.Count == 0 && def.EntityStates.Count > 0)
        {
            foreach (var row in def.EntityStates)
            {
                if (row == null || row.Count < 3) continue;
                st.EntityStates.Add(new OpenWorldEntityStateRecord { AreaId = row[0], EntityId = row[1], EntityState = row[2] });
            }
            changed = true;
        }
        if (changed) Log.Info($"[OW70] SeedMapDefaults mapId={st.MapId} spawn={st.SpawnPoint} ents={st.EntityStates.Count}");
    }

    public static OpenWorldMapStateRecord GetState(PlayerData data, uint mapId, bool persistDefaults = true)
    {
        data.OpenWorldStateList ??= [];
        var st = data.OpenWorldStateList.FirstOrDefault(x => x.MapId == mapId);
        if (st != null)
        {
            // 迁移：四图补全首版按 7.0apk 默认把 map1/2 科技写成 Lv1，已落库的记录回填为 8.5 原值 Lv27/Lv20
            if ((mapId == 1 || mapId == 2) && st.TechLevel <= 1 && st.TechExp == 0)
                ApplyLegacyTech(st);
            SeedMapDefaults(st);
            return st;
        }
        uint cyc = Config.Cycles.TryGetValue(mapId.ToString(), out var c) ? c : 1u;
        st = new OpenWorldMapStateRecord
        {
            MapId = mapId,
            Cycle = cyc,
            HasTakeFinishRewardCycle = cyc,
            SpawnPoint = ""
        };
        if (mapId == 1 || mapId == 2)
            ApplyLegacyTech(st);
        SeedMapDefaults(st);
        if (persistDefaults) data.OpenWorldStateList.Add(st);
        return st;
    }

    public static void TechMerge(OpenWorldMapStateRecord st)
    {
        st.UnlockSkillList ??= [];
        var table = st.MapId == 1 ? AutoUnlockMap1 : st.MapId == 2 ? AutoUnlockMap2 : Array.Empty<(uint, uint)>();
        if (table.Length == 0) return;
        var have = new HashSet<uint>(st.UnlockSkillList);
        foreach (var (skill, need) in table)
        {
            if (st.TechLevel >= need && have.Add(skill)) st.UnlockSkillList.Add(skill);
        }
    }

    /// <summary>GetOpenworldStoryRsp.finish_story_id_list：8.5 OpenWorldStoryData（1114）∪ 7.0apk ow_story_ids（1337）。</summary>
    public static List<uint> AllStoryIds()
    {
        var set = new HashSet<uint>(OwOpenWorld.AllStoryIds);
        foreach (var id in Config.StoryIds)
            if (id != 0) set.Add(id);
        return set.OrderBy(x => x).ToList();
    }

    public static OpenworldTechData BuildTech(OpenWorldMapStateRecord st)
    {
        TechMerge(st);
        var tech = new OpenworldTechData
        {
            MapId = st.MapId,
            Level = st.TechLevel,
            Exp = st.TechExp,
            SkillPoint = st.TechSkillPoint,
            NextCollectTime = (uint)Math.Max(0, st.NextCollectTime)
        };
        tech.UnlockSkillList.AddRange(st.UnlockSkillList.Distinct());
        return tech;
    }

    /// <summary>7.0apk block7_70.py::_ow_quest_list 的 C# 等价实现（按 mapId 固定种子确定性抽 5 条）。</summary>
    public static List<OpenworldQuest> QuestList(uint mapId, int n = 5)
    {
        var result = new List<OpenworldQuest>();
        if (!Config.Quests.TryGetValue(mapId.ToString(), out var items) || items == null || items.Count == 0)
            return result;

        var pool = new List<(int Id, int Rarity)>();
        foreach (var pair in items)
        {
            if (pair == null || pair.Count < 2) continue;
            pool.Add((pair[0], pair[1]));
        }
        if (pool.Count == 0) return result;

        var rnd = new Random(unchecked((int)(mapId * 2654435761u) ^ 0x5A17));
        int take = Math.Min(n, pool.Count);
        for (int i = 0; i < take; i++)
        {
            int total = 0;
            foreach (var p in pool) total += Math.Max(1, 16 - p.Rarity);
            int x = rnd.Next(Math.Max(1, total));
            int acc = 0, pick = pool.Count - 1;
            for (int j = 0; j < pool.Count; j++)
            {
                acc += Math.Max(1, 16 - pool[j].Rarity);
                if (x < acc) { pick = j; break; }
            }
            var chosen = pool[pick];
            pool.RemoveAt(pick);
            result.Add(new OpenworldQuest
            {
                Id = (uint)chosen.Id,
                Status = OpenworldQuestStatus.OpenworldQuestDoing,
                Position = (uint)(i + 1),
                Progress = 0,
                RarityRewardId = 0
            });
        }
        return result;
    }

    /// <summary>7.0apk block7_70.py::_ow_spawn_point：存档出生点 + 配置切换点按目标 areaId 去重。</summary>
    public static string SpawnPoint(uint mapId, string savedSpawn)
    {
        var outList = new List<string>();
        var seenAreas = new HashSet<uint>();
        var groups = new List<string> { savedSpawn ?? "" };
        if (Config.SwitchPoints.TryGetValue(mapId.ToString(), out var extra) && extra != null)
            groups.AddRange(extra);

        foreach (var group in groups)
        {
            if (string.IsNullOrWhiteSpace(group)) continue;
            foreach (var raw in group.Split(','))
            {
                var point = raw.Trim();
                if (point.Length == 0) continue;
                int idx = point.IndexOf(':');
                if (idx <= 0 || idx >= point.Length - 1) continue;
                string left = point[..idx].Trim();
                string right = point[(idx + 1)..].Trim();
                string name, areaText;
                if (uint.TryParse(left, out _) && !uint.TryParse(right, out _))
                {
                    areaText = left; name = right;
                }
                else
                {
                    name = left; areaText = right;
                }
                if (name.Length == 0 || !uint.TryParse(areaText, out var areaId)) continue;
                if (seenAreas.Add(areaId)) outList.Add($"{name}:{areaId}");
            }
        }
        return string.Join(",", outList);
    }

    public static GetNewOpenworldRsp BuildNewOpenworldRsp(PlayerInstance player, OpenworldDataType dtype)
    {
        var data = player.Data;
        data.OpenWorldStateList ??= [];
        uint now = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var rsp = new GetNewOpenworldRsp
        {
            Retcode = GetNewOpenworldRsp.Types.Retcode.Succ,
            DataType = dtype,
            NextRefreshTime = now + 604800,
            CloseTime = now + 604800,
            GlobalRandomSeed = now & 0x7FFFFFFF,
            QuestLevel = 30,
            QuestStar = 141,
            MaxQuestLevel = 30,
            QuestThemeIndex = 8679
        };

        var mapIds = new SortedSet<uint>(ShowMaps);
        foreach (uint mid in mapIds)
        {
            var st = GetState(data, mid);
            rsp.MapList.Add(new OpenworldMapBriefData
            {
                MapId = mid,
                Status = (uint)OpenworldMapStatus.AutoActivate,
                Cycle = st.Cycle,
                QuestLevel = 30,
                HasTakeFinishRewardCycle = st.Cycle,
                IsOnceUnlocked = true
            });
        }
        foreach (uint mid in ShowMaps)
        {
            rsp.Tech.Add(BuildTech(GetState(data, mid)));
        }
        Log.Info($"[OW70] GetNewOpenworld dataType={dtype} maps={rsp.MapList.Count} tech={rsp.Tech.Count}");
        return rsp;
    }

    public static GetOpenworldMapRsp BuildMapRsp(PlayerInstance player, uint mapId)
    {
        var data = player.Data;
        var st = GetState(data, mapId);
        uint now = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        uint cyc = st.Cycle;
        var rsp = new GetOpenworldMapRsp
        {
            Retcode = GetOpenworldMapRsp.Types.Retcode.Succ,
            MapId = mapId,
            Cycle = cyc,
            EventRandomSeed = now & 0x7FFFFFFF,
            SpawnPoint = SpawnPoint(mapId, st.SpawnPoint),
            Status = (uint)OpenworldMapStatus.AutoActivate,
            HasTakeFinishRewardCycle = cyc,
            QuestData = new OpenworldQuestData
            {
                Level = 30,
                Star = 141,
                IsOpen = true,
                MaxQuestLevel = 30,
                IsCanAbandon = true
            },
            TechData = BuildTech(st),
            ActivityData = new OpenworldActivity { ActivityId = 0 },
            BossHunt = new OpenworldBossHunt { MapId = mapId }
        };
        rsp.QuestData.QuestList.AddRange(QuestList(mapId));
        foreach (var grp in st.EntityStates.GroupBy(x => x.AreaId).OrderBy(g => g.Key))
        {
            var area = new OpenworldAreaEntityState { AreaId = grp.Key };
            foreach (var ent in grp.OrderBy(x => x.EntityId))
                area.EntityStateList.Add(new OpenworldEntityState { EntityId = ent.EntityId, EntityState = ent.EntityState });
            rsp.AreaEntityStateList.Add(area);
        }
        foreach (var info in st.AreaInfos.OrderBy(x => x.AreaId))
        {
            var ai = new OpenworldAreaInfo { AreaId = info.AreaId };
            ai.InfoList.AddRange(info.InfoList ?? []);
            rsp.AreaInfoList.Add(ai);
        }
        rsp.FinishOnceEventList.AddRange(st.FinishOnceEventList ?? []);
        Log.Info($"[OW70] GetOpenworldMap mapId={mapId} cycle={cyc} spawn={rsp.SpawnPoint.Length}ch quest={rsp.QuestData.QuestList.Count} techLv={st.TechLevel}");
        return rsp;
    }

    public static void Save(PlayerInstance player)
    {
        DatabaseHelper.MarkDirty(player.Uid);
    }

    #endregion

    #region 后崩坏书（APHO1 / DLC）

    public static DlcStateRecord GetDlcState(PlayerData data)
    {
        data.DlcState ??= new DlcStateRecord();
        var st = data.DlcState;
        st.Avatars ??= [];
        foreach (var def in Config.DlcAvatars)
        {
            var rec = st.Avatars.FirstOrDefault(x => x.AvatarId == def.AvatarId);
            if (rec == null)
            {
                rec = BuildDlcAvatarState(def);
                st.Avatars.Add(rec);
            }
            else
            {
                rec.Talents ??= [];
                if (rec.Talents.Count == 0 && def.Talents.Count > 0)
                {
                    rec.Talents = def.Talents.Select(t => new DlcTalentStateRecord
                    {
                        TalentId = t.TalentId, Level = t.Level,
                        AffixSetId = t.AffixSetId, WaitAffixSetId = t.WaitAffixSetId
                    }).ToList();
                }
                rec.Equipped ??= [];
                if (rec.Equipped.Count == 0 && def.Equipped.Count > 0)
                    rec.Equipped = def.Equipped.ToList();
            }
        }
        return st;
    }

    private static DlcAvatarStateRecord BuildDlcAvatarState(DlcAvatarDefault def) => new()
    {
        AvatarId = def.AvatarId,
        Talents = def.Talents.Select(t => new DlcTalentStateRecord
        {
            TalentId = t.TalentId,
            Level = t.Level == 0 ? 1 : t.Level,
            AffixSetId = t.AffixSetId,
            WaitAffixSetId = t.WaitAffixSetId
        }).ToList(),
        Equipped = def.Equipped.ToList()
    };

    public static GetDLCRsp BuildDlcRsp(PlayerInstance player)
    {
        GetDlcState(player.Data);
        return new GetDLCRsp
        {
            Retcode = GetDLCRsp.Types.Retcode.Succ,
            Name = player.Data.Name ?? "",
            Level = 30,
            Exp = 0,
            HasTakeRewardLevel = 30
        };
    }

    public static GetDLCAvatarRsp BuildDlcAvatarRsp(PlayerInstance player)
    {
        var st = GetDlcState(player.Data);
        var rsp = new GetDLCAvatarRsp { Retcode = GetDLCAvatarRsp.Types.Retcode.Succ };
        foreach (var def in Config.DlcAvatars)
        {
            var rec = st.Avatars.FirstOrDefault(x => x.AvatarId == def.AvatarId);
            if (rec == null) continue;
            var av = new DLCAvatar { AvatarId = rec.AvatarId };
            foreach (var t in rec.Talents)
            {
                av.TalentList.Add(new DLCAvatarTalent
                {
                    TalentId = t.TalentId,
                    Level = t.Level,
                    AffixSetId = t.AffixSetId,
                    WaitSelectAffixSetId = t.WaitAffixSetId
                });
            }
            av.EquipTalentList.AddRange(rec.Equipped);
            rsp.AvatarList.Add(av);
        }
        return rsp;
    }

    public static uint DlcTalentType(uint talentId)
        => Config.DlcTalentTypes.TryGetValue(talentId.ToString(), out var t) ? t : 0u;

    public static bool DlcSwitchTalent(PlayerData data, uint avatarId, uint talentId)
    {
        var st = GetDlcState(data);
        var av = st.Avatars.FirstOrDefault(x => x.AvatarId == avatarId);
        if (av == null) return false;
        if (av.Talents.All(t => t.TalentId != talentId)) return false;
        uint type = DlcTalentType(talentId);
        if (type is 2 or 3)
        {
            av.Equipped.RemoveAll(id => DlcTalentType(id) == type);
            av.Equipped.Add(talentId);
        }
        else if (!av.Equipped.Contains(talentId))
        {
            av.Equipped.Add(talentId);
        }
        return true;
    }

    #endregion

    #region 后崩坏书第二章（ScDLC / DLC2）

    public static ScDlcStateRecord GetScDlcState(PlayerData data)
    {
        data.ScDlcState ??= new ScDlcStateRecord();
        var st = data.ScDlcState;
        st.Suites ??= [];
        if (st.Suites.Count == 0)
        {
            for (uint i = 1; i <= 4; i++)
                st.Suites.Add(new ScDlcSuiteRecord { SuiteId = i, SuiteName = $"方案{i}" });
        }
        if (st.ActiveSuiteId == 0) st.ActiveSuiteId = 1;
        st.ActiveAbilityGroups ??= [];
        st.ActiveAbilityGroups = st.ActiveAbilityGroups.Where(g => g is >= 1 and <= 4).Distinct().Take(2).ToList();
        if (st.ActiveAbilityGroups.Count == 0) st.ActiveAbilityGroups.Add(1);
        st.Avatars ??= [];
        foreach (var def in Config.ScDlcAvatars)
        {
            var rec = st.Avatars.FirstOrDefault(x => x.AvatarId == def.AvatarId);
            if (rec == null)
            {
                rec = new ScDlcAvatarStateRecord
                {
                    AvatarId = def.AvatarId,
                    Level = def.Level == 0 ? 90 : def.Level,
                    Talents = def.Talents.Select(t => new ScDlcTalentStateRecord
                    {
                        TalentId = t.TalentId,
                        TalentLevel = t.TalentLevel == 0 ? 1 : t.TalentLevel
                    }).ToList(),
                    Equipped = def.Equipped.ToList()
                };
                st.Avatars.Add(rec);
            }
            else
            {
                rec.Talents ??= [];
                if (rec.Talents.Count == 0 && def.Talents.Count > 0)
                    rec.Talents = def.Talents.Select(t => new ScDlcTalentStateRecord
                    {
                        TalentId = t.TalentId,
                        TalentLevel = t.TalentLevel == 0 ? 1 : t.TalentLevel
                    }).ToList();
                rec.Equipped ??= [];
                if (rec.Equipped.Count == 0 && def.Equipped.Count > 0)
                    rec.Equipped = def.Equipped.ToList();
                if (rec.Level == 0) rec.Level = def.Level == 0 ? 90 : def.Level;
            }
        }
        return st;
    }

    /// <summary>后崩坏书第二章 6 名可用角色（9011~9061），供 GetOpenworldStageRsp.avatar_list 使用。</summary>
    public static List<uint> ScDlcAvatarIds()
    {
        var ids = Config.ScDlcAvatars.Select(a => a.AvatarId).Where(id => id != 0).Distinct().ToList();
        if (ids.Count == 0) ids.AddRange(new uint[] { 9011, 9021, 9031, 9041, 9051, 9061 });
        return ids;
    }

    public static GetScDLCRsp BuildScDlcRsp(PlayerInstance player)
    {
        var st = GetScDlcState(player.Data);
        var rsp = new GetScDLCRsp
        {
            Retcode = GetScDLCRsp.Types.Retcode.Succ,
            Fever = new ScDLCFever
            {
                Level = 30,
                Exp = 0,
                FeverSlotNum = 20,
                HasTakeRewardLevel = 30,
                ActiveSuiteId = st.ActiveSuiteId
            },
            DailyQuestData = new ScDLCDailyQuestData(),
            Name = player.Data.Name ?? "",
            MaxChallengeRewardTakeProgress = 0,
            MaxActiveFeverAbilityGroupNum = 2
        };
        foreach (var suite in st.Suites.OrderBy(x => x.SuiteId))
        {
            var s = new FeverSkillSuite { SuiteId = suite.SuiteId, SuiteName = suite.SuiteName ?? "" };
            s.SkillChipIdList.AddRange(suite.SkillChipIdList ?? []);
            rsp.Fever.SkillSuiteList.Add(s);
        }
        foreach (var def in Config.ScDlcAvatars)
        {
            var rec = st.Avatars.FirstOrDefault(x => x.AvatarId == def.AvatarId);
            if (rec == null) continue;
            var av = new ScDLCAvatar { AvatarId = rec.AvatarId, Level = rec.Level };
            foreach (var t in rec.Talents)
                av.TalentList.Add(new ScDLCTalent { TalentId = t.TalentId, TalentLevel = t.TalentLevel });
            av.EquipTalentList.AddRange(rec.Equipped);
            rsp.AvatarList.Add(av);
        }
        rsp.ActiveFeverAbilityGroupIdList.AddRange(st.ActiveAbilityGroups.Where(g => g is >= 1 and <= 4).Distinct().Take(2));
        if (rsp.ActiveFeverAbilityGroupIdList.Count == 0) rsp.ActiveFeverAbilityGroupIdList.Add(1);
        return rsp;
    }

    #endregion
}
