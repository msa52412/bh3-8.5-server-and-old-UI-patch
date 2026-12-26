namespace KianaBH.Data.Excel;

[ResourceEntity("ExBossMonsterData.json")]
public class ExBossMonsterDataExcel : ExcelResource
{
    public int BossId { get; set; }
    public int BossGroupId { get; set; }
    public string BossName { get; set; } = "";
    public int MonsterLevel { get; set; }
    public int MonsterBaseScore { get; set; }
    public int ExtraTimeScore { get; set; }
    public int TimesScore { get; set; }
    public int ConfigID { get; set; }
    public override int GetId()
    {
        return BossId;
    }

    public override void Loaded()
    {
        GameData.ExBossMonsterData.Add(BossId, this);
    }
}
