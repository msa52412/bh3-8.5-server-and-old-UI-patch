using KianaBH.Data.Models.Sdk;
using Microsoft.AspNetCore.Mvc;

namespace KianaBH.SdkServer.Handlers.Sdk;

/// <summary>
/// 8.5 客户端会请求、但上游仓库没实现的 SDK 会话 / 公告 / 配置类接口。
/// 全部返回 retcode=0 的合法空结构，客户端拿到就继续，不会当成网络异常。
/// （对齐 9.2 的 SessionCompatController，路由参数用 {productName} 适配 bh3_usa）
/// </summary>
[ApiController]
public class SessionCompatController : ControllerBase
{
    // 红点列表：空数组
    [HttpPost("/{productName}/combo/red_dot/list")]
    [HttpPost("/combo/red_dot/list")]
    public IActionResult RedDotList(string? productName)
    {
        return Ok(new ResponseBase
        {
            Data = new Dictionary<string, object?>
            {
                ["red_dot_list"] = Array.Empty<object>()
            }
        });
    }

    // 公告：返回"无公告"结构
    [HttpGet("/common/{productName}/announcement/api/getAlertAnn")]
    [HttpGet("/{productName}/announcement/api/getAlertAnn")]
    public IActionResult GetAlertAnn(string productName)
    {
        return Ok(new ResponseBase { Data = BuildAlertData() });
    }

    // 公告图片：同样返回空结构
    [HttpGet("/common/{productName}/announcement/api/getAlertPic")]
    [HttpGet("/{productName}/announcement/api/getAlertPic")]
    public IActionResult GetAlertPic(string productName)
    {
        return Ok(new ResponseBase { Data = BuildAlertData() });
    }

    // Service Worker 预缓存配置：停用
    [HttpGet("/combo/box/api/config/sw/precache")]
    public IActionResult GetServiceWorkerPrecacheConfig()
    {
        return Ok(new ResponseBase
        {
            Data = new
            {
                entries = Array.Empty<object>(),
                version = "0",
                enable = false
            }
        });
    }

    // i18n 版本文件：客户端会用 version 判断要不要拉语言包。
    // 返回一个固定版本号即可，不需要真的给语言包内容。
    [HttpGet("/admin/mi18n/{*remainder}")]
    public IActionResult GetMi18nVersion(string remainder)
    {
        return Ok(new { version = 74 });
    }

    private static Dictionary<string, object?> BuildAlertData()
    {
        return new Dictionary<string, object?>
        {
            ["alert"] = false,
            ["alert_id"] = 0,
            ["alert_icon"] = "",
            ["alert_url"] = "",
            ["alert_title"] = "",
            ["alert_content"] = "",
            ["alert_type"] = 0,
            ["pic_url"] = "",
            ["pic_list"] = Array.Empty<object>(),
            ["pic_id"] = 0,
            ["pic_city"] = "",
            ["pic_begin_time"] = "",
            ["pic_end_time"] = ""
        };
    }
}
