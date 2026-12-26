using KianaBH.Data;
using KianaBH.Data.Excel;
using KianaBH.Util;

namespace KianaBH.GameServer.Game.Abyss;

/// <summary>
/// 超弦空间的站点解析（参考 7.0 的 UltraEndlessSites）。
/// 一个组号（SiteID / 10）只是入口：从该组的 Area1 出发，沿 PreSiteList 前置链
/// 依次找 Area2 / Area3 / Area4，必须凑齐 4 个节点且各自有 UltraEndlessFloor 数据才算可玩。
/// 8.5 的 UltraEndlessSite.json 里 382 个组有 345 个能解析出完整链（如 110 / 165）。
/// </summary>
public static class UltraEndlessSites
{
    private static readonly Logger Log = new("Ultra");

    private static List<UltraEndlessSiteExcel> All()
        => GameData.UltraEndlessSiteData.Values.OrderBy(s => s.SiteID).ToList();

    public static bool TryResolveGroup(int group, out List<UltraEndlessSiteExcel> sites)
    {
        sites = [];
        if (group <= 0) return false;
        List<UltraEndlessSiteExcel> all = All();
        if (all.Count == 0) return false;

        IEnumerable<UltraEndlessSiteExcel> Children(int parent, string node) =>
            all.Where(s => s.SiteNodeName == node && s.PreSiteList != null && s.PreSiteList.Contains(parent));

        // 表顺序优先，保证同组多个入口时结果确定
        foreach (var head in all.Where(s => s.SiteID / 10 == group &&
                     s.SiteNodeName == "Area1" && (s.PreSiteList == null || s.PreSiteList.Count == 0)))
        foreach (var area2 in Children(head.SiteID, "Area2"))
        foreach (var area3 in Children(area2.SiteID, "Area3"))
        foreach (var area4 in Children(head.SiteID, "Area4"))
        {
            var candidate = new[] { head, area2, area3, area4 };
            var ids = candidate.Select(s => s.SiteID).ToHashSet();
            if (ids.Count == 4 && candidate.All(s =>
                    s.PreSiteList == null || s.PreSiteList.All(ids.Contains)))
            {
                sites = candidate.ToList();
                return true;
            }
        }
        return false;
    }

    public static bool Playable(List<UltraEndlessSiteExcel> chain)
    {
        if (chain.Count != 4) return false;
        if (chain.Select(s => s.SiteNodeName).Distinct().Count() != 4) return false;
        foreach (var s in chain)
        {
            if (!GameData.UltraEndlessSiteData.ContainsKey(s.SiteID)) continue;   // 加载阶段
            if (!GameData.UltraEndlessFloorData.TryGetValue(s.StageID, out var floors) || floors.Count == 0)
                return false;
        }
        return true;
    }

    /// <summary>按组号列表解析站点（去重、保持组号顺序）；任一解析失败抛 ArgumentException。</summary>
    public static List<UltraEndlessSiteExcel> ResolveGroups(IEnumerable<int> groups)
    {
        var selected = new List<UltraEndlessSiteExcel>();
        var seen = new HashSet<int>();
        foreach (int group in groups.Distinct())
        {
            if (!TryResolveGroup(group, out var chain) || !Playable(chain))
                throw new ArgumentException($"超弦配置 {group} 找不到完整的 Area1/2/3/4 前置链。");
            foreach (var site in chain)
            {
                if (seen.Add(site.SiteID)) selected.Add(site);
            }
        }
        return selected;
    }

    /// <summary>当前生效的站点（GM 配置的 site_groups；配错时回退默认组 [110]）。</summary>
    public static List<UltraEndlessSiteExcel> Active()
    {
        // 服务端启动早期（SdkServer 已就绪、资源表还在加载）直接返回空，避免刷无意义的 WARN
        if (GameData.UltraEndlessSiteData.Count == 0) return [];
        try
        {
            var sites = ResolveGroups(UltraTuning.EffectiveSiteGroups);
            if (sites.Count > 0) return sites;
        }
        catch (Exception ex)
        {
            Log.Warn("[Ultra] " + ex.Message + " 使用默认完整关卡链。");
        }
        try
        {
            return ResolveGroups(UltraTuning.DefaultSiteGroups);
        }
        catch (Exception ex)
        {
            Log.Warn("[Ultra] 默认站点解析失败：" + ex.Message);
            return [];
        }
    }

    public static bool ContainsSite(uint siteId) => Active().Any(s => (uint)s.SiteID == siteId);
}
