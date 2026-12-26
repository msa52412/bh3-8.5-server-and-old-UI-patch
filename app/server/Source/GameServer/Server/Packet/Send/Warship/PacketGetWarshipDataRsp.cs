using KianaBH.Data;
using KianaBH.Database.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Warship;

public class PacketGetWarshipDataRsp : BasePacket
{
    public PacketGetWarshipDataRsp(uint uid) : base(CmdIds.GetWarshipDataRsp)
    {
        // 舰桥天气/设置按玩家读 WarshipSettings 表（新舰桥默认值跟随 GM 的 weather.json），
        // 不再写死 IsWeatherFixed=false / WeatherIdx=ThemeTagList[0]（ThemeTagList 不是天气 id）
        WarshipSettingsData scheme = WarshipSettings.GetOrCreate(uid);
        var proto = new GetWarshipDataRsp
        {
            IsAll = true,
            WarshipList =
            {
                GameData.EntryThemeData.Values
                .Select(theme =>
                {
                    WarshipThemeSetting stored = WarshipSettings.Ensure(scheme, theme.SpaceShipConfigId);
                    return new WarshipThemeData
                    {
                        WarshipId = theme.SpaceShipConfigId,
                        BgmPlayMode = stored.BgmPlayMode,
                        IsWeatherFixed = stored.IsWeatherFixed,
                        WeatherIdx = stored.WeatherIdx,
                        ComponentList =
                        {
                            theme.ThemeBgmConfigList.Count > 0
                                ? new List<WarshipComponent>
                                {
                                    new()
                                    {
                                        ComponentId = theme.ThemeBgmConfigList[0],
                                        Type = 2
                                    }
                                }
                                : new List<WarshipComponent>()
                        }
                    };
                })
            }
        };
        SetData(proto);
    }
}
