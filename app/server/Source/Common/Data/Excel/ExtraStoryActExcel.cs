namespace KianaBH.Data.Excel;

[ResourceEntity("ExtraStoryAct.json")]
public class ExtraStoryActExcel : ExcelResource
{
    public uint ActId { get; set; }
    public uint AreaId { get; set; }

    public override int GetId() => (int)ActId;

    public override void Loaded()
    {
        if (ActId != 0) GameData.ExtraStoryActData[GetId()] = this;
    }
}
