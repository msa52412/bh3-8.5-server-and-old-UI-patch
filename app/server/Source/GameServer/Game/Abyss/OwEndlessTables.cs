using KianaBH.Util;
using Newtonsoft.Json;

namespace KianaBH.GameServer.Game.Abyss;

/// <summary>
/// 旧开放世界深渊（迪拉克之海 Type=2 / 量子奇点 Type=3）用到的静态表。
/// 表文件来自 Resources/ExcelOutput/OWEndless*.json（与 7.0 / 9.2 资源表一致）。
/// 按需一次性载入，后续所有查询走内存字典，不依赖 ResourceManager 的 Excel 扫描。
/// </summary>
public static class OwEndlessTables
{
    private static readonly Logger Log = new("OwEndlessTables");

    public sealed class GroupRow
    {
        [JsonProperty("playerGroup")] public int PlayerGroup { get; set; }
        [JsonProperty("groupHardLevel")] public int GroupHardLevel { get; set; }
        [JsonProperty("ExtraScore")] public int ExtraScore { get; set; }
        [JsonProperty("maxCapacity")] public int MaxCapacity { get; set; }
        [JsonProperty("promoteRank")] public int PromoteRank { get; set; }
        [JsonProperty("GroupLevel")] public int GroupLevel { get; set; }
        [JsonProperty("Type")] public int Type { get; set; }
    }

    public sealed class BattleConfigRow
    {
        [JsonProperty("EnvironmentIDList")] public int[]? EnvironmentIDList { get; set; }
        [JsonProperty("AreaIDList")] public int[]? AreaIDList { get; set; }
        [JsonProperty("BossAreaIDList")] public int[]? BossAreaIDList { get; set; }
        [JsonProperty("MapID")] public int MapID { get; set; }
        [JsonProperty("AreaScoreConfigID")] public int AreaScoreConfigID { get; set; }
        [JsonProperty("BattleConfigID")] public int BattleConfigID { get; set; }
        [JsonProperty("EndlessConfigType")] public int EndlessConfigType { get; set; }
    }

    public sealed class SplitBattleRow
    {
        [JsonProperty("groupScoreId")] public int GroupScoreId { get; set; }
        [JsonProperty("isBoss")] public bool IsBoss { get; set; }
        [JsonProperty("layerId")] public int LayerId { get; set; }
    }

    public sealed class AreaScoreConfigRow
    {
        [JsonProperty("AreaScoreConfigID")] public int AreaScoreConfigID { get; set; }
        [JsonProperty("Type")] public int Type { get; set; }
        [JsonProperty("SplitBattles")] public SplitBattleRow[]? SplitBattles { get; set; }
        [JsonProperty("MonsterScoreConfig")] public string[]? MonsterScoreConfig { get; set; }
        [JsonProperty("BossScoreConfig")] public int[]? BossScoreConfig { get; set; }
    }

    public sealed class MonsterGroupScoreRow
    {
        [JsonProperty("MonsterGroupID")] public int MonsterGroupID { get; set; }
        [JsonProperty("Score")] public int Score { get; set; }
    }

    public sealed class BattleAreaRow
    {
        [JsonProperty("battleArea")] public string BattleArea { get; set; } = "";
        [JsonProperty("areaId")] public int AreaId { get; set; }
        [JsonProperty("trapMaxNum")] public int TrapMaxNum { get; set; }
        [JsonProperty("battleID")] public int BattleID { get; set; }
    }

    public sealed class ItemRow
    {
        [JsonProperty("ID")] public int ID { get; set; }
        [JsonProperty("type")] public int Type { get; set; }
        [JsonProperty("RelateBuff")] public int RelateBuff { get; set; }
    }

    public sealed class ItemEffectRow
    {
        [JsonProperty("typeID")] public int TypeID { get; set; }
        [JsonProperty("limitType")] public int LimitType { get; set; }
        [JsonProperty("bagAmount")] public int BagAmount { get; set; }
        [JsonProperty("effectAmount")] public int EffectAmount { get; set; }
    }

    public static readonly List<GroupRow> Groups;
    public static readonly List<BattleConfigRow> BattleConfigs;
    public static readonly List<AreaScoreConfigRow> AreaScoreConfigs;
    public static readonly Dictionary<uint, uint> GroupScores;
    public static readonly List<BattleAreaRow> BattleAreas;
    public static readonly Dictionary<uint, ItemRow> Items;
    public static readonly Dictionary<int, ItemEffectRow> ItemEffects;

    static OwEndlessTables()
    {
        Groups = Load<List<GroupRow>>("OWEndlessGroup.json") ?? [];
        BattleConfigs = Load<List<BattleConfigRow>>("OWEndlessBattleConfig.json") ?? [];
        AreaScoreConfigs = Load<List<AreaScoreConfigRow>>("OWEndlessAreaScoreConfig.json") ?? [];

        GroupScores = new Dictionary<uint, uint>();
        var scoreRows = Load<List<MonsterGroupScoreRow>>("OWEndlessMonsterGroupScore.json") ?? [];
        foreach (var row in scoreRows)
        {
            if (row != null) GroupScores[(uint)row.MonsterGroupID] = (uint)row.Score;
        }

        BattleAreas = Load<List<BattleAreaRow>>("OWEndlessBattleArea.json") ?? [];

        Items = new Dictionary<uint, ItemRow>();
        var items = Load<List<ItemRow>>("OWEndlessItem.json") ?? [];
        foreach (var it in items)
        {
            if (it != null) Items[(uint)it.ID] = it;
        }

        ItemEffects = new Dictionary<int, ItemEffectRow>();
        var effects = Load<List<ItemEffectRow>>("OWEndlessItemEffect.json") ?? [];
        foreach (var e in effects)
        {
            if (e != null) ItemEffects[e.TypeID] = e;
        }

        Log.Info($"[Abyss] tables loaded groups={Groups.Count} battleConfigs={BattleConfigs.Count} " +
                 $"areaScores={AreaScoreConfigs.Count} groupScores={GroupScores.Count} " +
                 $"battleAreas={BattleAreas.Count} items={Items.Count} effects={ItemEffects.Count}");
    }

    private static T? Load<T>(string fileName) where T : class
    {
        try
        {
            var path = Path.Combine(ConfigManager.Config.Path.ResourcePath, "ExcelOutput", fileName);
            if (!File.Exists(path))
            {
                Log.Warn($"[Abyss] table missing: {path}");
                return null;
            }
            return JsonConvert.DeserializeObject<T>(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            Log.Warn($"[Abyss] table load failed: {fileName}: {ex.Message}");
            return null;
        }
    }
}
