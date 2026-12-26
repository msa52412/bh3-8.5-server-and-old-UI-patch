using KianaBH.GameServer.Game.Abyss;
using KianaBH.GameServer.Game.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Endless;

public class PacketGetEndlessStatusRsp : BasePacket
{
    private static readonly int[] AllTypes =
    {
        OwEndlessConfig.TypeOpenworld,
        OwEndlessConfig.TypeQuantum,
        OwEndlessConfig.TypeUltra,
        OwEndlessConfig.TypeGreedy
    };

    public PacketGetEndlessStatusRsp(PlayerInstance player) : base(CmdIds.GetEndlessStatusRsp)
    {
        var data = player.Data;
        int selected = OwEndlessConfig.SelectedType;
        if (selected < OwEndlessConfig.TypeNormal || selected > OwEndlessConfig.TypeFront)
            selected = OwEndlessConfig.TypeOpenworld;

        var proto = new GetEndlessStatusRsp
        {
            Retcode = GetEndlessStatusRsp.Types.Retcode.Succ,
            // 线值必须用数值强转：客户端 proto.EndlessType 是 0..6，
            // 而 8.5 服务端枚举只保留了 3 个名字（Ultra 在服务端是 1，客户端是 4）。
            SelectedEndlessType = (uint)selected,
            CurStatus = new EndlessStatus
            {
                EndlessType = (EndlessType)selected,
                BeginTime = OwEndlessConfig.PeriodBegin,
                EndTime = OwEndlessConfig.PeriodEnd,
                CloseTime = OwEndlessConfig.PeriodClose,
                CanJoinIn = true
            }
        };

        // 其它深渊独立挂到列表，各自状态互不影响。
        foreach (int t in AllTypes)
        {
            if (t == selected) continue;
            uint groupLevel = t switch
            {
                OwEndlessConfig.TypeUltra => UltraTuning.ResolveGroupLevel((uint)data.Abyss.GroupLevel),
                _ => (uint)OwEndlessConfig.DefaultGroupLevel(t)
            };
            proto.NextStatusList.Add(new EndlessStatus
            {
                EndlessType = (EndlessType)t,
                BeginTime = OwEndlessConfig.PeriodBegin,
                EndTime = OwEndlessConfig.PeriodEnd,
                CloseTime = OwEndlessConfig.PeriodClose,
                CanJoinIn = true,
                GroupLevel = groupLevel,
                ProgressOrScore = 0u
            });
        }

        SetData(proto);
    }
}
