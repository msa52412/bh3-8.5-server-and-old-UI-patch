
namespace KianaBH.Data.Excel;

[ResourceEntity("UltraEndlessSite.json")]
public class UltraEndlessSiteExcel : ExcelResource
{
    public int StageID { get; set; }
    public int BuffID { get; set; }
    public string SiteNodeName { get; set; } = "";
    /// <summary>前置站点 id 列表：Area2/3 依赖前一层，Area4 依赖 Area1。用于按组号解析完整四关链。</summary>
    public List<int> PreSiteList { get; set; } = [];
    public string SiteName { get; set; } = "";
    public int HardLevelGroup { get; set; }
    public int SiteID { get; set; }

    public override int GetId()
    {
        return SiteID;
    }

    public override void Loaded()
    {
        GameData.UltraEndlessSiteData.Add(SiteID, this);
    }
}
