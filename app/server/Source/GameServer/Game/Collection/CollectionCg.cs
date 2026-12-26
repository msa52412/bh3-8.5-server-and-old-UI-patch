using KianaBH.Util;

namespace KianaBH.GameServer.Game.Collection;

/// <summary>
/// 收藏 → 章节 CG（影像）解锁区间 —— 参考 7.0 的 CollectionPad / GetFinishGuideDataReqHandler。
///
/// 7.0 反编译结论（docs/收藏CG解锁链路.md）：
///   * CG 页每个格子的解锁态 = MonoCgModule 的已解锁 CG 集合，服务端唯一入口是
///     GetFinishGuideDataRsp.guide_id_list（guide_id_list 里放的是 CgID）；
///   * 收藏总览的 CG 百分比 = GetHasGotItemIdListRsp.item_id_list ∩ 客户端 CgData；
///   * GetPhotoDataRsp.photo_id_list 也会影响 UnlockType=Material/OWStory 的 CG。
/// 三处都补 CG id 才能把 CG 页填满。
///
/// 8.5 客户端 CgData 的 id 空间：参考 9.2 CgData 全表 40001..50938（2735 行），
/// 8.5 客户端 wiki 统计共 514 枚可收集 CG（当前只解锁 184）。客户端会忽略自己表里
/// 没有的 id，所以直接发 40001-51000 整段即可覆盖。
/// 运行期可调：Config/Data/collection_cg.txt 写 `起始-结束`（如 40001-51000），
/// 改完重新登录即生效，不用重启服务端。
/// </summary>
public static class CollectionCg
{
    private const uint DefaultFrom = 40001;
    private const uint DefaultTo = 51000;

    private static string _key = "";
    private static uint[] _ids = [];

    /// <summary>CG id 区间（升序数组，带文本比对热加载缓存）。</summary>
    public static uint[] Ids
    {
        get
        {
            string text = ReadRangeText();
            if (_key == text && _ids.Length > 0) return _ids;
            uint[] ids = Parse(text);
            _key = text;
            _ids = ids;
            return ids;
        }
    }

    private static string ReadRangeText()
    {
        try
        {
            string path = Path.Combine(ConfigManager.Config.Path.DataPath, "collection_cg.txt");
            if (File.Exists(path)) return File.ReadAllText(path).Trim();
        }
        catch
        {
            // 读不到就用默认区间
        }
        return $"{DefaultFrom}-{DefaultTo}";
    }

    private static uint[] Parse(string text)
    {
        string[] parts = text.Split('-');
        if (parts.Length != 2
            || !uint.TryParse(parts[0].Trim(), out uint from)
            || !uint.TryParse(parts[1].Trim(), out uint to)
            || to < from
            || to - from > 200000u)
        {
            from = DefaultFrom;
            to = DefaultTo;
        }

        uint[] ids = new uint[to - from + 1];
        for (uint i = 0; i < ids.Length; i++)
        {
            ids[i] = from + i;
        }
        return ids;
    }
}
