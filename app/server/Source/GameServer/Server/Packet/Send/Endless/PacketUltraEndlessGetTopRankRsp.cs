using KianaBH.GameServer.Game.Abyss;
using KianaBH.GameServer.Game.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Endless;

public class PacketUltraEndlessGetTopRankRsp : BasePacket
{
    public PacketUltraEndlessGetTopRankRsp(PlayerInstance player, uint scheduleId) : base(CmdIds.UltraEndlessGetTopRankRsp)
    {
        // 期号必须和 5203 下发的那个一致（请求里是 0 时用实际生效期号），否则客户端字典 key 对不上、页面空白
        uint effectiveSchedule = scheduleId != 0u ? scheduleId : UltraEndlessState.EffectiveScheduleId;
        uint score = UltraEndlessState.Get(player.Data.Uid).TotalScore();

        var proto = new UltraEndlessGetTopRankRsp
        {
            ScheduleId = effectiveSchedule,
            RankData = new RankShowData
            {
                // 写死 true 客户端会认为排行榜功能关闭、整页不画
                IsFeatureClosed = false,
                MyRank = 1,
                MyRankType = 1,
                MyScore = score,
                RankList =
                {
                    new UserRankData
                    {
                        Uid = (uint)player.Data.Uid,
                        NickName = player.Data.Name,
                        Rank = 1,
                        Score = score,
                        CustomHeadId = (uint)player.Data.HeadIcon,
                        FrameId = (uint)player.Data.HeadFrame,
                    }
                }
            },
        };

        SetData(proto);
    }
}
