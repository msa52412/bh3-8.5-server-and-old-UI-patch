using KianaBH.GameServer.Game.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Player;

public class PacketGetMainDataRsp : BasePacket
{
    public PacketGetMainDataRsp(PlayerInstance player) : base(CmdIds.GetMainDataRsp)
    {
        SetData(player.ToProto());
    }

    public PacketGetMainDataRsp(GetMainDataRsp proto) : base(CmdIds.GetMainDataRsp)
    {
        SetData(proto);
    }

    public PacketGetMainDataRsp(uint FirstAvatarId, uint SecondAvatarId) : base(CmdIds.GetMainDataRsp)
    {
        var proto = new GetMainDataRsp
        {
            WarshipAvatar = new WarshipAvatarData
            {
                WarshipFirstAvatarId = FirstAvatarId,
                WarshipSecondAvatarId = SecondAvatarId,
            },
            TypeList = { 35 },
        };

        SetData(proto);
    }

    public PacketGetMainDataRsp(PlayerInstance player, uint warshipId) : base(CmdIds.GetMainDataRsp)
    {
        // 切舰桥时回包的 WarshipTheme 也要带上天气字段（读 WarshipSettings），
        // 只设 WarshipId 会让客户端把 IsWeatherFixed 读成 false（切一次就变回实时天气）
        var proto = new GetMainDataRsp
        {
            WarshipTheme = KianaBH.Database.Player.WarshipSettings.ThemeOf((uint)player.Data.Uid, warshipId),
            TypeList = { 35 },
        };

        SetData(proto);
    }
}
