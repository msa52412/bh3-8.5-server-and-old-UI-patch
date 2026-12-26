using KianaBH.GameServer.Game.OpenWorld;
using KianaBH.KcpSharp;
using KianaBH.Proto;
using KianaBH.Util;
using KianaBH.Util.Extensions;

namespace KianaBH.GameServer.Server.Packet.Recv.OpenWorld;

/// <summary>
/// 普通开放世界（非无尽深渊）协议补全，参考 7.0 服务端：
///   4498 GetOpenworldMapReq      —— 进入地图页（缺它 → 点入口一直转圈）
///   4504 ActivateOpenworldMapReq —— 权限激活
///   4500 GetOpenworldStoryReq    —— 剧情列表（全通，解锁剧情门禁）
///   4565 OpenworldChapterGetDataReq —— 开放世界章节数据（801 挂 15 条无尽挑战 = 迪拉克）
///   4575 OpenworldChapterGetShopDataReq —— 章节商店（空货架）
/// </summary>
internal static class OwOpenWorldProtocol
{
    public static readonly Logger Log = new("OpenWorld");

    public static async Task SendProto(Connection connection, int cmdId, Google.Protobuf.IMessage msg)
    {
        var pkt = new BasePacket((ushort)cmdId);
        pkt.SetData(msg);
        await connection.SendPacket(pkt);
    }
}

[Opcode(CmdIds.GetOpenworldMapReq)]
public class HandlerGetOpenworldMapReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = GetOpenworldMapReq.Parser.ParseFrom(data);
        var rsp = OwOpenWorld70.BuildMapRsp(connection.Player, req.MapId);
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.GetOpenworldMapRsp, rsp);
    }
}

[Opcode(CmdIds.ActivateOpenworldMapReq)]
public class HandlerActivateOpenworldMapReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = ActivateOpenworldMapReq.Parser.ParseFrom(data);
        var rsp = new ActivateOpenworldMapRsp
        {
            Retcode = ActivateOpenworldMapRsp.Types.Retcode.Succ,
            MapId = req.MapId,
        };
        OwOpenWorldProtocol.Log.Info($"[OpenWorld] ActivateOpenworldMapReq mapId={req.MapId} -> Succ");
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.ActivateOpenworldMapRsp, rsp);
    }
}

[Opcode(CmdIds.GetOpenworldStoryReq)]
public class HandlerGetOpenworldStoryReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var rsp = new GetOpenworldStoryRsp
        {
            Retcode = GetOpenworldStoryRsp.Types.Retcode.Succ,
            IsAll = true,
        };
        rsp.FinishStoryIdList.AddRange(OwOpenWorld70.AllStoryIds());
        OwOpenWorldProtocol.Log.Info($"[OpenWorld] GetOpenworldStory -> all done, finish={rsp.FinishStoryIdList.Count}");
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.GetOpenworldStoryRsp, rsp);
    }
}

[Opcode(CmdIds.SetOpenworldStoryProgressReq)]
public class HandlerSetOpenworldStoryProgressReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = SetOpenworldStoryProgressReq.Parser.ParseFrom(data);
        var rsp = new SetOpenworldStoryProgressRsp
        {
            Retcode = SetOpenworldStoryProgressRsp.Types.Retcode.Succ,
            StoryId = req.StoryId,
        };
        OwOpenWorldProtocol.Log.Info($"[OpenWorld] SetOpenworldStoryProgressReq story={req.StoryId} progress={req.StoryProgress} -> Succ");
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.SetOpenworldStoryProgressRsp, rsp);
    }
}

[Opcode(CmdIds.TakeOpenworldStoryRewardReq)]
public class HandlerTakeOpenworldStoryRewardReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = TakeOpenworldStoryRewardReq.Parser.ParseFrom(data);
        var rsp = new TakeOpenworldStoryRewardRsp
        {
            Retcode = TakeOpenworldStoryRewardRsp.Types.Retcode.Succ,
            StoryId = req.StoryId,
            IsAcceptFollowStory = req.IsAcceptFollowStory,
        };
        OwOpenWorldProtocol.Log.Info($"[OpenWorld] TakeOpenworldStoryRewardReq story={req.StoryId} follow={req.IsAcceptFollowStory} -> Succ");
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.TakeOpenworldStoryRewardRsp, rsp);
    }
}

[Opcode(CmdIds.TakeOpenworldCycleFinishRewardReq)]
public class HandlerTakeOpenworldCycleFinishRewardReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = TakeOpenworldCycleFinishRewardReq.Parser.ParseFrom(data);
        var rsp = new TakeOpenworldCycleFinishRewardRsp
        {
            Retcode = TakeOpenworldCycleFinishRewardRsp.Types.Retcode.Succ,
            MapId = req.MapId,
            Cycle = req.Cycle,
        };
        OwOpenWorldProtocol.Log.Info($"[OpenWorld] TakeOpenworldCycleFinishRewardReq mapId={req.MapId} cycle={req.Cycle} -> Succ");
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.TakeOpenworldCycleFinishRewardRsp, rsp);
    }
}

[Opcode(CmdIds.GetOpenworldStageReq)]
public class HandlerGetOpenworldStageReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = GetOpenworldStageReq.Parser.ParseFrom(data);
        var rsp = new GetOpenworldStageRsp
        {
            Retcode = GetOpenworldStageRsp.Types.Retcode.Succ,
            MapId = req.MapId,
            MechaLostHpPercent = 0,
            MechaLostSpPercent = 0,
            MapEnergy = 0,
            ScDlcFeverScore = 0,
            ScDlcClimaxScore = 0,
        };
        // 后崩坏书第二章（601）：准备室编队/出击校验会读 avatar_list（队员及血量状态），
        // 之前回空列表会导致 CheckRequiredAvatarHint / CheckAndEnterStage 找不到队员，出击按钮一直灰/点不动。
        if (req.MapId == 601)
        {
            foreach (var avatarId in OwOpenWorld70.ScDlcAvatarIds())
            {
                rsp.AvatarList.Add(new OpenworldStageAvatarInfo
                {
                    AvatarId = avatarId,
                    HpPercent = 100,
                    SpPercent = 100,
                    ReviveTime = 0,
                    LastHpRecoverTime = 0,
                });
            }
        }
        OwOpenWorldProtocol.Log.Info($"[OpenWorld] GetOpenworldStageReq mapId={req.MapId} avatars={rsp.AvatarList.Count} -> Succ");
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.GetOpenworldStageRsp, rsp);
    }
}

[Opcode(CmdIds.OpenworldStageBeginReq)]
public class HandlerOpenworldStageBeginReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = OpenworldStageBeginReq.Parser.ParseFrom(data);
        var rsp = new OpenworldStageBeginRsp
        {
            Retcode = OpenworldStageBeginRsp.Types.Retcode.Succ,
            MapId = req.MapId,
        };
        OwOpenWorldProtocol.Log.Info($"[OpenWorld] OpenworldStageBeginReq mapId={req.MapId} area={req.AreaId} stage={req.StageId} -> Succ");
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.OpenworldStageBeginRsp, rsp);
    }
}

[Opcode(CmdIds.OpenworldStageEndReq)]
public class HandlerOpenworldStageEndReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = OpenworldStageEndReq.Parser.ParseFrom(data);
        var rsp = new OpenworldStageEndRsp
        {
            Retcode = OpenworldStageEndRsp.Types.Retcode.Succ,
            MapId = req.MapId,
            EndStatus = req.EndStatus,
        };
        OwOpenWorldProtocol.Log.Info($"[OpenWorld] OpenworldStageEndReq mapId={req.MapId} area={req.AreaId} -> Succ");
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.OpenworldStageEndRsp, rsp);
        // 7.0apk block7：map 601（后崩坏书第二章）打完一层后补推 GetOpenworldMapRsp
        if (req.MapId == 601)
            await OwOpenWorldProtocol.SendProto(connection, CmdIds.GetOpenworldMapRsp,
                OwOpenWorld70.BuildMapRsp(connection.Player, req.MapId));
    }
}

[Opcode(CmdIds.AcceptOpenworldStoryReq)]
public class HandlerAcceptOpenworldStoryReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = AcceptOpenworldStoryReq.Parser.ParseFrom(data);
        var rsp = new AcceptOpenworldStoryRsp
        {
            Retcode = AcceptOpenworldStoryRsp.Types.Retcode.Succ,
            StoryId = req.StoryId,
        };
        OwOpenWorldProtocol.Log.Info($"[OpenWorld] AcceptOpenworldStoryReq story={req.StoryId} -> Succ");
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.AcceptOpenworldStoryRsp, rsp);
    }
}

[Opcode(CmdIds.OpenworldAcceptNewStoryReq)]
public class HandlerOpenworldAcceptNewStoryReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = OpenworldAcceptNewStoryReq.Parser.ParseFrom(data);
        var rsp = new OpenworldAcceptNewStoryRsp
        {
            Retcode = OpenworldAcceptNewStoryRsp.Types.Retcode.Succ,
            MapId = req.MapId,
        };
        OwOpenWorldProtocol.Log.Info($"[OpenWorld] OpenworldAcceptNewStoryReq mapId={req.MapId} -> Succ");
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.OpenworldAcceptNewStoryRsp, rsp);
    }
}

[Opcode(CmdIds.OpenworldChapterGetDataReq)]
public class HandlerOpenworldChapterGetDataReq : Handler
{
    private static readonly uint[] EndlessChallengeIds =
        { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 };

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = OpenworldChapterGetDataReq.Parser.ParseFrom(data);

        var chapter = new OpenworldChapter
        {
            MapId = req.MapId,
            Fame = 0,
            FameLevel = 1,
            MaxEquipCost = 0,
            MaxRewardTakeNum = 0,
            Challenge = new OpenworldChapterChallenge
            {
                TodayChallengeTimes = 0,
                LastChallengeTime = 0,
            },
        };

        // 801 = ChapterOWEndlessChallenge 表里的 MapID：开放世界无尽挑战（迪拉克之海）
        if (req.MapId == 801u)
        {
            foreach (uint id in EndlessChallengeIds)
            {
                chapter.EndlessChallengeList.Add(new OpenworldChapterEndlessChallenge
                {
                    ChallengeId = id,
                    IsPassed = false,
                    MaxScore = 0,
                });
            }
        }

        var rsp = new OpenworldChapterGetDataRsp
        {
            Retcode = OpenworldChapterGetDataRsp.Types.Retcode.Succ,
            ChapterData = chapter,
        };
        OwOpenWorldProtocol.Log.Info($"[OpenWorld] OpenworldChapterGetDataReq mapId={req.MapId} " +
                                     $"endless={chapter.EndlessChallengeList.Count}");
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.OpenworldChapterGetDataRsp, rsp);
    }
}

[Opcode(CmdIds.OpenworldChapterGetShopDataReq)]
public class HandlerOpenworldChapterGetShopDataReq : Handler
{
    private static readonly HashSet<uint> Logged = new();

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = OpenworldChapterGetShopDataReq.Parser.ParseFrom(data);

        bool first;
        lock (Logged) first = Logged.Add(req.ShopId);
        if (first)
            OwOpenWorldProtocol.Log.Info($"[OpenWorld] OpenworldChapterGetShopDataReq shopId={req.ShopId} (空货架)");

        var rsp = new OpenworldChapterGetShopDataRsp
        {
            Retcode = OpenworldChapterGetShopDataRsp.Types.Retcode.Succ,
            Shop = new OpenworldChapterShop { ShopId = req.ShopId },
        };
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.OpenworldChapterGetShopDataRsp, rsp);
    }
}

[Opcode(CmdIds.ReportOpenworldSpawnPointReq)]
public class HandlerReportOpenworldSpawnPointReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = ReportOpenworldSpawnPointReq.Parser.ParseFrom(data);
        // 7.0apk：保存客户端上报的出生点到地图状态，并原样回显 point_info
        if (!string.IsNullOrEmpty(req.PointInfo))
        {
            var st = OwOpenWorld70.GetState(connection.Player.Data, req.MapId);
            if (st.SpawnPoint != req.PointInfo)
            {
                st.SpawnPoint = req.PointInfo;
                OwOpenWorld70.Save(connection.Player);
            }
        }
        var rsp = new ReportOpenworldSpawnPointRsp
        {
            Retcode = ReportOpenworldSpawnPointRsp.Types.Retcode.Succ,
            MapId = req.MapId,
            PointInfo = req.PointInfo,
        };
        OwOpenWorldProtocol.Log.Info($"[OpenWorld] ReportOpenworldSpawnPointReq mapId={req.MapId} " +
                                     $"point={req.PointInfo} avatars={req.AvatarList.Count} -> Succ");
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.ReportOpenworldSpawnPointRsp, rsp);
    }
}
