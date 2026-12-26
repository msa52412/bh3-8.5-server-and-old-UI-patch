using KianaBH.GameServer.Game.Player;
using KianaBH.Proto;
using Newtonsoft.Json.Linq;

namespace KianaBH.GameServer.Game.GodWar;

/// <summary>一条待推送包（CmdId + JSON 字段），由 GodWarProto 转成 proto 后发送。</summary>
public readonly record struct GodWarPacket(int CmdId, JObject Fields);

/// <summary>乐土事件通知条目：(event_id, event_type, params, source_type)。</summary>
public readonly record struct GodWarEv(int Event, int Kind, List<int> Params, int Source);

/// <summary>7.0apk godwar70.py::_Realm 的 C# 移植 + 关卡开始/结束/材料叠加。</summary>
public partial class GodWar70Realm
{
    public readonly PlayerInstance Player;
    public readonly JObject Data;
    public readonly JObject Req;
    public readonly long Now;
    public readonly int TaleId;
    public JObject? Run;
    public readonly List<GodWarPacket> Pre = new();
    public readonly List<GodWarPacket> Post = new();
    public readonly HashSet<string> PendingEntries = new();
    public readonly HashSet<string> ClearEntries = new();

    private static readonly HashSet<string> EnteredOnce = new();
    private static readonly object Gate = new();

    public GodWar70Realm(PlayerInstance player, JObject data, JObject req, long now)
    {
        Player = player;
        Data = data;
        Req = req;
        Now = now;
        TaleId = req.I("tale_id") != 0 ? req.I("tale_id") : (data.I("current_tale") != 0 ? data.I("current_tale") : 1);
        Run = data.JO("runs")?.JO(TaleId.ToString());
    }

    public static string EntryKey(int uid, int taleId, int floor) => $"{uid}:{taleId}:{floor}";

    private int Chapter => Data.I("chapter", 1);
    private int Lobby => GodWar70.LobbieMap.TryGetValue(Chapter, out var l) ? l : 2;

    private JObject Materials
    {
        get
        {
            var m = Data.EO("materials");
            foreach (var p in GodWar70.InitialMaterials.Properties())
                if (m[p.Name] == null) m[p.Name] = p.Value.AsI();
            return m;
        }
    }

    private HashSet<int> OwnedAvatars() => GodWar70.OwnedAvatars(Player);

    private JObject Role(int roleId)
    {
        var roles = Data.JO("roles");
        if (roles?[roleId.ToString()] is JObject existing) return existing;
        return new JObject
        {
            ["role_id"] = roleId, ["level"] = 1, ["exp"] = 0, ["reward_has_take_level"] = 1,
            ["reward_has_take_story_list"] = new JArray()
        };
    }

    private JObject RoleInfo()
    {
        var main = GodWar70.AvatarRoles.Keys.OrderBy(x => x).ToList();
        var roleIds = Enumerable.Range(1, 26).Concat(GodWar70.AvatarRoles.Values.Distinct().OrderBy(x => x)).ToList();
        var list = new JArray();
        foreach (int rid in roleIds) list.Add(Role(rid));
        return new JObject
        {
            ["role_relation_list"] = list,
            ["avatar_exp_up"] = new JObject
            {
                ["begin_time"] = 0, ["end_time"] = GodWar70.EndTime, ["schedule_id"] = 6,
                ["avatar_id_list"] = new JArray(), ["up_ratio"] = 0
            },
            ["main_avatar_id_list"] = GJ.JArr(main),
            ["support_avatar_id_list"] = GJ.JArr(GodWar70.SupportAvatars)
        };
    }

    private static int WireHp(int basisPoints) => Math.Max(0, Math.Min(100, (basisPoints + 99) / 100));

    private static JArray WireAvatars(JArray avatars)
    {
        var res = new JArray();
        foreach (var t in avatars)
        {
            var c = t.O().DeepClone().O();
            if (c["hp_percent"] != null) c["hp_percent"] = WireHp(c.I("hp_percent"));
            res.Add(c);
        }
        return res;
    }

    public JObject Tale(int taleId)
    {
        var row = GodWar70.Tales[taleId];
        var run = Data.JO("runs")?.JO(taleId.ToString());
        int avatarSchedule = GodWar70.AvatarSchedules.TryGetValue(taleId, out var s) ? s : 0;
        if (run != null)
            avatarSchedule = run.I("avatar_schedule_id", avatarSchedule);
        else if (taleId == 30 && GodWar70.Weekly.HasValues)
            avatarSchedule = GodWar70.WeeklySchedule(Now, Data).I("id");

        var tale = new JObject
        {
            ["tale_id"] = taleId,
            ["schedule_id"] = row.I("schedule_id"),
            ["begin_time"] = Math.Min(row.I("begin_time") != 0 ? row.I("begin_time") : GodWar70.BeginTime, (int)Now),
            ["end_time"] = GodWar70.EndTime,
            ["cur_site_id"] = 0,
            ["avatar_schedule_id"] = avatarSchedule,
            ["is_locked"] = false,
            ["site_list"] = new JArray(),
            ["buff_list"] = new JArray(),
            ["overall_list"] = new JArray(),
            ["challenge"] = new JObject
            {
                ["is_challenge_fail"] = false, ["step_level"] = 0, ["challenge_score"] = 0,
                ["support_avatar_id_list"] = new JArray(), ["punish_buff_id_list"] = new JArray(),
                ["boon_buff_id_list"] = new JArray()
            },
            ["challenge_history_list"] = new JArray()
        };
        var hist = Data.JO("history")?.JO(taleId.ToString());
        if (hist != null)
            foreach (var p in hist.Properties()) tale["challenge_history_list"]!.A().Add(p.Value.DeepClone());

        if (run != null)
        {
            int floor = run.I("floor");
            bool challengeFail = run.JO("challenge")?.B("is_challenge_fail") ?? false;
            bool finalWin = (run.B("finished") || (floor >= GodWar70.RoomCount(taleId, run) && run.B("stage_cleared"))) && !challengeFail;
            var overalls = new List<(int, int)>
            {
                (100, taleId == 30 && floor > 1 ? 0 : floor),
                (101, GodWar70.CurrentSuit(run)),
                (103, 1),
                (200, run.I("coin"))
            };
            bool weekly = GodWar70.IsWeekly(run);
            if (weekly)
            {
                int stepLevel = run.JO("challenge")?.I("step_level") ?? 0;
                int code = 4000 + (stepLevel - 1) * 100 + (floor == 16 ? 15 : floor);
                bool codeOk = GodWar70.Weekly.JA("hard_level_ids")!.Any(x => x.AsI() == code);
                overalls[0] = (100, codeOk ? code : 1);
                overalls.Add((102, run.B("elite_timed_out") ? 1 : 0));
                if (run.I("selected_boss") != 0) overalls.Add((611, run.I("selected_boss")));
            }
            if (finalWin) { overalls.Add((400, 2)); overalls.Add((401, 1)); overalls.Add((426, 1)); }
            var coreKeys = overalls.Select(x => x.Item1).ToHashSet();
            var combat = run.JO("combat_overalls");
            if (combat != null)
                foreach (var p in combat.Properties().OrderBy(p => int.Parse(p.Name)))
                {
                    int oid = int.Parse(p.Name);
                    if (GodWar70.CombatOverallWhitelist.Contains(oid) && !coreKeys.Contains(oid))
                        overalls.Add((oid, p.Value.AsI()));
                }

            var route = GodWar70.RouteRows(taleId, run);
            var sites = new JArray();
            int idx = 0;
            foreach (var r in route)
            {
                idx++;
                if (idx > floor && !weekly) continue;
                int status = (idx < floor || (finalWin && idx == floor)) ? 4 : (idx == floor ? 3 : 0);
                sites.Add(new JObject { ["site_id"] = r[0], ["site_status"] = status });
            }
            var challenge = (run.JO("challenge") ?? new JObject()).DeepClone().O();
            challenge["avatar_list"] = WireAvatars(challenge.JA("avatar_list") ?? new JArray());
            var overallArr = new JArray();
            foreach (var (k, v) in overalls) overallArr.Add(new JObject { ["overall_id"] = k, ["overall_val"] = v });

            tale["cur_site_id"] = GodWar70.Room(run, taleId)[0];
            tale["site_list"] = sites;
            tale["challenge"] = challenge;
            tale["buff_list"] = GodWar70.BuffRows(run);
            tale["overall_list"] = overallArr;
        }
        return tale;
    }

    private void SyncTale() => Post.Add(new GodWarPacket(CmdIds.SyncGodWarTaleNotify, new JObject { ["tale"] = Tale(TaleId) }));

    public void Notify(List<GodWarEv> events, int triggerType = 0, List<int>? triggerParams = null, bool beforeResponse = false)
    {
        if (events.Count == 0) return;
        var list = new JArray();
        foreach (var ev in events)
        {
            var item = new JObject
            {
                ["event_id"] = ev.Event, ["event_type"] = ev.Kind, ["event_settle_status"] = 0,
                ["event_param_list"] = GJ.JArr(ev.Params), ["source_event_id"] = ev.Event, ["source_type"] = ev.Source
            };
            if (ev.Kind == 4 && ev.Params.Count > 0)
            {
                var suits = ev.Params.Where(b => GodWar70.BuffRowMap.ContainsKey(b)).Select(b => GodWar70.BuffRow(b).I("suit")).Distinct().ToList();
                int suit = suits.Count == 1 ? suits[0] : 0;
                int poolId = GodWar70.SuitPoolId.TryGetValue(suit, out var pid) ? pid : 109;
                item["event_param_list"] = GJ.JArr(new[] { poolId, ev.Params.Count });
                bool core = Run != null && Run.I("core_suit") != 0;
                int roll = Run?.I("buff_roll") ?? 0;
                item["extra_param_list"] = GJ.JArr(core ? new[] { 0, 0 } : new[] { Math.Min(roll, GodWar70.RefreshLimit), GodWar70.RefreshLimit });
                var pm = new JArray();
                foreach (int buff in ev.Params)
                    pm.Add(new JObject { ["key"] = buff, ["value"] = GodWar70.AcquisitionLevel(Run ?? new JObject(), buff) });
                item["event_param_map_list"] = pm;
            }
            list.Add(item);
        }
        var fields = new JObject
        {
            ["god_war_id"] = GodWar70.GodWarId, ["tale_id"] = TaleId, ["event_list"] = list,
            ["trigger_type"] = triggerType, ["trigger_param_list"] = GJ.JArr(triggerParams ?? new List<int>())
        };
        (beforeResponse ? Pre : Post).Add(new GodWarPacket(CmdIds.GodWarEventNotify, fields));
    }

    private void MaterialUpdate(IEnumerable<int> itemIds)
    {
        var mats = Materials;
        var list = new JArray();
        foreach (int id in itemIds)
            list.Add(new JObject { ["id"] = id, ["num"] = mats.I(id.ToString()) });
        Post.Add(new GodWarPacket(CmdIds.GetEquipmentDataRsp, new JObject
        {
            ["retcode"] = 0, ["is_all"] = false, ["material_list"] = list
        }));
    }

    private JObject RealmSnapshot()
    {
        var talents = Data.JO("talents") ?? new JObject();
        var talentList = new JArray();
        foreach (int tid in GodWar70.TalentCosts.Keys.OrderBy(x => x))
            talentList.Add(new JObject { ["talent_id"] = tid, ["talent_level"] = talents.I(tid.ToString()) });

        var taleList = new JArray();
        foreach (int tid in GodWar70.TalesList.Select(x => x.I("tale_id"))) taleList.Add(Tale(tid));

        var chapterList = new JArray();
        foreach (int ch in GodWar70.LobbieMap.Keys.OrderBy(x => x))
            chapterList.Add(new JObject { ["chapter_id"] = ch, ["is_locked"] = false });

        return new JObject
        {
            ["god_war_list"] = new JArray
            {
                new JObject
                {
                    ["god_war_id"] = GodWar70.GodWarId,
                    ["begin_time"] = Math.Min(GodWar70.BeginTime, (int)Now),
                    ["end_time"] = GodWar70.EndTime,
                    ["max_support_point"] = GodWar70.MaxSupportPoint,
                    ["lobby_id"] = Lobby,
                    ["cur_chapter_id"] = Chapter,
                    ["chapter_list"] = chapterList,
                    ["tale_list"] = taleList,
                    ["talent_list"] = talentList,
                    ["role_info"] = RoleInfo()
                }
            }
        };
    }

    private List<GodWarPacket> ReturnLobbyPushes() => new()
    {
        new GodWarPacket(CmdIds.GetGodWarRsp, new JObject { ["retcode"] = 0, ["god_war_list"] = RealmSnapshot()["god_war_list"] }),
        new GodWarPacket(CmdIds.GetGodWarRoleRsp, new JObject { ["retcode"] = 0, ["god_war_id"] = GodWar70.GodWarId, ["role_info"] = RoleInfo() })
    };

    // ============================================================ 请求处理（对应 7.0apk _Realm 方法）

    public JObject GetRealm()
    {
        MaterialUpdate(Materials.Properties().Select(p => int.Parse(p.Name)).ToList());
        return RealmSnapshot();
    }

    public JObject GetRole() => new() { ["role_info"] = RoleInfo() };

    public JObject GetLobby()
    {
        int lobby = Req.I("lobby_id") != 0 ? Req.I("lobby_id") : Lobby;
        int lobbyKey = lobby == 1 ? 2 : lobby;
        if (!GodWar70.LobbyProps.TryGetValue(lobbyKey, out var props)) return new JObject { ["retcode"] = 2, ["lobby_id"] = lobby };
        var finished = (Data.JO("actions")?.JA(lobbyKey.ToString()) ?? new JArray()).Select(x => x.AsI()).ToHashSet();
        var npcOrder = new List<int>();
        var npcActions = new Dictionary<int, JArray>();
        foreach (var pair in props)
        {
            int npc = pair[0], action = pair[1];
            if (npc < 1000) continue; // 场景道具不算 NPC
            if (!npcActions.ContainsKey(npc)) { npcActions[npc] = new JArray(); npcOrder.Add(npc); }
            if (!finished.Contains(action)) npcActions[npc].Add(action);
        }
        var list = new JArray();
        foreach (int npc in npcOrder)
        {
            var acts = npcActions[npc];
            if (acts.Count > 0) list.Add(new JObject { ["npc_id"] = npc, ["action_list"] = acts });
        }
        return new JObject { ["lobby_id"] = lobby, ["npc_list"] = list };
    }

    public JObject FinishLobbyAction()
    {
        int lobby = Req.I("lobby_id") != 0 ? Req.I("lobby_id") : Lobby;
        int lobbyKey = lobby == 1 ? 2 : lobby;
        int action = Req.I("action_id");
        if (!GodWar70.LobbyProps.TryGetValue(lobbyKey, out var props) || !props.Any(p => p[1] == action))
            return new JObject { ["retcode"] = 1, ["lobby_id"] = lobby };
        var actions = Data.EO("actions");
        var arr = actions.EA(lobbyKey.ToString());
        if (!arr.Select(x => x.AsI()).Contains(action)) arr.Add(action);
        return new JObject { ["lobby_id"] = lobby };
    }

    public JObject SwitchChapter()
    {
        int chapter = Req.I("chapter_id");
        if (!GodWar70.LobbieMap.ContainsKey(chapter)) return new JObject { ["retcode"] = 1 };
        Data["chapter"] = chapter;
        return new JObject();
    }

    public JObject SkipStoryNode()
    {
        int node = Req.I("node_id");
        if (!GodWar70.StoryNodes.Contains(node)) return new JObject { ["retcode"] = 1 };
        var skipped = Data.EA("skipped_nodes");
        if (!skipped.Select(x => x.AsI()).Contains(node)) skipped.Add(node);
        return new JObject();
    }

    public JObject RefreshTicket()
    {
        long week = (Now - 4 * 86400 + 4 * 3600) / (7 * 86400);
        int add = 0;
        string key = GodWar70.TicketMaterial.ToString();
        var mats = Materials;
        if (Data.L("ticket_week", long.MinValue) != week)
        {
            Data["ticket_week"] = week;
            int cur = mats.I(key);
            add = Math.Max(0, 1 - cur);
            mats[key] = cur + add;
        }
        MaterialUpdate(new[] { GodWar70.TicketMaterial });
        return new JObject
        {
            ["ticket_refresh_list"] = new JArray
            {
                new JObject { ["ticket_id"] = GodWar70.TicketId, ["material_id"] = GodWar70.TicketMaterial, ["add_num"] = add }
            }
        };
    }

    private JObject Selection(JObject current)
    {
        return new JObject
        {
            ["support_avatar_id_list"] = GJ.JArr(GodWar70.Ids(Req["support_avatar_id_list"])),
            ["extra_item_id"] = Req["extra_item_id"] != null && Req.U("extra_item_id") != 0 ? Req.I("extra_item_id") : current.I("extra_item_id"),
            ["assistant_extra_item_id"] = Req["assistant_extra_item_id"] != null && Req.U("assistant_extra_item_id") != 0 ? Req.I("assistant_extra_item_id") : current.I("assistant_extra_item_id")
        };
    }

    private static string? CheckSelection(JObject selection)
    {
        var supports = selection.JA("support_avatar_id_list")!.Select(x => x.AsI()).ToList();
        if (supports.Count > 2 || supports.Any(a => !GodWar70.SupportAvatars.Contains(a))) return "support";
        foreach (string item in new[] { "extra_item_id", "assistant_extra_item_id" })
        {
            int v = selection.I(item);
            if (v != 0 && !GodWar70.Keepsakes.Contains(v)) return "item";
        }
        return null;
    }

    public JObject SelectAvatar()
    {
        if (!GodWar70.Rooms.ContainsKey(TaleId)) return new JObject { ["retcode"] = 1 };
        var avatars = GodWar70.Ids(Req["avatar_id_list"]);
        bool isVirtual = Req.B("is_use_virtual_avatar");
        if (avatars.Count == 0) return new JObject { ["retcode"] = 2 };
        var allowed = OwnedAvatars();
        if (isVirtual) allowed.UnionWith(GodWar70.AvatarRoles.Keys);
        if (avatars.Count > 3 || avatars.Any(a => !allowed.Contains(a))) return new JObject { ["retcode"] = 2 };
        var selection = Selection(new JObject());
        if (CheckSelection(selection) != null) return new JObject { ["retcode"] = 1 };
        uint step = Req.U("step_level");
        if (step == 0) step = 1;
        if (Req.U("elf_id") > 0xFFFFFFFF) return new JObject { ["retcode"] = 1 };
        if (TaleId == 30 && GodWar70.Weekly.HasValues && (step < 1 || step > 7)) return new JObject { ["retcode"] = 1 };
        var boon = GodWar70.Ids(Req["boon_buff_id_list"]);
        JObject? schedule = null;
        if (TaleId == 30 && GodWar70.Weekly.HasValues)
        {
            if (Run == null) schedule = GodWar70.WeeklySchedule(Now, Data);
            else if (GodWar70.IsWeekly(Run))
                schedule = GodWar70.Weekly.JA("schedules")!.Select(x => x.O()).First(r => r.I("id") == Run.I("avatar_schedule_id"));
        }
        string? weeklyKey = schedule != null ? $"{schedule.I("punish_step_id")}/{step}" : null;
        if (weeklyKey != null)
        {
            var rule = GodWar70.Weekly.JO("challenge_steps")!.JO(weeklyKey)!;
            var allowedBuffs = rule.JA("buff_list")!.Select(x => x.AsI()).ToHashSet();
            if (boon.Any(b => !allowedBuffs.Contains(b))) return new JObject { ["retcode"] = 1 };
            int cost = boon.Sum(b => GodWar70.Weekly.JO("challenge_buffs")!.JO(b.ToString())!.I("BuffCost"));
            if (cost > rule.I("cost_limit")) return new JObject { ["retcode"] = 1 };
        }
        var chosen = new JObject
        {
            ["support_avatar_id_list"] = selection["support_avatar_id_list"]!.DeepClone(),
            ["extra_item_id"] = selection.I("extra_item_id"),
            ["assistant_extra_item_id"] = selection.I("assistant_extra_item_id"),
            ["is_use_virtual_avatar"] = isVirtual,
            ["elf_id"] = Req.I("elf_id"),
            ["step_level"] = (int)step,
            ["boon_buff_id_list"] = GJ.JArr(boon)
        };
        if (Run != null)
        {
            var old = Run.JO("challenge")!;
            var oldAvatars = old.JA("avatar_list")?.Select(a => a.O().I("avatar_id")).ToList() ?? new List<int>();
            bool sameAvatars = oldAvatars.SequenceEqual(avatars);
            bool sameChosen = !chosen.Properties().Any(p => !JToken.DeepEquals(old[p.Name] ?? JValue.CreateNull(), p.Value ?? JValue.CreateNull()));
            if (sameAvatars && sameChosen) { SyncTale(); return new JObject(); }
            return new JObject { ["retcode"] = 1 };
        }
        int seed = (int)(Random.Shared.Next(1, int.MaxValue)) | 1;
        if (seed == 0) seed = 1;
        var avatarList = new JArray();
        foreach (int aid in avatars)
            avatarList.Add(new JObject { ["avatar_id"] = aid, ["hp_percent"] = GodWar70.HpFull, ["is_virtual"] = isVirtual });
        Run = new JObject
        {
            ["floor"] = 1, ["coin"] = 300, ["buffs"] = new JObject(), ["buff_roll"] = 0, ["portal_roll"] = 0,
            ["teleport"] = 0, ["shop_random"] = seed, ["shopping_cost"] = 0,
            ["started"] = Now, ["stage_ready"] = false, ["stage_cleared"] = false,
            ["finished"] = false, ["candidates"] = new JArray(),
            ["challenge"] = new JObject
            {
                ["support_avatar_id_list"] = chosen["support_avatar_id_list"]!.DeepClone(),
                ["extra_item_id"] = chosen.I("extra_item_id"),
                ["assistant_extra_item_id"] = chosen.I("assistant_extra_item_id"),
                ["is_use_virtual_avatar"] = isVirtual,
                ["elf_id"] = Req.I("elf_id"),
                ["step_level"] = (int)step,
                ["boon_buff_id_list"] = chosen["boon_buff_id_list"]!.DeepClone(),
                ["avatar_list"] = avatarList,
                ["is_challenge_fail"] = false, ["punish_buff_id_list"] = new JArray(), ["punish_buff_list"] = new JArray(),
                ["random_seed"] = seed, ["challenge_score"] = 0, ["gain_coin_num"] = 0,
                ["refresh_teleport_times"] = 0, ["refresh_teleport_times_limit"] = GodWar70.RefreshLimit
            }
        };
        if (TaleId == 30 && GodWar70.Weekly.HasValues && weeklyKey != null)
        {
            Run["challenge"]!["punish_buff_id_list"] = GJ.JArr(GodWar70.Weekly.JO("initial_buffs")![weeklyKey]!.A().Select(x => x.AsI()));
            Run["route_version"] = 1;
            Run["rooms"] = GodWar70.Weekly["rooms"]!.DeepClone();
            Run["avatar_schedule_id"] = schedule!.I("id");
            Run["shop_periods"] = new JArray();
            Run["punish_level"] = GodWar70.Weekly.JO("punish_levels")![weeklyKey]!.AsI();
            Run["opening_ego_choices"] = GodWar70.OpeningEgoChoices(Run).First();
        }
        if (GodWar70.AvatarRoles.TryGetValue(GodWar70.MainAvatarId(Run), out int roleId) && GodWar70.RoleLimits.ContainsKey(roleId))
            Run["armor_level"] = Role(roleId).I("level", 1);
        Run["candidates"] = GJ.JArr(GodWar70.RollBuffs(Run, 0));
        Run["portals"] = GJ.JArr(GodWar70.Portals(Run, TaleId));
        Data.EO("runs")[TaleId.ToString()] = Run;
        Data["current_tale"] = TaleId;
        ClearEntries.Add(EntryKey(Player.Uid, TaleId, 1));
        SyncTale();
        return new JObject();
    }

    public JObject ChangeSupport()
    {
        if (Run == null) return new JObject { ["retcode"] = 4 };
        var challenge = Run.JO("challenge")!;
        var selection = Selection(challenge);
        string? error = CheckSelection(selection);
        if (error != null) return new JObject { ["retcode"] = error == "support" ? 2 : 5 };
        foreach (var p in selection.Properties()) challenge[p.Name] = p.Value.DeepClone();
        SyncTale();
        return selection;
    }

    public JObject ResetChallenge()
    {
        var run = Run;
        if (run == null) return new JObject { ["is_challenge_succ"] = false, ["challenge_score"] = 0, ["site_idx"] = 0 };
        var challenge = run.JO("challenge")!;
        int score = challenge.I("challenge_score");
        bool success = (run.B("finished") && !challenge.B("is_challenge_fail")) || run.B("regular_boss_cleared");
        var rewardItems = new JArray();
        bool firstClear = false;
        var history = Data.EO("history").EO(TaleId.ToString());
        foreach (var av in challenge.JA("avatar_list")!.Select(x => x.O()))
        {
            int avatarId = av.I("avatar_id");
            if (!(history[avatarId.ToString()] is JObject entry))
            {
                entry = new JObject
                {
                    ["avatar_id"] = avatarId, ["is_challenge_succ"] = false, ["max_punish_level"] = 0,
                    ["pass_step_level_list"] = new JArray(), ["max_challenge_score"] = 0
                };
                history[avatarId.ToString()] = entry;
            }
            entry["max_challenge_score"] = Math.Max(entry.I("max_challenge_score"), score);
            if (success)
            {
                entry["is_challenge_succ"] = true;
                int step = challenge.I("step_level");
                var passed = entry.EA("pass_step_level_list");
                if (!passed.Select(x => x.AsI()).Contains(step)) { passed.Add(step); firstClear = true; }
            }
        }
        if (score != 0)
        {
            int points = Math.Max(1, score / 100) * (success ? 2 : 1);
            var mats = Materials;
            foreach (int material in new[] { GodWar70.TalentMaterial, GodWar70.GiftMaterial })
            {
                mats[material.ToString()] = mats.I(material.ToString()) + points;
                rewardItems.Add(new JObject { ["id"] = material, ["num"] = points });
            }
            MaterialUpdate(new[] { GodWar70.TalentMaterial, GodWar70.GiftMaterial });
        }
        var firstRewards = firstClear ? new JArray { TalentReward(10) } : new JArray();
        Data.EO("runs").Remove(TaleId.ToString());
        ClearEntries.Add(EntryKey(Player.Uid, TaleId, run.I("floor")));
        SyncTale();
        return new JObject
        {
            ["avatar_list"] = WireAvatars(challenge.JA("avatar_list")!),
            ["buff_list"] = GodWar70.BuffRows(run),
            ["punish_level"] = run.I("punish_level"),
            ["is_challenge_succ"] = success,
            ["challenge_score"] = score,
            ["total_score"] = score,
            ["grade"] = success ? 1 : 0,
            ["reward_material_list"] = rewardItems,
            ["first_win_reward_list"] = firstRewards,
            ["site_idx"] = run.I("floor"),
            ["is_use_virtual_avatar"] = challenge.B("is_use_virtual_avatar"),
            ["challenge_cost_time"] = Math.Max(0, Now - run.L("started"))
        };
    }

    public JObject GetTeleport()
    {
        if (Run == null || GodWar70.RewardPending(Run)) return new JObject { ["retcode"] = 1 };
        if (TaleId == 30 && Run.I("floor") == 16)
            Run["portals"] = GJ.JArr(GodWar70.Portals(Run, TaleId));
        return new JObject { ["teleport_id_list"] = Run["portals"]!.DeepClone() };
    }

    private GodWarEv PortalNotice() => new(
        GodWar70.IsShop(Run!) ? 10011 : 60000003, 6,
        (Run!["portals"] as JArray ?? new JArray()).Select(x => x.AsI()).ToList(), 3);

    public JObject RefreshTeleport()
    {
        var run = Run;
        if (run == null || (run.JA("portals")?.Count ?? 0) == 0 || GodWar70.RewardPending(run)) return new JObject { ["retcode"] = 1 };
        long token = Req.L("random");
        if (token != 0 && token == run.L("last_portal_refresh"))
        {
            Notify(new List<GodWarEv> { PortalNotice() });
            return new JObject();
        }
        var challenge = run.JO("challenge")!;
        if (challenge.I("refresh_teleport_times") >= challenge.I("refresh_teleport_times_limit")) return new JObject { ["retcode"] = 1 };
        var portals = run.JA("portals")!.Select(x => x.AsI()).ToList();
        if (!portals.Any(tp => GodWar70.TeleportIds.Contains(tp))) return new JObject { ["retcode"] = 1 };
        run["portal_roll"] = run.I("portal_roll") + 1;
        run["last_portal_refresh"] = token;
        run["portals"] = GJ.JArr(GodWar70.Portals(run, TaleId, portals));
        challenge["refresh_teleport_times"] = challenge.I("refresh_teleport_times") + 1;
        SyncTale();
        Notify(new List<GodWarEv> { PortalNotice() });
        return new JObject();
    }

    private List<int> CoreChoices(int suit = 0)
        => GodWar70.EligibleBuffIds(Run!, suit).Where(b => GodWar70.BuffRow(b).I("quality") == 3).ToList();

    private bool OfferCore(int suit = 0)
    {
        var choices = CoreChoices(suit);
        if (choices.Count == 0) return false;
        int family = suit != 0 ? suit : choices.Min(b => GodWar70.BuffRow(b).I("suit"));
        Run!["core_suit"] = family;
        Run["candidates"] = GJ.JArr(choices.Where(b => GodWar70.BuffRow(b).I("suit") == family));
        return true;
    }

    private List<GodWarEv> BuffNotices()
    {
        var run = Run!;
        int coreSuit = run.I("core_suit");
        if (coreSuit != 0)
        {
            run["candidates"] = GJ.JArr(CoreChoices(coreSuit));
        }
        else if ((run.JA("candidates")?.Count ?? 0) > 0)
        {
            var allowed = GodWar70.OrdinaryCandidates(run).ToHashSet();
            var cands = run.JA("candidates")!.Select(x => x.AsI()).ToList();
            if (cands.Distinct().Count() != cands.Count || !cands.All(allowed.Contains))
                run["candidates"] = GJ.JArr(GodWar70.RollBuffs(run, run.I("teleport")));
        }
        var list = run.JA("candidates")!.Select(x => x.AsI()).ToList();
        if (list.Count == 0) return new List<GodWarEv>();
        var suits = list.Where(b => GodWar70.BuffRowMap.ContainsKey(b)).Select(b => GodWar70.BuffRow(b).I("suit")).Distinct().ToList();
        int suit = suits.Count == 1 ? suits[0] : 0;
        return new List<GodWarEv> { new(GodWar70.SuitBuffEvent.TryGetValue(suit, out var eid) ? eid : 200001001, 4, list, 3) };
    }

    private List<GodWarEv> SiteNotice(int floor)
    {
        var row = GodWar70.RouteRows(TaleId, Run!)[floor - 1];
        int site = row[0], stage = row[1], stageEvent = row[3];
        int enterEvent = floor == 1 ? GodWar70.EnterEvents[TaleId] : 550200;
        var ov = Run!.JO("room_overrides")?[floor.ToString()] as JArray;
        if (ov != null && ov.Count >= 4) { site = ov[0].AsI(); stage = ov[1].AsI(); stageEvent = ov[3].AsI(); }
        return new List<GodWarEv>
        {
            new(enterEvent, 5, new List<int> { site }, 1),
            new(stageEvent, 7, new List<int> { stage }, 2)
        };
    }

    private List<GodWarEv> QueueEntryNotice(int floor)
    {
        string key = EntryKey(Player.Uid, TaleId, floor);
        if (PendingEntries.Contains(key) || (EnteredOnce.Contains(key) && !ClearEntries.Contains(key))) return new List<GodWarEv>();
        PendingEntries.Add(key);
        return SiteNotice(floor);
    }

    public List<GodWarEv> AdvancePortal(int portal)
    {
        var run = Run!;
        if (portal == GodWar70.ShopTeleport && TaleId != 30)
        {
            run["portals"] = GJ.JArr((run.JA("portals") ?? new JArray()).Select(x => x.AsI()).Where(p => p != portal));
            run.Remove("shop_goods");
            run.Remove("shop_recovered");
            return new List<GodWarEv> { new(GodWar70.ShopEvent, 15, new List<int> { 1 }, 1) };
        }
        var room = GodWar70.NextRoom(TaleId, run, portal);
        int floor = run.I("floor") + 1;
        bool shop = TaleId == 30 && (portal == GodWar70.ShopTeleport || (GodWar70.IsWeekly(run) && floor == 16)) && GodWar70.WeeklyShop(floor).Length > 0;
        if (shop)
        {
            var ovs = run.EO("room_overrides");
            ovs[floor.ToString()] = GJ.JArr(room);
            if (GodWar70.IsWeekly(run) && floor < 16)
            {
                int period = floor switch { 5 => 0, 6 => 0, 9 => 1, 10 => 1, 13 => 2, 14 => 2, _ => -1 };
                var periods = (run.JA("shop_periods") ?? new JArray()).Select(x => x.AsI()).ToList();
                if (!periods.Contains(period)) { var pa = run.EA("shop_periods"); pa.Add(period); }
            }
        }
        if (GodWar70.IsWeekly(run) && GodWar70.WeeklyBosses.TryGetValue(portal, out var boss))
        {
            run.EO("room_overrides")[floor.ToString()] = GJ.JArr(room);
            run["selected_boss"] = boss.I("selector");
        }
        run["floor"] = floor;
        run["teleport"] = portal;
        run["stage_ready"] = true;
        run["stage_cleared"] = false;
        run["in_shop"] = shop;
        run["buff_roll"] = 0;
        run["portal_roll"] = 0;
        foreach (var k in new[] { "last_portal_refresh", "shop_goods", "shop_recovered", "last_shop_refresh",
                     "reward_remaining", "reward_selected", "core_suit", "core_from_shop", "last_buff",
                     "elite_timed_out", "room_reward_replay" })
            run.Remove(k);
        run["shop_refresh_count"] = 0;
        long sr = (run.L("shop_random") + 1) % 0x80000000;
        run["shop_random"] = sr != 0 ? sr : 1;
        run["portals"] = GJ.JArr(GodWar70.Portals(run, TaleId));
        run["candidates"] = (shop || (GodWar70.IsWeekly(run) && floor >= 17))
            ? new JArray() : GJ.JArr(GodWar70.RollBuffs(run, portal));
        return QueueEntryNotice(floor);
    }

    private int? PortalForEvent(int eventId)
    {
        foreach (int portal in (Run!.JA("portals") ?? new JArray()).Select(x => x.AsI()))
            if (eventId == portal || eventId == GodWar70.TeleportEvent(portal)) return portal;
        return null;
    }

    private List<GodWarEv> EventPreview(int ev)
    {
        var run = Run!;
        if (ev == 5600070 && GodWar70.RegularBossRoom(run) && run.B("stage_cleared"))
        {
            return new List<GodWarEv>
            {
                new(999999011, 13, new List<int> { 400, 2 }, 2),
                new(999999012, 33, new List<int> { 400, 2 }, 2),
                new(999999031, 33, new List<int> { 401, 1 }, 2),
                new(999999032, 33, new List<int> { 426, 1 }, 2),
                new(99999999, 18, new List<int>(), 2)
            };
        }
        int? portal = PortalForEvent(ev);
        if (portal != null)
        {
            if (portal == GodWar70.ShopTeleport && TaleId != 30)
                return new List<GodWarEv> { new(GodWar70.ShopEvent, 15, new List<int> { 1 }, 1) };
            if (portal == GodWar70.ShopTeleport)
            {
                var nr = GodWar70.NextRoom(TaleId, run, portal.Value);
                return new List<GodWarEv> { new(550200, 5, new List<int> { nr[0] }, 1), new(nr[3], 7, new List<int> { nr[1] }, 2) };
            }
            return SiteNotice(run.I("floor") + 1);
        }
        var buffEvents = new HashSet<int> { GodWar70.BuffEvent(TaleId, run) };
        buffEvents.UnionWith(GodWar70.SuitBuffEvent.Values);
        if (buffEvents.Contains(ev) && (run.JA("candidates")?.Count ?? 0) > 0) return BuffNotices();
        if (GodWar70.ResumeEvents.TryGetValue(TaleId, out var resume) && resume.Contains(ev)) return SiteNotice(run.I("floor"));
        if (ev is 800001 or 200000 or 2000001 or GodWar70.ShopEvent)
            return new List<GodWarEv> { new(GodWar70.ShopEvent, 15, new List<int> { 1 }, 1) };
        if (ev is GodWar70.ChangeEvent or 80000201) return new List<GodWarEv> { new(80000201, 22, new List<int>(), 1) };
        if (ev is GodWar70.RecoverEvent or 80000301) return new List<GodWarEv> { new(80000301, 34, new List<int> { 30 }, 1) };
        if (GodWar70.RoomEvents.TryGetValue(ev, out var row))
        {
            int etype = row[0].AsI();
            var eparams = row[1].AsInts();
            if (etype is 8 or 17 or 24 or 34 or 43 or 44 or 47)
                return new List<GodWarEv> { new(ev, etype, eparams, 1) };
        }
        return new List<GodWarEv>();
    }

    private List<GodWarEv> ResolveRoomEvent(int ev, int depth = 0)
    {
        if (depth > 4) return new List<GodWarEv>();
        if (!GodWar70.RoomEvents.TryGetValue(ev, out var row)) return new List<GodWarEv>();
        int etype = row[0].AsI();
        var eparams = row[1].AsInts();
        var run = Run;
        var res = new List<GodWarEv>();
        if (etype is 8 or 17 or 24) { res.Add(new GodWarEv(ev, etype, eparams, 1)); return res; }
        int CoinId() => GodWar70.CoinIds.TryGetValue(TaleId, out var c) ? c : 119300;
        if (etype is 43 or 44)
        {
            int amt = eparams.Count >= 2 ? eparams[1] : (eparams.Count > 0 ? eparams[0] : 0);
            if (amt > 0 && run != null)
            {
                run["coin"] = run.I("coin") + amt;
                var ch = run.JO("challenge")!;
                ch["gain_coin_num"] = ch.I("gain_coin_num") + amt;
                res.Add(new GodWarEv(ev, 43, new List<int> { CoinId(), amt }, 2));
            }
            return res;
        }
        if (etype == 47)
        {
            int amt = eparams.Count >= 2 ? eparams[1] : (eparams.Count > 0 ? eparams[0] : 0);
            if (amt > 0 && run != null)
            {
                int spend = Math.Min(run.I("coin"), amt);
                run["coin"] = run.I("coin") - spend;
                res.Add(new GodWarEv(ev, 47, new List<int> { CoinId(), spend }, 4));
            }
            return res;
        }
        if (etype == 34)
        {
            int pct = eparams.Count > 0 ? eparams[0] : 30;
            if (run != null)
                foreach (var av in run.JO("challenge")!.JA("avatar_list")!.Select(x => x.O()))
                    if (av.I("hp_percent") > 0) av["hp_percent"] = Math.Min(GodWar70.HpFull, av.I("hp_percent") + GodWar70.HpFull * pct / 100);
            res.Add(new GodWarEv(ev, 34, new List<int> { pct }, 4));
            return res;
        }
        if (etype == 100 && eparams.Count > 0)
        {
            long seed = (run?.JO("challenge")!.I("random_seed") ?? 1) + ev + (run?.I("floor") ?? 0);
            int pick = eparams[new Random((int)(seed & 0x7fffffff)).Next(eparams.Count)];
            return ResolveRoomEvent(pick, depth + 1);
        }
        if (etype == 99 && eparams.Count > 0)
        {
            foreach (int child in eparams)
            {
                res.AddRange(ResolveRoomEvent(child, depth + 1));
                if (res.Count >= 4) break;
            }
            return res;
        }
        return res;
    }

    public JObject PredictEvent()
    {
        var events = GodWar70.Ids(Req["event_id_list"]);
        var res = new JObject { ["event_id_list"] = GJ.JArr(events) };
        if (Run == null)
        {
            if (GodWar70.LobbyStartEvents.ContainsKey(TaleId))
            {
                var previews = events.SelectMany(e => ResolveRoomEvent(e)).ToList();
                if (previews.Count > 0)
                    Notify(previews.Select(p => new GodWarEv(p.Event, 14, p.Params, p.Source)).ToList());
                return res;
            }
            return new JObject { ["retcode"] = 1 };
        }
        var list = new List<GodWarEv>();
        foreach (int e in events) list.AddRange(EventPreview(e));
        if (list.Count > 0)
            Notify(list.Select(p => new GodWarEv(p.Event, 14, p.Params, p.Source)).ToList());
        return res;
    }

    private JObject StageReport(List<int> events, List<int> paramList)
    {
        var run = Run!;
        var room = GodWar70.Room(run, TaleId);
        int stage = room[1], follow = room[2];
        JObject? weeklyMeta = GodWar70.IsWeekly(run) ? GodWar70.Weekly.JO("stage_meta")?.JO(stage.ToString()) : null;
        int failEvent = weeklyMeta != null ? weeklyMeta.I("FailEventID") : follow + 1000;
        if ((events.Count == 0 && !paramList.Contains(stage)) || events.Any(e => e != follow && e != failEvent))
            return new JObject { ["retcode"] = 1 };
        if (run.B("finished")) return new JObject { ["event_id_list"] = GJ.JArr(events) };
        if (run.B("stage_cleared"))
        {
            if (run.B("room_reward_replay"))
            {
                run.Remove("room_reward_replay");
                var replayNotices = GodWar70.RewardPending(run) ? BuffNotices() : new List<GodWarEv> { PortalNotice() };
                SyncTale();
                Notify(replayNotices, 1, paramList);
            }
            return new JObject { ["event_id_list"] = GJ.JArr(events) };
        }
        if (!run.B("stage_ready")) return new JObject { ["retcode"] = 1 };
        if (GodWar70.IsShop(run))
        {
            run["stage_cleared"] = true;
            SyncTale();
            Notify(GodWar70.RewardPending(run) ? BuffNotices() : new List<GodWarEv> { PortalNotice() }, 1, paramList);
            return new JObject { ["event_id_list"] = GJ.JArr(events) };
        }
        var challenge = run.JO("challenge")!;
        if (events.Contains(failEvent) && failEvent != follow && weeklyMeta == null)
        {
            challenge["is_challenge_fail"] = true;
            run["finished"] = true;
            run["portals"] = new JArray();
            run["candidates"] = new JArray();
            SyncTale();
            Notify(new List<GodWarEv> { new(99999999, 18, new List<int>(), 2) }, 1, paramList);
            return new JObject { ["event_id_list"] = GJ.JArr(events) };
        }
        run["stage_cleared"] = true;
        var (score, coins) = GodWar70.RoomReward(run, stage);
        if (weeklyMeta != null && failEvent != follow && events.Contains(failEvent)) run["elite_timed_out"] = true;
        challenge["challenge_score"] = challenge.I("challenge_score") + score;
        challenge["gain_coin_num"] = challenge.I("gain_coin_num") + coins;
        run["coin"] = run.I("coin") + coins;
        int coinId = GodWar70.CoinIds.TryGetValue(TaleId, out var cid) ? cid : 119300;
        var notices = new List<GodWarEv> { new(100000000, 43, new List<int> { coinId, coins }, 2) };
        if ((run.JA("portals")?.Count ?? 0) > 0)
        {
            bool weekly = GodWar70.IsWeekly(run);
            bool ordinaryReward = !weekly || run.I("floor") < 17;
            var timedEliteFloors = GodWar70.Weekly.JA("timed_elite_floors")?.Select(x => x.AsI()).ToHashSet() ?? new HashSet<int>();
            bool timedBonus = weekly && timedEliteFloors.Contains(run.I("floor")) && failEvent != follow && !events.Contains(failEvent);
            if (ordinaryReward && run.I("core_suit") == 0 && !OfferCore() && (run.JA("candidates")?.Count ?? 0) == 0)
                run["candidates"] = GJ.JArr(GodWar70.RollBuffs(run, run.I("teleport")));
            var rewards = ordinaryReward ? BuffNotices() : new List<GodWarEv>();
            int openingChoices = (weekly && run.I("floor") == 1) ? GodWar70.OpeningEgoChoices(run).First() : 1;
            run["reward_remaining"] = rewards.Count > 0 ? Math.Max(timedBonus ? 2 : 1, openingChoices) : 0;
            notices.AddRange(rewards);
            if (!weekly || rewards.Count == 0) notices.Add(PortalNotice());
        }
        else
        {
            notices.AddRange(new List<GodWarEv>
            {
                new(999999011, 13, new List<int> { 400, 2 }, 2),
                new(999999012, 33, new List<int> { 400, 2 }, 2),
                new(999999031, 33, new List<int> { 401, 1 }, 2),
                new(999999032, 33, new List<int> { 426, 1 }, 2),
                new(99999999, 18, new List<int>(), 2)
            });
        }
        SyncTale();
        Notify(notices, 1, paramList);
        return new JObject { ["event_id_list"] = GJ.JArr(events) };
    }

    public JObject TriggerEvent()
    {
        int trigger = Req.I("trigger_type");
        var paramList = GodWar70.Ids(Req["trigger_param_list"]);
        var events = GodWar70.Ids(Req["event_id_list"]);
        if (GodWar70.LobbyStartEvents.TryGetValue(TaleId, out var lsArr))
        {
            int lobbyId = lsArr[0].AsI(), rootEvent = lsArr[1].AsI(), leafEvent = lsArr[2].AsI();
            var npcIds = lsArr[3].AsInts();
            if (trigger == 0 && events.Count == 1 && events[0] == rootEvent)
            {
                var npcs = new JArray();
                foreach (int npc in npcIds) npcs.Add(new JObject { ["npc_id"] = npc });
                Pre.Add(new GodWarPacket(CmdIds.GetGodWarLobbyRsp, new JObject
                {
                    ["retcode"] = 0, ["god_war_id"] = GodWar70.GodWarId, ["lobby_id"] = lobbyId, ["npc_list"] = npcs
                }));
                Post.Add(new GodWarPacket(CmdIds.GodWarEventNotify, new JObject
                {
                    ["god_war_id"] = GodWar70.GodWarId, ["tale_id"] = TaleId,
                    ["trigger_type"] = 0, ["trigger_param_list"] = GJ.JArr(paramList),
                    ["event_list"] = new JArray
                    {
                        new JObject
                        {
                            ["event_id"] = leafEvent, ["event_type"] = 21, ["event_settle_status"] = 0,
                            ["event_param_list"] = GJ.JArr(npcIds)
                        }
                    }
                }));
                return new JObject { ["event_id_list"] = GJ.JArr(events) };
            }
            if (trigger == 8)
            {
                var runs = Data.JO("runs");
                if (runs != null)
                {
                    foreach (var p in runs.Properties().ToList())
                    {
                        var ro = p.Value.O();
                        if (!ro.B("finished")) continue;
                        int tid = int.Parse(p.Name);
                        var sub = new GodWar70Realm(Player, Data, new JObject { ["god_war_id"] = GodWar70.GodWarId, ["tale_id"] = tid }, Now);
                        var settled = sub.ResetChallenge();
                        var fields = new JObject
                        {
                            ["retcode"] = 0, ["god_war_id"] = GodWar70.GodWarId, ["tale_id"] = tid
                        };
                        foreach (var kv in settled.Properties()) fields[kv.Name] = kv.Value.DeepClone();
                        Post.Add(new GodWarPacket(CmdIds.ResetGodWarChallengeRsp, fields));
                        Post.AddRange(sub.Post);
                        ClearEntries.UnionWith(sub.ClearEntries);
                        break;
                    }
                }
                return new JObject { ["event_id_list"] = GJ.JArr(events) };
            }
            var lobbyNotices = events.SelectMany(e => ResolveRoomEvent(e)).ToList();
            if (lobbyNotices.Count > 0) Notify(lobbyNotices, trigger, paramList);
            return new JObject { ["event_id_list"] = GJ.JArr(events) };
        }
        var run = Run;
        if (run == null) return new JObject { ["retcode"] = 1 };
        if (trigger == 1) return StageReport(events, paramList);
        if (trigger == 3)
        {
            if (events.Any(e => e is 551003 or 551004) && paramList.Count >= 2 && paramList.Count % 2 == 0)
            {
                var combat = run.EO("combat_overalls");
                for (int i = 0; i < paramList.Count; i += 2)
                {
                    int oid = paramList[i], oval = paramList[i + 1];
                    if (GodWar70.CombatOverallWhitelist.Contains(oid) && oval >= 0)
                        combat[oid.ToString()] = oval;
                }
            }
            return new JObject { ["event_id_list"] = GJ.JArr(events) };
        }
        if (events.Count == 0)
        {
            if (run.L("room_coin_stage") != 0) { SyncTale(); return new JObject { ["event_id_list"] = GJ.JArr(events) }; }
            events = new List<int> { GodWar70.StartEvents[TaleId] };
        }
        var buffEvents = new HashSet<int>(GodWar70.SuitBuffEvent.Values) { GodWar70.BuffEvent(TaleId, run) };
        bool noCandidates = (run.JA("candidates")?.Count ?? 0) == 0;
        if (events.All(e => GodWar70.AuxEvents.Contains(e) || (buffEvents.Contains(e) && noCandidates)))
            return new JObject { ["event_id_list"] = GJ.JArr(events) };
        var unknown = events.Where(e => EventPreview(e).Count == 0 && e != run.L("last_portal_event")
                                        && !GodWar70.AuxEvents.Contains(e) && !GodWar70.RoomEvents.ContainsKey(e)).ToList();
        if (unknown.Count > 0)
        {
            if (!run.B("finished") && !run.B("stage_ready") && !run.B("stage_cleared"))
            {
                run["stage_ready"] = true;
                var notices = QueueEntryNotice(run.I("floor"));
                notices.AddRange(BuffNotices());
                SyncTale();
                Notify(notices, trigger, paramList);
                return new JObject { ["event_id_list"] = GJ.JArr(events) };
            }
            SyncTale();
            return new JObject { ["event_id_list"] = GJ.JArr(events) };
        }
        var portalEvents = events.Where(e => PortalForEvent(e) != null).ToList();
        if (portalEvents.Count > 1) return new JObject { ["retcode"] = 1 };

        var outNotices = new List<GodWarEv>();
        foreach (int ev in events)
        {
            if (GodWar70.AuxEvents.Contains(ev)) continue;
            if (ev == run.L("last_portal_event") && !run.B("stage_cleared")) continue;
            int? portal = PortalForEvent(ev);
            if (portal != null)
            {
                if (GodWar70.RewardPending(run) || (run.B("stage_ready") && !run.B("stage_cleared")))
                    return new JObject { ["retcode"] = 1 };
                run["last_portal_event"] = ev;
                outNotices.AddRange(AdvancePortal(portal.Value));
                if (!GodWar70.IsShop(run) && portal != GodWar70.ShopTeleport)
                    outNotices.AddRange(BuffNotices());
            }
            else if (GodWar70.ResumeEvents.TryGetValue(TaleId, out var resume) && resume.Contains(ev))
            {
                if (run.B("finished")) continue;
                if (!run.B("stage_ready") && !run.B("stage_cleared")) run["stage_ready"] = true;
                outNotices.AddRange(QueueEntryNotice(run.I("floor")));
            }
            else if (ev is GodWar70.RecoverEvent or 80000301)
            {
                if (run.B("shop_recovered")) continue;
                if (TaleId == 30 && !GodWar70.IsShop(run)) return new JObject { ["retcode"] = 1 };
                var avatars = run.JO("challenge")!.JA("avatar_list")!.Select(x => x.O()).ToList();
                var injured = avatars.Where(a => a.I("hp_percent") > 0 && a.I("hp_percent") < GodWar70.HpFull).ToList();
                if (injured.Count == 0) return new JObject { ["retcode"] = 1 };
                run["shop_recovered"] = true;
                foreach (var av in injured)
                    av["hp_percent"] = Math.Min(GodWar70.HpFull, av.I("hp_percent") + GodWar70.HpFull * 30 / 100);
                outNotices.Add(new GodWarEv(80000301, 34, new List<int> { 30 }, 4));
                outNotices.Add(new GodWarEv(80000302, 30, new List<int> { 108, 1 }, 4));
            }
            else if (GodWar70.RoomEvents.ContainsKey(ev))
            {
                outNotices.AddRange(ResolveRoomEvent(ev));
            }
            else
            {
                outNotices.AddRange(EventPreview(ev));
            }
        }
        SyncTale();
        Notify(outNotices, trigger, paramList);
        return new JObject { ["event_id_list"] = GJ.JArr(events) };
    }

    public JObject SelectBuff()
    {
        var run = Run;
        if (run == null) return new JObject { ["retcode"] = 4 };
        int buff = Req.I("buff_id");
        var owned = run.JO("buffs") ?? new JObject();
        int? ownedLevel = owned[buff.ToString()] != null ? owned.I(buff.ToString()) : null;
        var selected = (run.JA("reward_selected") ?? new JArray()).Select(x => x.AsI()).ToList();
        if (ownedLevel != null && (selected.Contains(buff) || buff == run.I("last_buff")))
            return new JObject { ["buff"] = new JObject { ["buff_id"] = buff, ["buff_level"] = ownedLevel.Value } };
        int coreSuit = run.I("core_suit");
        var allowed = coreSuit != 0 ? CoreChoices(coreSuit) : GodWar70.OrdinaryCandidates(run);
        var candidates = (run.JA("candidates") ?? new JArray()).Select(x => x.AsI()).ToList();
        if (!candidates.Contains(buff) || !allowed.Contains(buff)) return new JObject { ["retcode"] = 2 };
        int level = GodWar70.AcquisitionLevel(run, buff);
        run.EO("buffs")[buff.ToString()] = level;
        var selectedArr = run.EA("reward_selected");
        selectedArr.Add(buff);
        run["last_buff"] = buff;
        run["candidates"] = new JArray();
        run.Remove("core_suit");
        if (coreSuit == 0 && run.B("stage_cleared") && !GodWar70.IsShop(run))
            run["reward_remaining"] = Math.Max(0, run.I("reward_remaining", 1) - 1);
        SyncTale();
        var row = GodWar70.BuffRow(buff);
        bool coreFromShop = run.B("core_from_shop");
        if (coreFromShop) run.Remove("core_from_shop");
        if (coreFromShop)
        {
            PushShop();
            Notify(new List<GodWarEv> { new(GodWar70.ShopEvent, 15, new List<int> { 1 }, 1) });
        }
        else if ((row.I("quality") == 1 && OfferCore(row.I("suit"))) || (run.I("reward_remaining") != 0 && OfferCore()))
        {
            Notify(BuffNotices());
        }
        else
        {
            var notices = new List<GodWarEv>();
            if (run.I("reward_remaining") != 0)
            {
                run["candidates"] = GJ.JArr(GodWar70.RollBuffs(run, run.I("teleport")));
                notices = BuffNotices();
                if (notices.Count == 0) run["reward_remaining"] = 0;
            }
            if (notices.Count == 0 && run.B("stage_cleared") && (run.JA("portals")?.Count ?? 0) > 0)
                notices.Add(PortalNotice());
            Notify(notices);
        }
        return new JObject { ["buff"] = new JObject { ["buff_id"] = buff, ["buff_level"] = level } };
    }

    public JObject RefreshBuff()
    {
        var run = Run;
        if (run == null || run.I("core_suit") != 0 || (run.JA("candidates")?.Count ?? 0) == 0 || run.I("buff_roll") >= GodWar70.RefreshLimit)
            return new JObject { ["retcode"] = 1 };
        run["buff_roll"] = run.I("buff_roll") + 1;
        run["candidates"] = GJ.JArr(GodWar70.RollBuffs(run, run.I("teleport")));
        var notices = BuffNotices();
        if (notices.Count == 0 && run.B("stage_cleared") && (run.JA("portals")?.Count ?? 0) > 0)
        {
            run["reward_remaining"] = 0;
            notices.Add(PortalNotice());
        }
        Notify(notices);
        return new JObject();
    }

    private JObject Shop()
    {
        var run = Run!;
        if (run["shop_goods"] is not JArray || run.JA("shop_goods")!.Count == 0)
            run["shop_goods"] = GodWar70.ShopStock(run);
        var eligible = GodWar70.ShopEligibleBuffIds(run);
        var buffs = run.JO("buffs") ?? new JObject();
        foreach (var item in run.JA("shop_goods")!.Select(x => x.O()))
        {
            if (item.I("goods_num") == 0) continue;
            var purchase = item.JO("buff_goods");
            var offered = purchase ?? item.JO("levelup_buff_goods")!;
            int buff = offered.I("buff_id");
            int current = buffs.I(buff.ToString());
            if (!eligible.Contains(buff) || current != (purchase != null ? 0 : offered.I("buff_cur_level")))
                item["goods_num"] = 0;
            else if (purchase != null)
                purchase["buff_init_level"] = GodWar70.AcquisitionLevel(run, buff);
        }
        var avatars = run.JO("challenge")!.JA("avatar_list")!.Select(x => x.O()).ToList();
        bool canRecover = !run.B("shop_recovered") && avatars.Any(a => a.I("hp_percent") > 0 && a.I("hp_percent") < GodWar70.HpFull);
        return new JObject
        {
            ["goods_list"] = run["shop_goods"]!.DeepClone(),
            ["is_can_change_state"] = true,
            ["is_can_recover"] = canRecover,
            ["change_state_event_id"] = GodWar70.ChangeEvent,
            ["recover_event_id"] = GodWar70.RecoverEvent,
            ["special_discount"] = buffs["581108"] != null ? 90 : 100,
            ["refresh_shop_cost"] = GodWar70.ShopRefreshCost(run),
            ["refresh_shop_random"] = (int)run.L("shop_random"),
            ["shopping_cost"] = run.I("shopping_cost")
        };
    }

    public JObject GetShop()
    {
        if (Run == null || (TaleId == 30 && !GodWar70.IsShop(Run))) return new JObject { ["retcode"] = 1 };
        return new JObject { ["shop"] = Shop() };
    }

    private void SpendCoin(int amount)
    {
        Run!["coin"] = Run.I("coin") - amount;
        if (amount != 0 && Run.L("room_coin_stage") != 0 && !(TaleId == 30 && GodWar70.IsShop(Run)))
        {
            int coinId = GodWar70.CoinIds.TryGetValue(TaleId, out var cid) ? cid : 119300;
            Pre.Add(new GodWarPacket(CmdIds.GodWarEventNotify, BuildEventNotifyFields(new List<GodWarEv>
            {
                new(5600106, 47, new List<int> { coinId, amount }, 4)
            }, 0, null)));
        }
    }

    private JObject BuildEventNotifyFields(List<GodWarEv> events, int triggerType, List<int>? triggerParams)
    {
        var list = new JArray();
        foreach (var ev in events)
            list.Add(new JObject
            {
                ["event_id"] = ev.Event, ["event_type"] = ev.Kind, ["event_settle_status"] = 0,
                ["event_param_list"] = GJ.JArr(ev.Params), ["source_event_id"] = ev.Event, ["source_type"] = ev.Source
            });
        return new JObject
        {
            ["god_war_id"] = GodWar70.GodWarId, ["tale_id"] = TaleId, ["event_list"] = list,
            ["trigger_type"] = triggerType, ["trigger_param_list"] = GJ.JArr(triggerParams ?? new List<int>())
        };
    }

    private void SyncShopTransaction()
    {
        var run = Run!;
        if (TaleId == 30 && GodWar70.IsShop(run) && run.L("room_coin_stage") != 0)
            run["room_coin_base"] = run.I("coin");
        int baseline = run.L("room_coin_stage") != 0 ? run.I("room_coin_base", run.I("coin")) : run.I("coin");
        int coinId = GodWar70.CoinIds.TryGetValue(TaleId, out var cid) ? cid : 119300;
        Pre.Add(new GodWarPacket(CmdIds.GetEquipmentDataRsp, new JObject
        {
            ["retcode"] = 0, ["is_all"] = false,
            ["material_list"] = new JArray { new JObject { ["id"] = coinId, ["num"] = baseline } }
        }));
        Pre.Add(new GodWarPacket(CmdIds.SyncGodWarTaleNotify, new JObject { ["tale"] = Tale(TaleId) }));
        PushShop();
    }

    private void PushShop()
    {
        Post.Add(new GodWarPacket(CmdIds.GetGodWarTaleShopRsp, new JObject
        {
            ["retcode"] = 0, ["god_war_id"] = GodWar70.GodWarId, ["tale_id"] = TaleId, ["shop"] = Shop()
        }));
    }

    public JObject BuyGoods()
    {
        var run = Run;
        if (run == null || (TaleId == 30 && !GodWar70.IsShop(run))) return new JObject { ["retcode"] = 5 };
        int index = Req.I("goods_idx");
        var shop = Shop();
        var item = shop.JA("goods_list")!.Select(x => x.O()).FirstOrDefault(i => i.I("goods_idx") == index);
        if (item == null || item.I("goods_num") == 0 || run.I("core_from_shop") != 0) return new JObject { ["retcode"] = 2 };
        int cost = item.I("coin_cost");
        if (run.I("coin") < cost) return new JObject { ["retcode"] = 3 };
        var purchased = item.JO("buff_goods") ?? item.JO("levelup_buff_goods")!;
        int buff = purchased.I("buff_id");
        int target = purchased.JO("buff_goods") != null
            ? (purchased.I("buff_init_level") != 0 ? purchased.I("buff_init_level") : purchased.I("buff_cur_level") + 1)
            : purchased.I("buff_cur_level") + 1;
        SpendCoin(cost);
        run["shopping_cost"] = run.I("shopping_cost") + cost;
        run.EO("buffs")[buff.ToString()] = target;
        item["goods_num"] = 0;
        if (target < GodWar70.BuffMaxLevel(buff))
        {
            run["shop_revision"] = run.I("shop_revision") + 1;
            run.JA("shop_goods")!.Add(GodWar70.UpgradeOffer(run, buff, run.I("shop_revision") * 128 + 1));
        }
        var row = GodWar70.BuffRow(buff);
        bool coreOpened = row.I("quality") == 1 && OfferCore(row.I("suit"));
        if (coreOpened) run["core_from_shop"] = true;
        SyncShopTransaction();
        if (coreOpened) Notify(BuffNotices());
        return new JObject();
    }

    public JObject RefreshShop()
    {
        var run = Run;
        if (run == null || (TaleId == 30 && !GodWar70.IsShop(run))) return new JObject { ["retcode"] = 1 };
        long token = Req.L("random");
        if (token == 0) return new JObject { ["retcode"] = 3 };
        if (token == run.L("last_shop_refresh")) return new JObject { ["random"] = (int)run.L("shop_random") };
        if (token != run.L("shop_random")) return new JObject { ["retcode"] = 3 };
        if (run.I("core_from_shop") != 0) return new JObject { ["retcode"] = 1 };
        int cost = GodWar70.ShopRefreshCost(run);
        if (run.I("coin") < cost) return new JObject { ["retcode"] = 1 };
        SpendCoin(cost);
        run["shop_refresh_count"] = run.I("shop_refresh_count") + 1;
        run["last_shop_refresh"] = token;
        int nextRandom = (int)((token + 1) % 0x80000000);
        run["shop_random"] = nextRandom != 0 ? nextRandom : 1;
        run["shop_goods"] = GodWar70.ShopStock(run);
        SyncShopTransaction();
        return new JObject { ["random"] = run.I("shop_random") };
    }

    public JObject LevelTalent()
    {
        int talent = Req.I("talent_id");
        if (!GodWar70.TalentCosts.TryGetValue(talent, out var costs)) return new JObject { ["retcode"] = 2 };
        var talents = Data.EO("talents");
        string key = talent.ToString();
        int level = talents.I(key);
        if (level == costs.Length) return new JObject { ["retcode"] = 7 };
        string material = GodWar70.TalentMaterial.ToString();
        var mats = Materials;
        int target = Req.B("is_level_up_all") ? costs.Length : level + 1;
        int total = costs.Skip(level).Take(Math.Max(0, target - level)).Sum();
        if (mats.I(material) < total) return new JObject { ["retcode"] = 4 };
        mats[material] = mats.I(material) - total;
        talents[key] = target;
        MaterialUpdate(new[] { GodWar70.TalentMaterial });
        return new JObject
        {
            ["talent"] = new JObject { ["talent_id"] = talent, ["talent_level"] = target },
            ["max_support_point"] = GodWar70.MaxSupportPoint
        };
    }

    private void SaveRole(JObject role) => Data.EO("roles")[role.I("role_id").ToString()] = role;

    private int RelationCost(int roleId, int level)
    {
        int[] table = roleId >= 1000 ? GodWar70.AvatarRelationCosts : GodWar70.RelationCosts;
        int idx = Math.Max(0, Math.Min(level - 1, table.Length - 1));
        return table[idx];
    }

    private void PushRoleSync(bool full = true)
    {
        Pre.Add(new GodWarPacket(CmdIds.GetGodWarRoleRsp, new JObject
        {
            ["retcode"] = 0, ["god_war_id"] = GodWar70.GodWarId, ["role_info"] = RoleInfo()
        }));
        if (full)
            Pre.Add(new GodWarPacket(CmdIds.GetGodWarRsp, new JObject { ["god_war_list"] = RealmSnapshot()["god_war_list"] }));
    }

    public JObject AddRelationExp()
    {
        int roleId = Req.I("role_id");
        if (!GodWar70.RoleLimits.ContainsKey(roleId)) return new JObject { ["retcode"] = 2 };
        var role = Role(roleId);
        if (role.I("level", 1) >= GodWar70.RoleLimits[roleId]) { PushRoleSync(false); return new JObject { ["retcode"] = 1 }; }
        int cost = RelationCost(roleId, role.I("level", 1));
        if (role.I("exp") >= cost) { PushRoleSync(false); return new JObject { ["retcode"] = 1 }; }
        int amount = Math.Min(Req.I("exp_material_num"), cost - role.I("exp"));
        string gift = GodWar70.GiftMaterial.ToString();
        var mats = Materials;
        if (amount <= 0 || amount > mats.I(gift)) return new JObject { ["retcode"] = 3 };
        mats[gift] = mats.I(gift) - amount;
        role["exp"] = role.I("exp") + amount;
        SaveRole(role);
        MaterialUpdate(new[] { GodWar70.GiftMaterial });
        PushRoleSync(true);
        return new JObject();
    }

    public JObject LevelRelation()
    {
        int roleId = Req.I("role_id");
        if (!GodWar70.RoleLimits.ContainsKey(roleId)) { PushRoleSync(false); return new JObject { ["retcode"] = 2 }; }
        var role = Role(roleId);
        int level = role.I("level", 1);
        if (level >= GodWar70.RoleLimits[roleId]) { PushRoleSync(false); return new JObject { ["retcode"] = 2 }; }
        int cost = RelationCost(roleId, level);
        if (role.I("exp") < cost) { PushRoleSync(false); return new JObject { ["retcode"] = 4 }; }
        role["exp"] = role.I("exp") - cost;
        role["level"] = level + 1;
        SaveRole(role);
        PushRoleSync(true);
        return new JObject();
    }

    private JObject TalentReward(int amount)
    {
        var mats = Materials;
        mats[GodWar70.TalentMaterial.ToString()] = mats.I(GodWar70.TalentMaterial.ToString()) + amount;
        MaterialUpdate(new[] { GodWar70.TalentMaterial });
        return new JObject
        {
            ["item_list"] = new JArray
            {
                new JObject { ["id"] = GodWar70.TalentMaterial, ["num"] = amount, ["level"] = 1 }
            }
        };
    }

    public JObject TakeRelationReward()
    {
        int roleId = Req.I("role_id");
        if (!GodWar70.RoleLimits.ContainsKey(roleId)) return new JObject { ["retcode"] = 2 };
        var role = Role(roleId);
        int levels = role.I("level", 1) - role.I("reward_has_take_level", 1);
        if (levels == 0) return new JObject { ["retcode"] = 3 };
        role["reward_has_take_level"] = role.I("level", 1);
        SaveRole(role);
        return new JObject { ["reward_list"] = new JArray { TalentReward(5 * levels) } };
    }

    public JObject TakeStoryReward()
    {
        int story = Req.I("story_id");
        if (!GodWar70.Stories.TryGetValue(story, out var st)) return new JObject { ["retcode"] = 1 };
        int roleId = st[0], required = st[1];
        var role = Role(roleId);
        var taken = role.JA("reward_has_take_story_list") ?? new JArray();
        if (role.I("level", 1) < required || taken.Select(x => x.AsI()).Contains(story))
            return new JObject { ["retcode"] = 1 };
        var arr = role.EA("reward_has_take_story_list");
        arr.Add(story);
        SaveRole(role);
        return new JObject { ["reward"] = TalentReward(5) };
    }
}
