namespace KianaBH.Data.Excel;

[ResourceEntity("ExtraStoryArea.json")]
public class ExtraStoryAreaExcel : ExcelResource
{
    public uint AreaId { get; set; }
    public uint ChapterId { get; set; }

    public override int GetId() => (int)AreaId;

    public override void Loaded()
    {
        if (AreaId != 0) GameData.ExtraStoryAreaData[GetId()] = this;
    }
}
