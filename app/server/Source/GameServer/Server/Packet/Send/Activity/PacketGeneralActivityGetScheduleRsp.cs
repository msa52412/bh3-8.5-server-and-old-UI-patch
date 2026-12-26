using KianaBH.GameServer.Game.Activity;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Activity;

public class PacketGeneralActivityGetScheduleRsp : BasePacket
{
    public PacketGeneralActivityGetScheduleRsp(uint playerLevel = 0u) : base(CmdIds.GeneralActivityGetScheduleRsp)
    {
        uint begin = GeneralActivityService.BeginTime;
        uint end = GeneralActivityService.EndTime;
        uint settle = GeneralActivityService.SettleTime;

        var proto = new GeneralActivityGetScheduleRsp
        {
            Retcode = GeneralActivityGetScheduleRsp.Types.Retcode.Succ,
        };

        var ids = GeneralActivityService.TargetActivityIds(playerLevel);
        uint scheduleId = 1u;
        foreach (uint id in ids)
        {
            proto.ScheduleList.Add(new GeneralActivityScheduleInfo
            {
                ActivityId = id,
                ScheduleId = scheduleId++,
                ShowTime = begin,
                BeginTime = begin,
                EndTime = end,
                SettleTime = settle,
                BeginDayTime = 0u,
                EndDayTime = GeneralActivityService.DayWindowSeconds,
                LeftTimes = 1u,
            });
        }

        SetData(proto);
    }
}
