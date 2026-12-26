namespace KianaBH.Data.Excel;

[ResourceEntity("ExtraStoryChapter.json")]
public class ExtraStoryChapterExcel : ExcelResource
{
    public uint ChapterId { get; set; }
    public uint MinPlayerLevel { get; set; }
    public uint ChapterType { get; set; }

    public override int GetId() => (int)ChapterId;

    public override void Loaded()
    {
        if (ChapterId != 0) GameData.ExtraStoryChapterData[GetId()] = this;
    }
}
