using Google.Protobuf.Collections;
using KianaBH.Data;
using KianaBH.GameServer.Game.Activity;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Activity;

/// <summary>
/// 4005 / 4006 —— 通用活动主数据。
/// 参考 7.0：按请求里的 activity_id 一一回复；
///   * ScheduleId 必须与 4004 排期里的 schedule_id 对应（GeneralActivityService 同源）；
///   * ActivityStage.StageGroupScheduleList 用 GeneralActivityStageGroup.json 填，
///     活动页（如「小队联机」）靠它判断「准备中 / 进行中」；
///   * 顺带把同一份排期填进 ScheduledMapSite（部分活动页读它）。
/// </summary>
public class PacketGeneralActivityGetMainInfoRsp : BasePacket
{
    public PacketGeneralActivityGetMainInfoRsp(RepeatedField<uint> ActivityIdList, uint playerLevel = 0u)
        : base(CmdIds.GeneralActivityGetMainInfoRsp)
    {
        uint begin = GeneralActivityService.BeginTime;
        uint end = GeneralActivityService.EndTime;

        var proto = new GeneralActivityGetMainInfoRsp
        {
            Retcode = GeneralActivityGetMainInfoRsp.Types.Retcode.Succ,
        };

        foreach (uint activityId in ActivityIdList)
        {
            var activity = new GeneralActivity
            {
                GeneralBasicInfo = new GeneralActivityBasicInfo
                {
                    ActivityId = activityId,
                    ScheduleId = GeneralActivityService.ScheduleIdOf(activityId, playerLevel),
                    CurScore = 0u,
                },
                ActivityStage = new GeneralActivityStage
                {
                    EnterTimes = 1u,
                    ExchangeTimes = 1u,
                },
            };

            if (GameData.GeneralActivityStageGroupData.TryGetValue((int)activityId, out var groups) && groups != null)
            {
                foreach (var g in groups)
                {
                    activity.ActivityStage.StageGroupScheduleList.Add(new GeneralActivityStageGroupScheduleInfo
                    {
                        StageGroupId = g.StageGroupId,
                        BeginTime = begin,
                        EndTime = end,
                    });
                }

                if (activity.ActivityStage.StageGroupScheduleList.Count > 0)
                {
                    activity.ScheduledMapSite = new ScheduledMapSiteActivity();
                    foreach (var info in activity.ActivityStage.StageGroupScheduleList)
                    {
                        activity.ScheduledMapSite.StageGroupScheduleList.Add(new GeneralActivityStageGroupScheduleInfo
                        {
                            StageGroupId = info.StageGroupId,
                            BeginTime = info.BeginTime,
                            EndTime = info.EndTime,
                        });
                    }
                }
            }

            proto.ActivityList.Add(activity);
        }

        SetData(proto);
    }
}
