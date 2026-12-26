using KianaBH.Data.Models.Sdk;
using KianaBH.Util;
using Microsoft.AspNetCore.Mvc;

namespace KianaBH.SdkServer.Handlers.Sdk;

/// <summary>
/// 实时天气接口（客户端 IsWeatherFixed=false 时才会来拉）。
/// 数据来自 WeatherTuning（Config\Data\weather.json，GM 面板「舰桥天气」控制）：
///   lock = 24 小时固定同一个 condition / 温度
///   auto = 按地区/本机 IP 查真实天气，逐小时映射成客户端 WeatherType
/// 以前这里写死 Condition=3 / Temp=21 / Hour=1..24，现在与 7.0 一致从当前小时开始共 24 条。
/// </summary>
[ApiController]
public class GameWeatherController : ControllerBase
{
    [HttpGet("/game_weather/weather/get_weather")]
    public IActionResult GetWeather()
    {
        var now = DateTime.Now;
        var hourly = WeatherTuning.BuildHourly()
            .Select(x => new GetWeatherResponse.GetWeatherResponseData.HourlyWeatherData
            {
                Condition = x.condition,
                Date = x.date,
                Hour = x.hour,
                Temp = x.temp
            })
            .ToList();

        return Ok(new GetWeatherResponse
        {
            Data = new GetWeatherResponse.GetWeatherResponseData
            {
                Timezone = (int)TimeZoneInfo.Local.GetUtcOffset(now).TotalHours,
                Hourly = hourly
            }
        });
    }
}
