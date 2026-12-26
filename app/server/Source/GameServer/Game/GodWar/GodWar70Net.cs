using System.Collections;
using System.Reflection;
using System.Text;
using Google.Protobuf;
using KianaBH.GameServer.Server;
using KianaBH.GameServer.Server.Packet.Recv.OpenWorld;
using KianaBH.KcpSharp;
using KianaBH.Proto;
using Newtonsoft.Json.Linq;

namespace KianaBH.GameServer.Game.GodWar;

/// <summary>proto 消息 &lt;-&gt; JObject 的反射桥（snake_case 字段名 ↔ PascalCase 属性名）。</summary>
public static class GodWarProto
{
    private static string Snake(string pascal)
    {
        var sb = new StringBuilder(pascal.Length + 6);
        for (int i = 0; i < pascal.Length; i++)
        {
            char c = pascal[i];
            if (char.IsUpper(c))
            {
                if (i > 0) sb.Append('_');
                sb.Append(char.ToLowerInvariant(c));
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    private static string Norm(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
            if (c != '_' && char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    private static bool IsMessageType(Type t) => typeof(IMessage).IsAssignableFrom(t);

    private static IEnumerable<PropertyInfo> Props(Type t) => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.GetIndexParameters().Length == 0 && p.Name is not ("Parser" or "Descriptor"));

    public static JObject ToJson(IMessage msg)
    {
        var res = new JObject();
        foreach (var p in Props(msg.GetType()))
        {
            object? v;
            try { v = p.GetValue(msg); } catch { continue; }
            if (v == null) continue;
            res[Snake(p.Name)] = ToToken(v, p.PropertyType);
        }
        return res;
    }

    private static JToken ToToken(object? v, Type declared)
    {
        if (v == null) return JValue.CreateNull();
        if (v is IMessage m) return ToJson(m);
        if (v is string s) return new JValue(s);
        if (v is IEnumerable en)
        {
            var arr = new JArray();
            foreach (var it in en)
                arr.Add(it == null ? JValue.CreateNull() : ToToken(it, it.GetType()));
            return arr;
        }
        if (declared.IsEnum) return new JValue(Convert.ToInt64(v));
        if (v is uint u) return new JValue((long)u);
        if (v is ulong ul) return new JValue(ul);
        if (v is float f) return new JValue(f);
        if (v is double d) return new JValue(d);
        if (v is bool b) return new JValue(b);
        if (v is int i) return new JValue(i);
        if (v is long l) return new JValue(l);
        if (v is ByteString bs) return new JValue(Convert.ToBase64String(bs.ToByteArray()));
        return JToken.FromObject(v);
    }

    private static object ConvertScalar(JToken t, Type target)
    {
        var u = Nullable.GetUnderlyingType(target) ?? target;
        if (u.IsEnum)
        {
            if (t.Type == JTokenType.String)
                return Enum.Parse(u, t.Value<string>()!, true);
            return Enum.ToObject(u, t.Value<long>());
        }
        if (u == typeof(bool)) return t.Value<bool>();
        if (u == typeof(string)) return t.Type == JTokenType.String ? t.Value<string>()! : t.ToString();
        if (u == typeof(int)) return t.Value<int>();
        if (u == typeof(uint)) return (uint)t.Value<long>();
        if (u == typeof(long)) return t.Type == JTokenType.Integer ? t.Value<long>() : (long)t.Value<double>();
        if (u == typeof(ulong)) return (ulong)t.Value<long>();
        if (u == typeof(float)) return (float)t.Value<double>();
        if (u == typeof(double)) return t.Value<double>();
        if (u == typeof(byte[])) return t.Type == JTokenType.String ? Convert.FromBase64String(t.Value<string>()!) : Array.Empty<byte>();
        if (u == typeof(ByteString)) return ByteString.CopyFrom(Convert.FromBase64String(t.Value<string>()!));
        return t.ToObject(u)!;
    }

    public static void Apply(object msg, JObject fields)
    {
        var t = msg.GetType();
        var props = Props(t).ToList();
        foreach (var kv in fields)
        {
            string norm = Norm(kv.Key);
            var prop = props.FirstOrDefault(p => Norm(p.Name) == norm);
            if (prop == null) continue;
            var val = kv.Value;
            if (val == null || val.Type == JTokenType.Null) continue;
            try
            {
                if (val is JObject jo)
                {
                    if (IsMessageType(prop.PropertyType))
                    {
                        var sub = Activator.CreateInstance(prop.PropertyType)!;
                        Apply(sub, jo);
                        prop.SetValue(msg, sub);
                    }
                    continue;
                }
                if (val is JArray ja)
                {
                    var cur = prop.GetValue(msg);
                    if (cur == null) continue;
                    var clear = cur.GetType().GetMethod("Clear", Type.EmptyTypes);
                    clear?.Invoke(cur, null);
                    var add = cur.GetType().GetMethod("Add", new[] { prop.PropertyType.GetGenericArguments()[0] });
                    if (add == null) continue;
                    var elem = prop.PropertyType.GetGenericArguments()[0];
                    foreach (var it in ja)
                    {
                        if (it is JObject ejo && IsMessageType(elem))
                        {
                            var sub = Activator.CreateInstance(elem)!;
                            Apply(sub, ejo);
                            add.Invoke(cur, new[] { sub });
                        }
                        else if (it != null && it.Type != JTokenType.Null)
                        {
                            add.Invoke(cur, new[] { ConvertScalar(it, elem) });
                        }
                    }
                    continue;
                }
                prop.SetValue(msg, ConvertScalar(val, prop.PropertyType));
            }
            catch { /* 忽略单个字段映射失败 */ }
        }
    }
}

/// <summary>往世乐土请求统一入口（对齐 7.0apk godwar70.handle）。</summary>
public static class GodWar70Net
{
    private static readonly HashSet<string> EchoFields = new()
    {
        "god_war_id", "tale_id", "lobby_id", "action_id", "chapter_id", "node_id", "story_id", "goods_idx", "random"
    };

    public static IMessage? BuildPush(int cmdId, JObject fields)
    {
        IMessage? msg = cmdId switch
        {
            CmdIds.GetGodWarRsp => new GetGodWarRsp(),
            CmdIds.GetGodWarRoleRsp => new GetGodWarRoleRsp(),
            CmdIds.GetEquipmentDataRsp => new GetEquipmentDataRsp(),
            CmdIds.SyncGodWarTaleNotify => new SyncGodWarTaleNotify(),
            CmdIds.GodWarEventNotify => new GodWarEventNotify(),
            CmdIds.GetGodWarLobbyRsp => new GetGodWarLobbyRsp(),
            CmdIds.GetGodWarTaleShopRsp => new GetGodWarTaleShopRsp(),
            CmdIds.ResetGodWarChallengeRsp => new ResetGodWarChallengeRsp(),
            CmdIds.GetGodWarTeleportEventRsp => new GetGodWarTeleportEventRsp(),
            CmdIds.SelectGodWarBuffRsp => new SelectGodWarBuffRsp(),
            CmdIds.RefreshGodWarBuffEventRsp => new RefreshGodWarBuffEventRsp(),
            CmdIds.RefreshGodWarTeleportEventRsp => new RefreshGodWarTeleportEventRsp(),
            _ => null
        };
        if (msg == null) return null;
        GodWarProto.Apply(msg, fields);
        // GodWarEventNotify 的 event_type 是普通 int，proto 中为 uint：统一处理已在 Apply 中转换
        return msg;
    }

    public static async Task SendPush(Connection connection, int cmdId, JObject fields)
    {
        var msg = BuildPush(cmdId, fields);
        if (msg == null)
        {
            GodWar70.Log.Warn($"[GodWar70] no push builder for cmd {cmdId}");
            return;
        }
        await OwOpenWorldProtocol.SendProto(connection, cmdId, msg);
    }

    public static async Task Dispatch(Connection connection, int reqCmdId, IMessage reqProto)
    {
        if (connection.Player == null) return;
        var player = connection.Player;
        var req = GodWarProto.ToJson(reqProto);

        int godWarId = req.I("god_war_id");
        if (godWarId == 0) godWarId = GodWar70.GodWarId;

        int rspCmdId;
        IMessage rspMsg;
        switch (reqCmdId)
        {
            case CmdIds.GetGodWarReq: rspCmdId = CmdIds.GetGodWarRsp; rspMsg = new GetGodWarRsp(); break;
            case CmdIds.GetGodWarRoleReq: rspCmdId = CmdIds.GetGodWarRoleRsp; rspMsg = new GetGodWarRoleRsp(); break;
            case CmdIds.GetGodWarLobbyReq: rspCmdId = CmdIds.GetGodWarLobbyRsp; rspMsg = new GetGodWarLobbyRsp(); break;
            case CmdIds.FinishGodWarLobbyActionReq: rspCmdId = CmdIds.FinishGodWarLobbyActionRsp; rspMsg = new FinishGodWarLobbyActionRsp(); break;
            case CmdIds.SwitchGodWarChapterReq: rspCmdId = CmdIds.SwitchGodWarChapterRsp; rspMsg = new SwitchGodWarChapterRsp(); break;
            case CmdIds.SkipGodWarStoryNodeReq: rspCmdId = CmdIds.SkipGodWarStoryNodeRsp; rspMsg = new SkipGodWarStoryNodeRsp(); break;
            case CmdIds.RefreshGodWarTicketReq: rspCmdId = CmdIds.RefreshGodWarTicketRsp; rspMsg = new RefreshGodWarTicketRsp(); break;
            case CmdIds.SelectGodWarChallengeAvatarReq: rspCmdId = CmdIds.SelectGodWarChallengeAvatarRsp; rspMsg = new SelectGodWarChallengeAvatarRsp(); break;
            case CmdIds.ChangeGodWarChallengeSupportAvatarReq: rspCmdId = CmdIds.ChangeGodWarChallengeSupportAvatarRsp; rspMsg = new ChangeGodWarChallengeSupportAvatarRsp(); break;
            case CmdIds.ResetGodWarChallengeReq: rspCmdId = CmdIds.ResetGodWarChallengeRsp; rspMsg = new ResetGodWarChallengeRsp(); break;
            case CmdIds.GetGodWarTeleportEventReq: rspCmdId = CmdIds.GetGodWarTeleportEventRsp; rspMsg = new GetGodWarTeleportEventRsp(); break;
            case CmdIds.RefreshGodWarTeleportEventReq: rspCmdId = CmdIds.RefreshGodWarTeleportEventRsp; rspMsg = new RefreshGodWarTeleportEventRsp(); break;
            case CmdIds.TriggerGodWarEventReq: rspCmdId = CmdIds.TriggerGodWarEventRsp; rspMsg = new TriggerGodWarEventRsp(); break;
            case CmdIds.PredictGodWarEventReq: rspCmdId = CmdIds.PredictGodWarEventRsp; rspMsg = new PredictGodWarEventRsp(); break;
            case CmdIds.SelectGodWarBuffReq: rspCmdId = CmdIds.SelectGodWarBuffRsp; rspMsg = new SelectGodWarBuffRsp(); break;
            case CmdIds.RefreshGodWarBuffEventReq: rspCmdId = CmdIds.RefreshGodWarBuffEventRsp; rspMsg = new RefreshGodWarBuffEventRsp(); break;
            case CmdIds.GetGodWarTaleShopReq: rspCmdId = CmdIds.GetGodWarTaleShopRsp; rspMsg = new GetGodWarTaleShopRsp(); break;
            case CmdIds.BuyGodWarShopGoodsReq: rspCmdId = CmdIds.BuyGodWarShopGoodsRsp; rspMsg = new BuyGodWarShopGoodsRsp(); break;
            case CmdIds.RefreshGodWarShopGoodsReq: rspCmdId = CmdIds.RefreshGodWarShopGoodsRsp; rspMsg = new RefreshGodWarShopGoodsRsp(); break;
            case CmdIds.LevelUpGodWarTalentReq: rspCmdId = CmdIds.LevelUpGodWarTalentRsp; rspMsg = new LevelUpGodWarTalentRsp(); break;
            case CmdIds.AddGodWarRoleRelationExpReq: rspCmdId = CmdIds.AddGodWarRoleRelationExpRsp; rspMsg = new AddGodWarRoleRelationExpRsp(); break;
            case CmdIds.LevelUpGodWarRoleRelationReq: rspCmdId = CmdIds.LevelUpGodWarRoleRelationRsp; rspMsg = new LevelUpGodWarRoleRelationRsp(); break;
            case CmdIds.TakeGodWarRoleRelationLevelRewardReq: rspCmdId = CmdIds.TakeGodWarRoleRelationLevelRewardRsp; rspMsg = new TakeGodWarRoleRelationLevelRewardRsp(); break;
            case CmdIds.TakeGodWarRoleStoryRewardReq: rspCmdId = CmdIds.TakeGodWarRoleStoryRewardRsp; rspMsg = new TakeGodWarRoleStoryRewardRsp(); break;
            default:
                GodWar70.Log.Warn($"[GodWar70] unknown cmd {reqCmdId}");
                return;
        }

        if (godWarId != GodWar70.GodWarId)
        {
            GodWarProto.Apply(rspMsg, new JObject { ["retcode"] = 1, ["god_war_id"] = godWarId });
            await OwOpenWorldProtocol.SendProto(connection, rspCmdId, rspMsg);
            return;
        }

        var data = GodWar70.LoadState(player);
        string before = data.ToString(Newtonsoft.Json.Formatting.None);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var realm = new GodWar70Realm(player, data, req, now);
        var defaults = req.DeepClone().O();
        defaults["god_war_id"] = GodWar70.GodWarId;
        defaults["tale_id"] = realm.TaleId;

        var fields = new JObject { ["retcode"] = 0 };
        foreach (var ef in EchoFields)
            if (defaults[ef] != null) fields[ef] = defaults[ef]!.DeepClone();

        JObject result;
        try
        {
            result = reqCmdId switch
            {
                CmdIds.GetGodWarReq => realm.GetRealm(),
                CmdIds.GetGodWarRoleReq => realm.GetRole(),
                CmdIds.GetGodWarLobbyReq => realm.GetLobby(),
                CmdIds.FinishGodWarLobbyActionReq => realm.FinishLobbyAction(),
                CmdIds.SwitchGodWarChapterReq => realm.SwitchChapter(),
                CmdIds.SkipGodWarStoryNodeReq => realm.SkipStoryNode(),
                CmdIds.RefreshGodWarTicketReq => realm.RefreshTicket(),
                CmdIds.SelectGodWarChallengeAvatarReq => realm.SelectAvatar(),
                CmdIds.ChangeGodWarChallengeSupportAvatarReq => realm.ChangeSupport(),
                CmdIds.ResetGodWarChallengeReq => realm.ResetChallenge(),
                CmdIds.GetGodWarTeleportEventReq => realm.GetTeleport(),
                CmdIds.RefreshGodWarTeleportEventReq => realm.RefreshTeleport(),
                CmdIds.TriggerGodWarEventReq => realm.TriggerEvent(),
                CmdIds.PredictGodWarEventReq => realm.PredictEvent(),
                CmdIds.SelectGodWarBuffReq => realm.SelectBuff(),
                CmdIds.RefreshGodWarBuffEventReq => realm.RefreshBuff(),
                CmdIds.GetGodWarTaleShopReq => realm.GetShop(),
                CmdIds.BuyGodWarShopGoodsReq => realm.BuyGoods(),
                CmdIds.RefreshGodWarShopGoodsReq => realm.RefreshShop(),
                CmdIds.LevelUpGodWarTalentReq => realm.LevelTalent(),
                CmdIds.AddGodWarRoleRelationExpReq => realm.AddRelationExp(),
                CmdIds.LevelUpGodWarRoleRelationReq => realm.LevelRelation(),
                CmdIds.TakeGodWarRoleRelationLevelRewardReq => realm.TakeRelationReward(),
                CmdIds.TakeGodWarRoleStoryRewardReq => realm.TakeStoryReward(),
                _ => new JObject { ["retcode"] = 1 }
            };
        }
        catch (Exception ex)
        {
            GodWar70.Log.Error($"[GodWar70] handle {reqCmdId} error: {ex}");
            result = new JObject { ["retcode"] = 1 };
        }

        foreach (var kv in result.Properties())
            fields[kv.Name] = kv.Value.DeepClone();

        // 写入变更的存档（一致于 7.0apk：先更新状态再发包）
        if (fields.I("retcode") == 0)
        {
            string after = data.ToString(Newtonsoft.Json.Formatting.None);
            if (after != before) GodWar70.SaveState(player, data);
            foreach (var e in realm.ClearEntries) GodWar70Realm.RemoveEnteredOnce(e);
            foreach (var e in realm.PendingEntries) GodWar70Realm.AddEnteredOnce(e);
        }

        foreach (var p in realm.Pre) await SendPush(connection, p.CmdId, p.Fields);
        GodWarProto.Apply(rspMsg, fields);
        await OwOpenWorldProtocol.SendProto(connection, rspCmdId, rspMsg);
        if (fields.I("retcode") == 0)
            foreach (var p in realm.Post) await SendPush(connection, p.CmdId, p.Fields);
    }
}
