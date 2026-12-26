using KianaBH.Data;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Story;

/// <summary>
/// 231 / 232 —— 编年史（ExtraStory / 特殊剧情）主数据。
///
/// 8.5 原来用一段硬编码 blob（来自 9.2 KianaBH）：只含 101~114 共 14 章，
/// 缺了 7.0 会按表全量下发的 1~13 章（轩辕/蚩尤/樱色轮回/永世回忆/梦境/卡莲幻想/被遗忘者/双子梦/后崩等），
/// minPlayerLevel 也照抄了表里的 24~60。这里改成与 7.0 一致：从
/// ExtraStoryChapter / ExtraStoryArea / ExtraStoryAct 三张表全量构造（27 章 / 57 区域 / 120 act），
/// MinPlayerLevel 设为 0，时间窗统一放开；已领奖励列表保留原 blob 口径（剧情线 1~7 + 全部 act 强化奖励），
/// 避免改动后新增红点。
/// </summary>
public class PacketGetExtraStoryDataRsp : BasePacket
{
    /// <summary>与 8.5 原 blob 一致的时间窗（0 ~ 2027-12-16）。</summary>
    public const uint BeginTime = 0u;
    public const uint EndTime = 1829105376u;

    public PacketGetExtraStoryDataRsp() : base(CmdIds.GetExtraStoryDataRsp)
    {
        var proto = new GetExtraStoryDataRsp
        {
            Retcode = GetExtraStoryDataRsp.Types.Retcode.Succ,
            IsDynamicHardLv = true,
            IsOpenEnhance = true,
        };

        // 剧情线（1~7）奖励已领，与 8.5 原 blob 一致
        for (uint line = 1; line <= 7; line++) proto.TakenRewardLineIdList.Add(line);

        var areasByChapter = GameData.ExtraStoryAreaData.Values
            .GroupBy(a => a.ChapterId)
            .ToDictionary(g => g.Key, g => g.OrderBy(a => a.AreaId).ToList());
        var actsByArea = GameData.ExtraStoryActData.Values
            .GroupBy(a => a.AreaId)
            .ToDictionary(g => g.Key, g => g.OrderBy(a => a.ActId).ToList());

        foreach (var ch in GameData.ExtraStoryChapterData.Values.OrderBy(c => c.ChapterId))
        {
            var chapter = new ExtraStoryChapter
            {
                ChapterId = ch.ChapterId,
                MinPlayerLevel = 0u,
                BeginTime = BeginTime,
                EndTime = EndTime,
                IsNeedKey = false,
            };

            if (areasByChapter.TryGetValue(ch.ChapterId, out var areas))
            {
                foreach (var ar in areas)
                {
                    var area = new ExtraStoryArea
                    {
                        AreaId = ar.AreaId,
                        BeginTime = BeginTime,
                        EndTime = EndTime,
                    };

                    if (actsByArea.TryGetValue(ar.AreaId, out var acts))
                    {
                        foreach (var ac in acts)
                        {
                            area.ActList.Add(new ExtraStoryAct
                            {
                                ActId = ac.ActId,
                                BeginTime = BeginTime,
                                EndTime = EndTime,
                            });
                            proto.TakenEnhanceRewardActIdList.Add(ac.ActId);
                        }
                    }

                    chapter.AreaList.Add(area);
                }
            }

            proto.ChapterList.Add(chapter);
        }

        SetData(proto);
    }
}
