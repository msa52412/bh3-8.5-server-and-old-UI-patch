using KianaBH.Util;
using Newtonsoft.Json;

namespace KianaBH.GameServer.Game.OpenWorld;

/// <summary>
/// 普通开放世界（樱色轮回 / 天命总部 / 后崩坏书 / 后崩坏书 2）的最小服务端数据。
/// 参考 7.0 服务端（OwCycleReward / OwSpawnPoints / GetOpenworldStoryReqHandler）。
/// 表：Resources/ExcelOutput/OpenWorld*.json（从 9.2 拷贝，与 7.0 一致）。
/// </summary>
public static class OwOpenWorld
{
    private static readonly Logger Log = new("OpenWorld");

    private sealed class CycleRow
    {
        [JsonProperty("cycleMap")] public uint CycleMap { get; set; }
        [JsonProperty("cycle")] public uint Cycle { get; set; }
    }

    private sealed class AreaRow
    {
        [JsonProperty("mapId")] public uint MapId { get; set; }
        [JsonProperty("areaId")] public uint AreaId { get; set; }
        [JsonProperty("switchPoint")] public string? SwitchPoint { get; set; }
    }

    private sealed class StoryRow
    {
        [JsonProperty("StorySeriesID")] public uint Series { get; set; }
        [JsonProperty("StorySeriesStep")] public uint Step { get; set; }
    }

    private static readonly Dictionary<uint, uint> MaxCycle = new();
    private static readonly Dictionary<uint, List<string>> SpawnByMap = new();
    private static readonly List<uint> StoryIds = new();

    static OwOpenWorld()
    {
        var cycles = Load<List<CycleRow>>("OpenWorldCycleData.json") ?? [];
        foreach (var r in cycles)
        {
            if (r == null) continue;
            uint prev = MaxCycle.TryGetValue(r.CycleMap, out var c) ? c : 0u;
            MaxCycle[r.CycleMap] = Math.Max(prev, r.Cycle);
        }

        // 按 7.0 OwSpawnPoints 的做法补齐传送点：
        // OpenWorldArea.switchPoint 是 "目标areaId:出生点名"，反写成 "出生点名:目标areaId"，
        // 只保留同一张地图里的目标区域。
        // 注意：客户端 SetRecordSpawnPoint 用目标 areaId 作字典 key
        // （重复会抛 ArgumentException: same key 6010 / 8010 / 201），
        // 所以同一个目标区域只能保留一条。
        var areas = Load<List<AreaRow>>("OpenWorldArea.json") ?? [];
        foreach (var grp in areas.Where(a => a != null).GroupBy(a => a.MapId))
        {
            var ids = new HashSet<uint>(grp.Select(a => a.AreaId));
            var list = new List<string>();
            var seenArea = new HashSet<uint>();
            foreach (var a in grp)
            {
                if (string.IsNullOrEmpty(a.SwitchPoint)) continue;
                foreach (var part in a.SwitchPoint.Split(','))
                {
                    var p = part.Trim();
                    int idx = p.IndexOf(':');
                    if (idx <= 0 || idx >= p.Length - 1) continue;
                    if (!uint.TryParse(p[..idx], out var target) || !ids.Contains(target)) continue;
                    if (!seenArea.Add(target)) continue;
                    var name = p[(idx + 1)..];
                    list.Add(name + ":" + target);
                }
            }
            SpawnByMap[grp.Key] = list;
        }

        var stories = Load<List<StoryRow>>("OpenWorldStoryData.json") ?? [];
        foreach (var s in stories)
        {
            if (s == null) continue;
            uint id = s.Series * 100u + s.Step;
            if (id != 0) StoryIds.Add(id);
        }
        StoryIds = StoryIds.Distinct().OrderBy(x => x).ToList();

        Log.Info($"[OpenWorld] tables loaded cycles={MaxCycle.Count} spawnMaps={SpawnByMap.Count} stories={StoryIds.Count}");
    }

    public static uint CycleMax(uint mapId) => MaxCycle.TryGetValue(mapId, out var v) ? v : 0u;

    public static string SpawnPoint(uint mapId) =>
        SpawnByMap.TryGetValue(mapId, out var v) ? string.Join(",", v) : "";

    public static IReadOnlyList<uint> AllStoryIds => StoryIds;

    private static T? Load<T>(string fileName) where T : class
    {
        try
        {
            var path = Path.Combine(ConfigManager.Config.Path.ResourcePath, "ExcelOutput", fileName);
            if (!File.Exists(path))
            {
                Log.Warn($"[OpenWorld] table missing: {path}");
                return null;
            }
            return JsonConvert.DeserializeObject<T>(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            Log.Warn($"[OpenWorld] table load failed: {fileName}: {ex.Message}");
            return null;
        }
    }
}
