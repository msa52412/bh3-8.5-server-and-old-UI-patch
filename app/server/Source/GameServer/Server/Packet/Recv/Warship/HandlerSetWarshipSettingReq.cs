using KianaBH.Database.Player;
using KianaBH.GameServer.Server.Packet.Send.Warship;
using KianaBH.Proto;
using KianaBH.Util;

namespace KianaBH.GameServer.Server.Packet.Recv.Warship;

/// <summary>
/// 舰桥设置（SetWarshipSettingReq，5460）—— 主界面右上角「实时天气」开关走的就是这里。
///
/// setting_type 只有两种，别混着写：
///   1 BGM_PLAY_MODE -> bgm_play_mode
///   2 BGM_WEATHER   -> is_weather_fixed + weather_idx
/// 落 WarshipSettings 表；回包后再推一份 GetWarshipDataRsp 让界面立刻刷新。
/// </summary>
[Opcode(CmdIds.SetWarshipSettingReq)]
public class HandlerSetWarshipSettingReq : Handler
{
    private static readonly Logger Log = new("Warship");

    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = SetWarshipSettingReq.Parser.ParseFrom(data);
        uint uid = (uint)connection.Player!.Data.Uid;

        WarshipThemeSetting theme = WarshipSettings.SetSetting(uid, req.WarshipId, req.SettingType,
            (uint)req.BgmPlayMode, req.IsWeatherFixed, req.WeatherIdx);

        Log.Info($"[Warship] 设置 uid={uid} warship={req.WarshipId} type={req.SettingType}" +
                 $" -> bgm={theme.BgmPlayMode} weatherFixed={theme.IsWeatherFixed} weatherIdx={theme.WeatherIdx}");

        await connection.SendPacket(CmdIds.SetWarshipSettingRsp);
        await connection.SendPacket(new PacketGetWarshipDataRsp(uid));
    }
}
