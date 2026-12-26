using KianaBH.GameServer.Game.Player;
using KianaBH.Proto;
using Newtonsoft.Json.Linq;

namespace KianaBH.GameServer.Game.GodWar;

/// <summary>乐土关卡开始/结束挂接、奖励待领判定、装备快照材料叠加（对应 7.0apk godwar70.py 尾部 + gateway70）。</summary>
public partial class GodWar70Realm
{
    public static string RemoveEnteredOnce(string key) { lock (Gate) { EnteredOnce.Remove(key); return key; } }
    public static string AddEnteredOnce(string key) { lock (Gate) { EnteredOnce.Add(key); return key; } }

    public static bool IsGodWarStage(int stageId)
        => (stageId >= 170200 && stageId <= 174999) || GodWar70.ShopStageIds.Contains(stageId) || GodWar70.WeeklyStageIds.Contains(stageId);

    private static bool HasActiveRun(JObject data)
        => data.JO("runs") is JObject runs && runs.Properties().Any(p => p.Value is JObject r && r.B("stage_ready") || p.Value is JObject r2 && r2.B("stage_cleared") || p.Value is JObject r3 && !r3.B("finished") && r3["challenge"] != null);

    // ============================================================ 关卡开始

    public static (List<GodWarPacket> pre, List<GodWarPacket> post) OnStageBegin(PlayerInstance player, int stageId, long now)
    {
        var pre = new List<GodWarPacket>();
        var post = new List<GodWarPacket>();
        if (!IsGodWarStage(stageId)) return (pre, post);
        lock (Gate)
        {
            var data = GodWar70.LoadState(player);
            string before = data.ToString(Newtonsoft.Json.Formatting.None);
            var runs = data.JO("runs");
            if (runs != null)
            {
                foreach (var p in runs.Properties().ToList())
                {
                    int taleId = int.Parse(p.Name);
                    var run = p.Value.O();
                    if (!GodWar70.Rooms.ContainsKey(taleId) || run.B("finished")) continue;
                    if (GodWar70.Room(run, taleId)[1] != stageId) continue;
                    var realm = new GodWar70Realm(player, data, new JObject { ["tale_id"] = taleId }, now);
                    string entryKey = EntryKey(player.Uid, taleId, run.I("floor"));
                    bool newRoom = run.L("room_coin_stage") != stageId;
                    bool reloadRoom = !newRoom && EnteredOnce.Contains(entryKey);
                    if (newRoom || reloadRoom)
                    {
                        run["room_coin_base"] = run.I("coin");
                        run["room_coin_stage"] = stageId;
                        if (GodWar70.IsShop(run)) run["stage_cleared"] = false;
                    }
                    if ((newRoom || reloadRoom) && run.B("stage_cleared") && (run.JA("portals")?.Count ?? 0) > 0 && !GodWar70.IsShop(run))
                        run["room_reward_replay"] = true;
                    if (taleId == 30 && run.I("floor") == 16)
                        run["portals"] = GJ.JArr(GodWar70.Portals(run, taleId));
                    if (reloadRoom)
                    {
                        int coinId = GodWar70.CoinIds.TryGetValue(taleId, out var c) ? c : 119300;
                        pre.Add(new GodWarPacket(CmdIds.GetEquipmentDataRsp, new JObject
                        {
                            ["retcode"] = 0, ["is_all"] = false,
                            ["material_list"] = new JArray { new JObject { ["id"] = coinId, ["num"] = run.I("coin") } }
                        }));
                    }
                    pre.Add(new GodWarPacket(CmdIds.SyncGodWarTaleNotify, new JObject { ["tale"] = realm.Tale(taleId) }));
                    if (!GodWar70.IsShop(run))
                    {
                        // 7.0apk：进关卡时把已就绪的候选通知挂上（若有）
                    }
                    EnteredOnce.Remove(entryKey);
                    post.AddRange(realm.Post);
                }
            }
            if (data.ToString(Newtonsoft.Json.Formatting.None) != before)
                GodWar70.SaveState(player, data);
        }
        return (pre, post);
    }

    // ============================================================ 奖励待领判定

    public static bool StageRewardPending(PlayerInstance player, int stageId, int endStatus, JObject? gwStatus)
    {
        if (endStatus != 1 || (gwStatus?.B("is_abandon") ?? false)) return false;
        lock (Gate)
        {
            var data = GodWar70.LoadState(player);
            var runs = data.JO("runs");
            if (runs == null) return false;
            foreach (var p in runs.Properties())
            {
                int taleId = int.Parse(p.Name);
                if (!GodWar70.Rooms.ContainsKey(taleId)) continue;
                var run = p.Value.O();
                if (GodWar70.Room(run, taleId)[1] == stageId && GodWar70.RewardPending(run)) return true;
            }
            return false;
        }
    }

    // ============================================================ 关卡结束

    public static (List<GodWarPacket> pre, List<GodWarPacket> post) OnStageEnd(
        PlayerInstance player, int stageId, int endStatus, JObject? gwStatus, long now, JArray avatars)
    {
        var pre = new List<GodWarPacket>();
        var post = new List<GodWarPacket>();
        if (!IsGodWarStage(stageId)) return (pre, post);
        bool isAbandon = gwStatus?.B("is_abandon") ?? false;
        int rawTp = gwStatus?.I("teleport_id") ?? 0;
        lock (Gate)
        {
            var data = GodWar70.LoadState(player);
            string before = data.ToString(Newtonsoft.Json.Formatting.None);
            var runs = data.JO("runs");
            if (runs == null) return (pre, post);

            int? targetTale = null;
            foreach (var p in runs.Properties())
            {
                int tid = int.Parse(p.Name);
                if (!GodWar70.Rooms.ContainsKey(tid)) continue;
                var r = p.Value.O();
                if (GodWar70.Room(r, tid)[1] == stageId) { targetTale = tid; break; }
            }
            if (targetTale == null) return (pre, post);

            var realm = new GodWar70Realm(player, data, new JObject { ["tale_id"] = targetTale.Value }, now);
            var run = realm.Run;
            if (run == null) return (pre, post);
            if (endStatus == 1 && !isAbandon && GodWar70.RewardPending(run)) return (pre, post);

            EnteredOnce.Remove(EntryKey(player.Uid, targetTale.Value, run.I("floor")));
            run.Remove("room_coin_stage");
            run.Remove("room_reward_replay");

            List<GodWarPacket> PreSetup()
            {
                int coinId = GodWar70.CoinIds.TryGetValue(targetTale.Value, out var c) ? c : 119300;
                return new List<GodWarPacket>
                {
                    new(CmdIds.GetEquipmentDataRsp, new JObject
                    {
                        ["retcode"] = 0, ["is_all"] = false,
                        ["material_list"] = new JArray { new JObject { ["id"] = coinId, ["num"] = run.I("coin") } }
                    }),
                    new(CmdIds.SyncGodWarTaleNotify, new JObject { ["tale"] = realm.Tale(targetTale.Value) })
                };
            }

            // 1) 放弃或失败：只提交状态 + 前置货币/故事同步，不发 GetGodWar/Role
            if (endStatus != 1 || isAbandon)
            {
                if (isAbandon)
                {
                    run["stage_ready"] = false;
                }
                else
                {
                    run.JO("challenge")!["is_challenge_fail"] = true;
                    run["finished"] = true;
                    run["stage_ready"] = false;
                    run["portals"] = new JArray();
                    run["candidates"] = new JArray();
                }
                pre.AddRange(PreSetup());
                if (data.ToString(Newtonsoft.Json.Formatting.None) != before) GodWar70.SaveState(player, data);
                GodWar70.Log.Info($"[GodWar70] stage_end exit tale={targetTale} floor={run.I("floor")} abandon={isAbandon} status={endStatus}");
                return (pre, post);
            }

            // 2) 最后一层通关确认（无传送门）
            bool regularClear = GodWar70.RegularBossRoom(run) && run.B("stage_cleared");
            var challenge = run.JO("challenge")!;
            if (rawTp == 0 && (run.I("floor") >= GodWar70.RoomCount(targetTale.Value, run) || regularClear)
                && !challenge.B("is_challenge_fail"))
            {
                bool wasCleared = run.B("stage_cleared") || run.B("finished");
                run["stage_cleared"] = true;
                run["finished"] = true;
                run["stage_ready"] = false;
                run["portals"] = new JArray();
                run["candidates"] = new JArray();
                if (regularClear) run["regular_boss_cleared"] = true;
                challenge["is_challenge_fail"] = false;
                if (!wasCleared)
                {
                    var (score, coins) = GodWar70.RoomReward(run, stageId);
                    challenge["challenge_score"] = challenge.I("challenge_score") + score;
                    challenge["gain_coin_num"] = challenge.I("gain_coin_num") + coins;
                    run["coin"] = run.I("coin") + coins;
                }
                pre.AddRange(PreSetup());
                if (!wasCleared)
                    realm.Notify(new List<GodWarEv>
                    {
                        new(999999011, 13, new List<int> { 400, 2 }, 2),
                        new(999999012, 33, new List<int> { 400, 2 }, 2),
                        new(999999031, 33, new List<int> { 401, 1 }, 2),
                        new(999999032, 33, new List<int> { 426, 1 }, 2),
                        new(99999999, 18, new List<int>(), 2)
                    }, 0, new List<int>());
                var notices = realm.Post.Select(x => x).ToList();
                realm.Post.Clear();
                var settled = realm.ResetChallenge();
                var rspFields = new JObject
                {
                    ["retcode"] = 0, ["god_war_id"] = GodWar70.GodWarId, ["tale_id"] = targetTale.Value
                };
                foreach (var kv in settled.Properties()) rspFields[kv.Name] = kv.Value.DeepClone();
                post.AddRange(notices);
                post.Add(new GodWarPacket(CmdIds.ResetGodWarChallengeRsp, rspFields));
                post.AddRange(realm.Post);
                foreach (var e in realm.ClearEntries) EnteredOnce.Remove(e);
                if (data.ToString(Newtonsoft.Json.Formatting.None) != before) GodWar70.SaveState(player, data);
                GodWar70.Log.Info($"[GodWar70] stage_end completed tale={targetTale} floor={run.I("floor")} stage={stageId}");
                return (pre, post);
            }

            // 3) 普通层通关 → 传送门切换
            if (run.B("finished") || !run.B("stage_cleared") || (run.JA("portals")?.Count ?? 0) == 0)
                return (pre, post);
            var portals = run.JA("portals")!.Select(x => x.AsI()).ToList();
            int? portal = null;
            if (portals.Contains(rawTp)) portal = rawTp;
            else if (portals.Any(p => GodWar70.TeleportEvent(p) == rawTp)) portal = portals.First(p => GodWar70.TeleportEvent(p) == rawTp);
            else if (rawTp > 300000 && portals.Contains(rawTp - 300000)) portal = rawTp - 300000;
            else if ((targetTale != 30 || run.I("floor") != 16) && (GodWar70.TeleportIds.Contains(rawTp) || rawTp == GodWar70.ShopTeleport)) portal = rawTp;
            if (portal == null) return (pre, post);
            var notices2 = new List<GodWarEv>();
            if (run.I("floor") >= GodWar70.RoomCount(targetTale.Value, run)) return (pre, post);
            if (regularClear) run["regular_boss_cleared"] = true;
            if (!GodWar70.IsShop(run))
            {
                foreach (var avatar in run.JO("challenge")!.JA("avatar_list")!.Select(x => x.O()))
                {
                    var report = avatars.Select(x => x.O()).FirstOrDefault(a => a.I("avatar_id") == avatar.I("avatar_id"));
                    if (report == null) continue;
                    int hp = report.I("hp_percent");
                    if (!report.B("is_die") && hp > 0 && hp <= 100) avatar["hp_percent"] = hp * 100;
                }
            }
            notices2.AddRange(realm.AdvancePortal(portal.Value));
            pre.AddRange(PreSetup());
            realm.Notify(notices2, 0, new List<int>());
            if (data.ToString(Newtonsoft.Json.Formatting.None) != before) GodWar70.SaveState(player, data);
            foreach (var e in realm.PendingEntries) EnteredOnce.Add(e);
            post.AddRange(realm.Post);
            GodWar70.Log.Info($"[GodWar70] stage_end advanced tale={targetTale} -> floor={run.I("floor")} portal={portal}");
            return (pre, post);
        }
    }

    // ============================================================ 装备快照材料叠加（金币/纪念品）

    public static Dictionary<int, int> MaterialOverlay(PlayerInstance player)
    {
        var res = new Dictionary<int, int>();
        var data = GodWar70.LoadState(player);
        if (!data.HasValues) return res;
        var mats = data.JO("materials");
        if (mats != null)
            foreach (var p in mats.Properties())
                if (int.TryParse(p.Name, out int id)) res[id] = p.Value.AsI();
        var runs = data.JO("runs");
        if (runs != null)
            foreach (var p in runs.Properties())
            {
                if (!int.TryParse(p.Name, out int tid)) continue;
                if (!GodWar70.CoinIds.TryGetValue(tid, out int coinId)) continue;
                var run = p.Value.O();
                int val = run.L("room_coin_stage") != 0 ? run.I("room_coin_base", run.I("coin")) : run.I("coin");
                res[coinId] = val;
            }
        return res;
    }
}
