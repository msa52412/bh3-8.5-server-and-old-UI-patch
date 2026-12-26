using KianaBH.GameServer.Game.Abyss;
using KianaBH.Proto;
using KianaBH.Util;
using KianaBH.Util.Extensions;

namespace KianaBH.GameServer.Server.Packet.Recv.OpenWorld;

internal static class OwEndlessProtocol
{
    public static readonly Logger Log = new("Abyss");

    public static int ResolveOldAbyssType(EndlessType t, int fallback = OwEndlessConfig.TypeOpenworld)
    {
        int v = (int)t;
        return v == OwEndlessConfig.TypeOpenworld || v == OwEndlessConfig.TypeQuantum ? v : fallback;
    }

    public static int SelectedOldType
    {
        get
        {
            int t = OwEndlessConfig.SelectedType;
            return t == OwEndlessConfig.TypeQuantum ? t : OwEndlessConfig.TypeOpenworld;
        }
    }

    public static async Task SendProto(Connection connection, int cmdId, Google.Protobuf.IMessage msg)
    {
        var pkt = new KianaBH.KcpSharp.BasePacket((ushort)cmdId);
        pkt.SetData(msg);
        await connection.SendPacket(pkt);
    }
}

[Opcode(CmdIds.GetOpenworldEndlessStageInnerDataReq)]
public class HandlerGetOpenworldEndlessStageInnerDataReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = GetOpenworldEndlessStageInnerDataReq.Parser.ParseFrom(data);
        uint areaId = req.AreaId;
        int type = OwEndlessProtocol.SelectedOldType;
        var uid = connection.Player.Data.Uid;

        var rsp = new GetOpenworldEndlessStageInnerDataRsp
        {
            Retcode = GetOpenworldEndlessStageInnerDataRsp.Types.Retcode.Succ
        };

        var battles = OwEndlessTables.BattleAreas.Where(r => r.AreaId == (int)areaId).OrderBy(r => r.BattleID).ToList();
        var state = OwEndlessState.Find(uid, type);
        var gearSnap = new Dictionary<uint, uint>();
        if (state != null)
        {
            lock (state.Gate) gearSnap = new Dictionary<uint, uint>(state.BattleGear);
        }
        foreach (var row in battles)
        {
            var b = new OpenworldEndlessBattle { BattleId = (uint)row.BattleID };
            if (gearSnap.TryGetValue((uint)row.BattleID, out uint gear)) b.SceneGear = gear;
            rsp.BattleList.Add(b);
        }

        var items = OwEndlessItems.Get(uid, type);
        OwEndlessItems.FillInnerRsp(items, rsp, areaId);

        OwEndlessProtocol.Log.Info($"[Abyss] StageInner type={type} area={areaId} battles={rsp.BattleList.Count} " +
                                   $"effect={rsp.EffectItemList.Count} traps={rsp.BattleList.Sum(b => b.TrapList.Count)}");
        await OwEndlessProtocol.SendProto(connection, CmdIds.GetOpenworldEndlessStageInnerDataRsp, rsp);
    }
}

[Opcode(CmdIds.FinishOpenworldEndlessMonsterGroupReq)]
public class HandlerFinishOpenworldEndlessMonsterGroupReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = FinishOpenworldEndlessMonsterGroupReq.Parser.ParseFrom(data);
        var pd = connection.Player.Data;
        int type = OwEndlessProtocol.ResolveOldAbyssType(req.Type, OwEndlessProtocol.SelectedOldType);
        var (state, splits) = OwEndlessState.Ensure(pd.Uid, type);

        uint groupId;
        bool isBoss;
        int bossLayer;
        uint[] newlyFinished;
        uint oldScore, newScore, maxScore, nextGroup, groupLevel, gain, battleConfigId;
        uint[] finished;
        Dictionary<uint, uint> progressSnap;
        Dictionary<uint, uint> partialSnap;
        uint monsterProgress;
        bool validGroup;

        lock (state.Gate)
        {
            groupId = req.GroupId != 0u ? req.GroupId : state.CurGroupId;
            if (groupId == 0u && splits.Length > 0)
                groupId = OwEndlessConfig.ReportedGroupId(type, state.BattleConfigId, splits[Math.Min(state.SplitIndex, splits.Length - 1)]);

            oldScore = state.Score;
            battleConfigId = state.BattleConfigId;
            // 对齐 7.0：不在当前配置合法组里的 group_id 直接回 Fail
            validGroup = OwEndlessConfig.IsValidGroup(type, battleConfigId, groupId);
            if (validGroup)
            {
                gain = state.Advance(type, battleConfigId, splits, groupId, req.ExtraScore, req.QuantumMonsterProgress,
                    out isBoss, out bossLayer, out newlyFinished, out nextGroup);
            }
            else
            {
                gain = 0u; isBoss = false; bossLayer = -1; newlyFinished = [];
                nextGroup = state.CurGroupId;
            }
            newScore = state.Score;
            maxScore = state.MaxScore;
            finished = state.FinishedGroups.ToArray();
            progressSnap = new Dictionary<uint, uint>(state.GroupProgress);
            partialSnap = new Dictionary<uint, uint>(state.PartialProgress);
            groupLevel = state.GroupLevel;
            nextGroup = state.CurGroupId;
            monsterProgress = state.MonsterProgress;
        }

        if (!validGroup)
        {
            var badRsp = new FinishOpenworldEndlessMonsterGroupRsp
            {
                Retcode = FinishOpenworldEndlessMonsterGroupRsp.Types.Retcode.Fail,
                GroupId = groupId,
                BattleId = req.BattleId,
                TransactionStr = req.TransactionStr,
                Type = (EndlessType)type
            };
            OwEndlessProtocol.Log.Info($"[Abyss] FinishGroup reject type={type} group={groupId} invalid group");
            await OwEndlessProtocol.SendProto(connection, CmdIds.FinishOpenworldEndlessMonsterGroupRsp, badRsp);
            return;
        }

        var rsp = new FinishOpenworldEndlessMonsterGroupRsp
        {
            Retcode = FinishOpenworldEndlessMonsterGroupRsp.Types.Retcode.Succ,
            GroupId = groupId,
            Score = newScore,
            OldScore = oldScore,
            BattleId = req.BattleId,
            TransactionStr = req.TransactionStr,
            IsBoss = isBoss,
            GroupLevel = groupLevel,
            Type = (EndlessType)type,
            IsSkipLevel = req.IsSkipLevel,
            FinalBossId = req.FinalBossId
        };
        foreach (uint gid in finished) rsp.FinishMonsterGroupList.Add(gid);

        if (type == OwEndlessConfig.TypeQuantum)
        {
            rsp.QuantumEndless = new QuantumEndless
            {
                CurMonsterGroup = nextGroup,
                MonsterProgress = monsterProgress,
                FinishMonsterNum = (uint)finished.Length
            };
        }

        foreach (var grp in OwEndlessState.BuildGroupList(type, battleConfigId, nextGroup, monsterProgress, finished, true, progressSnap, partialSnap))
            rsp.MonsterGroupList.Add(grp);

        OwEndlessProtocol.Log.Info($"[Abyss] FinishGroup type={type} group={groupId} boss={isBoss} layer={bossLayer} " +
                                   $"extra={req.ExtraScore} qprog={req.QuantumMonsterProgress} gain={gain} score={oldScore}->{newScore} next={nextGroup} " +
                                   $"qcur={monsterProgress} newly={newlyFinished.Length} finished={finished.Length}/{splits.Length} " +
                                   $"groups={rsp.MonsterGroupList.Count} battle={req.BattleId}");

        await OwEndlessProtocol.SendProto(connection, CmdIds.FinishOpenworldEndlessMonsterGroupRsp, rsp);

        var notify = new OpenworldEndlessPlayerUpdateNotify
        {
            Type = (EndlessType)type,
            PlayerData = new OpenworldEndlessPlayer
            {
                Uid = (uint)pd.Uid,
                Score = newScore,
                MaxScore = maxScore,
                ScoreTime = (uint)Extensions.GetUnixSec(),
                GroupLevel = groupLevel,
                RewardProgress = 0u,
                UnfinishedMonsterMaxProgress = 0u,
                GreedyMaxFinishFloor = 0u
            },
            BriefData = new PlayerFriendBriefData
            {
                Uid = (uint)pd.Uid,
                Nickname = pd.Name ?? "",
                Level = (uint)pd.Level,
                AvatarId = (uint)(pd.AssistantAvatarId != 0 ? pd.AssistantAvatarId : 101),
                CustomHeadId = (uint)pd.HeadIcon,
                FrameId = (uint)pd.HeadFrame,
                MpLevel = 0u,
                OnlineStatus = 1u
            }
        };
        await OwEndlessProtocol.SendProto(connection, CmdIds.OpenworldEndlessPlayerUpdateNotify, notify);
        OwEndlessState.Persist();
    }
}

[Opcode(CmdIds.SetOpenworldEndlessMonsterGroupProgressReq)]
public class HandlerSetOpenworldEndlessMonsterGroupProgressReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = SetOpenworldEndlessMonsterGroupProgressReq.Parser.ParseFrom(data);
        int type = OwEndlessProtocol.ResolveOldAbyssType(req.Type, OwEndlessProtocol.SelectedOldType);
        var (state, _) = OwEndlessState.Ensure(connection.Player.Data.Uid, type);

        // 对齐 7.0：group_id 不在当前配置的合法组里回 GROUP_ERROR(2)，不落进度
        uint cfgId;
        lock (state.Gate) cfgId = state.BattleConfigId;
        if (!OwEndlessConfig.IsValidGroup(type, cfgId, req.GroupId))
        {
            var bad = new SetOpenworldEndlessMonsterGroupProgressRsp
            {
                Retcode = SetOpenworldEndlessMonsterGroupProgressRsp.Types.Retcode.GroupError,
                Type = (EndlessType)type
            };
            OwEndlessProtocol.Log.Info($"[Abyss] SetGroupProgress reject type={type} group={req.GroupId} invalid group");
            await OwEndlessProtocol.SendProto(connection, CmdIds.SetOpenworldEndlessMonsterGroupProgressRsp, bad);
            return;
        }

        uint progress = Math.Min(req.Progress, 10000u);
        uint oldProgress, stored;
        int code;
        lock (state.Gate)
        {
            oldProgress = state.SetGroupProgress(req.GroupId, progress, out code, out stored);
        }

        var rsp = new SetOpenworldEndlessMonsterGroupProgressRsp
        {
            Retcode = (SetOpenworldEndlessMonsterGroupProgressRsp.Types.Retcode)code,
            Type = (EndlessType)type
        };
        rsp.MonsterGroupList.Add(new OpenworldEndlessMonsterGroup
        {
            GroupId = req.GroupId,
            Progress = stored,
            OldProgress = oldProgress
        });

        OwEndlessProtocol.Log.Info($"[Abyss] SetGroupProgress type={type} group={req.GroupId} {oldProgress}->{progress} code={code} stored={stored}");
        await OwEndlessProtocol.SendProto(connection, CmdIds.SetOpenworldEndlessMonsterGroupProgressRsp, rsp);
        OwEndlessState.Persist();
    }
}

[Opcode(CmdIds.OpenworldEndlessBattleBeginReq)]
public class HandlerOpenworldEndlessBattleBeginReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = OpenworldEndlessBattleBeginReq.Parser.ParseFrom(data);
        // 优先用请求自带的 type；为 0 或非旧深渊时跟随当前选择的模式
        int type = OwEndlessProtocol.ResolveOldAbyssType(req.Type, OwEndlessProtocol.SelectedOldType);
        uint uid = (uint)connection.Player.Data.Uid;

        var (state, _) = OwEndlessState.Ensure(connection.Player.Data.Uid, type);
        bool validGroup;
        lock (state.Gate)
        {
            // 对齐 7.0：请求带 monster_group_id 时必须属于当前配置合法组，否则回 Fail
            validGroup = req.MonsterGroupId == 0u
                         || OwEndlessConfig.IsValidGroup(type, state.BattleConfigId, req.MonsterGroupId);
            if (validGroup)
            {
                if (req.BattleId != 0u) state.LastBattleId = req.BattleId;
                if (req.GroupLevel != 0u) state.GroupLevel = req.GroupLevel;
                // 玩家可能从任一可挑战组进入：把光标对齐到本次请求的组（未完成时）
                if (req.MonsterGroupId != 0u && !state.FinishedGroups.Contains(req.MonsterGroupId))
                    state.CurGroupId = req.MonsterGroupId;
            }
        }
        if (!validGroup)
        {
            OwEndlessProtocol.Log.Info($"[Abyss] BattleBegin reject type={type} group={req.MonsterGroupId} invalid group");
            await OwEndlessProtocol.SendProto(connection, CmdIds.OpenworldEndlessBattleBeginRsp,
                new OpenworldEndlessBattleBeginRsp { Retcode = OpenworldEndlessBattleBeginRsp.Types.Retcode.Fail });
            return;
        }

        var items = OwEndlessItems.Get(connection.Player.Data.Uid, type);
        lock (items.Gate)
        {
            if (req.BattleId != 0u)
            {
                items.LastBattleId = req.BattleId;
                var row = OwEndlessTables.BattleAreas.FirstOrDefault(r => r.BattleID == (int)req.BattleId);
                if (row != null) items.LastAreaId = (uint)row.AreaId;
            }
        }

        OwEndlessProtocol.Log.Info($"[Abyss] BattleBegin type={type} battle={req.BattleId} group={req.MonsterGroupId} " +
                                   $"layer={req.LayerNumber} reqType={(int)req.Type} uid={uid}");
        await OwEndlessProtocol.SendProto(connection, CmdIds.OpenworldEndlessBattleBeginRsp,
            new OpenworldEndlessBattleBeginRsp { Retcode = OpenworldEndlessBattleBeginRsp.Types.Retcode.Succ });
        OwEndlessState.Persist();
    }
}

[Opcode(CmdIds.OpenworldEndlessBattleEndReq)]
public class HandlerOpenworldEndlessBattleEndReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = OpenworldEndlessBattleEndReq.Parser.ParseFrom(data);
        int type = OwEndlessProtocol.ResolveOldAbyssType(req.Type, OwEndlessProtocol.SelectedOldType);
        if (connection.Player != null && req.MonsterGroupId != 0u)
        {
            var (state, _) = OwEndlessState.Ensure(connection.Player.Data.Uid, type);
            bool validGroup;
            lock (state.Gate) validGroup = OwEndlessConfig.IsValidGroup(type, state.BattleConfigId, req.MonsterGroupId);
            if (!validGroup)
            {
                OwEndlessProtocol.Log.Info($"[Abyss] BattleEnd reject type={type} group={req.MonsterGroupId} invalid group");
                await OwEndlessProtocol.SendProto(connection, CmdIds.OpenworldEndlessBattleEndRsp,
                    new OpenworldEndlessBattleEndRsp { Retcode = OpenworldEndlessBattleEndRsp.Types.Retcode.Fail });
                return;
            }
        }
        OwEndlessProtocol.Log.Info($"[Abyss] BattleEnd type={type} battle={req.BattleId} group={req.MonsterGroupId} layer={req.LayerNumber}");
        await OwEndlessProtocol.SendProto(connection, CmdIds.OpenworldEndlessBattleEndRsp,
            new OpenworldEndlessBattleEndRsp { Retcode = OpenworldEndlessBattleEndRsp.Types.Retcode.Succ });
    }
}
