using KianaBH.Data;
using KianaBH.Database;
using KianaBH.Database.Avatar;
using KianaBH.Database.Inventory;
using KianaBH.Database.Player;
using KianaBH.Enums.Item;
using KianaBH.GameServer.Game.Avatar;
using KianaBH.GameServer.Game.Player;
using KianaBH.Proto;
using KianaBH.Util;
using Newtonsoft.Json;

namespace KianaBH.GameServer.Game.Gacha;

/// <summary>
/// 补给卡池（4700~4719）。
/// 抽卡算法优先沿用 7.0（server-v2 GachaService）：权重摇号 + 两档保底（低档 10 抽、高档 UP 优先）、
/// 重复角色卡转碎片、每抽 +50 碎片能量（210 折 1 片）、票不做扣除（锁定）；
/// 展示/买票/记录/概率/碎片兑换/可选池其余协议对齐 7.0apk gacha70.py。
/// 配置见 Config/Data/gacha_85.json（热加载）。
/// </summary>
public static class GachaService
{
    private static readonly Logger Log = new("Gacha");

    #region 进度与展示

    private static GachaProgressRecord Progress(PlayerData data, uint gachaType)
    {
        data.GachaProgressList ??= [];
        var rec = data.GachaProgressList.FirstOrDefault(x => x.GachaType == gachaType);
        if (rec == null)
        {
            rec = new GachaProgressRecord { GachaType = gachaType };
            data.GachaProgressList.Add(rec);
        }
        return rec;
    }

    private static string DisplayExt(GachaPool pool)
    {
        var parts = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(pool.BgImage)) parts["common_gacha_bg"] = pool.BgImage;
        if (!string.IsNullOrWhiteSpace(pool.VideoCgKey)) parts["video_cg_key"] = pool.VideoCgKey;
        return parts.Count == 0 ? "{}" : JsonConvert.SerializeObject(parts);
    }

    public static GetGachaDisplayRsp BuildDisplay(PlayerInstance player)
    {
        var rsp = new GetGachaDisplayRsp
        {
            Retcode = GetGachaDisplayRsp.Types.Retcode.Succ,
            IsAll = true,
            Type = GachaType.Error,
            GachaRandom = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        };

        foreach (var pool in GachaCatalog.Pools)
        {
            uint gtype = pool.GachaType;
            var prog = Progress(player.Data, gtype);
            uint ticket = GachaCatalog.TicketFor(pool);

            var featuredIds = new List<uint>();
            var upWeapon = new List<uint>();
            var upStigmata = new List<uint>();
            foreach (var d in pool.Drops)
            {
                if (!d.Featured || d.Id == 0) continue;
                featuredIds.Add(d.Id);
                var kind = (d.Kind ?? "").Trim().ToLowerInvariant();
                if (kind == "weapon") upWeapon.Add(d.Id);
                else if (kind == "stigmata") upStigmata.Add(d.Id);
            }

            var common = new GachaDisplayCommonData
            {
                TitleImage = string.IsNullOrEmpty(pool.TitleImage) ? "SpriteOutput/ShopTabIcons/IconShopGacha" : pool.TitleImage,
                Title = pool.Title,
                Content = pool.Content,
                IsEnablePrompt = true,
                GachaId = pool.GachaId,
                DataBeginTime = 1684353600,
                DataEndTime = 2684353600,
                DisplayExt = DisplayExt(pool)
            };
            if (pool.UpAvatarId != 0) common.UpAvatarList.Add(pool.UpAvatarId);
            foreach (var id in upWeapon) common.UpWeaponList.Add(new WeaponDetailData { Id = id, Level = 1 });
            foreach (var id in upStigmata) common.UpStigmataList.Add(new StigmataDetailData { Id = id, Level = 1 });

            uint noProtect = pool.GuaranteeUpCount > 0 ? prog.Up : prog.Low;
            var custom = new CustomGachaData
            {
                TicketHcoinCost = pool.TicketHcoinCost,
                TicketMaterialId = ticket,
                IsEnableBaodi = true,
                GachaType = (GachaType)gtype,
                GachaTimes = prog.Total,
                DisplayMaxTimes = pool.DisplayMaxTimes,
                NoProtectGachaTimes = noProtect,
                DisplayVideoAvatar = pool.DisplayVideoAvatar != 0 ? pool.DisplayVideoAvatar : pool.UpAvatarId,
                ShiningType = 1,
                ExId = pool.ExId,
                ExEnergy = pool.ExId != 0 ? prog.ExEnergy : 0,
                ExGachaNum = 0
            };
            if (pool.ExId != 0)
            {
                custom.ProtectDisplayInfo = new GachaProtectDisplayInfo
                {
                    ProtectDisplayType = GachaProtectDisplayInfo.Types.ProtectDisplayType.NoDisplay,
                    DisplayKeyAvatar = pool.UpAvatarId,
                    NoProtectGachaTimes = prog.Up
                };
            }

            var hcoin = new HcoinGachaData
            {
                TicketHcoinCost = pool.TicketHcoinCost,
                TicketMaterialId = ticket,
                ShiningType = 1,
                DisplayMaxTimes = pool.DisplayMaxTimes,
                ProtectLeftTimes = pool.DisplayMaxTimes > prog.Low ? pool.DisplayMaxTimes - prog.Low : 0
            };
            if (featuredIds.Count > 0)
            {
                var pinfo = new GachaProtectDisplayInfo
                {
                    ProtectDisplayType = GachaProtectDisplayInfo.Types.ProtectDisplayType.EquipDisplay,
                    NoProtectGachaTimes = prog.Low
                };
                pinfo.DisplayKeyItemList.AddRange(featuredIds);
                // 7.0 教训：空 repeated 在 proto 里等于字段缺失，客户端会再崩一次；塞一个不存在的 0
                pinfo.DropedUpItemList.Add(0);
                hcoin.ProtectDisplayInfo = pinfo;
            }

            rsp.GachaDisplayInfoList.Add(new GachaDisplayInfo
            {
                GachaType = (GachaType)gtype,
                CommonData = common,
                CustomGachaData = custom,
                HcoinGachaData = hcoin
            });
        }

        return rsp;
    }

    #endregion

    #region 抽卡

    private static GachaDrop Roll(List<GachaDrop> drops, int total)
    {
        int pick = Random.Shared.Next(total);
        foreach (var d in drops)
        {
            int w = Math.Max(0, d.Weight);
            if (pick < w) return d;
            pick -= w;
        }
        return drops[^1];
    }

    private static GachaDrop RollWeighted(List<GachaDrop> drops)
    {
        int total = 0;
        foreach (var d in drops) total += Math.Max(0, d.Weight);
        return total <= 0 ? drops[0] : Roll(drops, total);
    }

    private static uint PickByRarity(string kind, uint rarity)
    {
        var all = GachaCatalog.EquipIds(kind);
        var ids = all.Where(id => rarity == 0 || (GachaCatalog.Equip(kind, id)?.Rarity ?? 0) == rarity).ToList();
        if (ids.Count == 0) ids = all;
        return ids.Count == 0 ? 0 : ids[Random.Shared.Next(ids.Count)];
    }

    private static GachaItem? Resolve(GachaDrop drop)
    {
        string kind = (drop.Kind ?? "").Trim().ToLowerInvariant();
        uint num = Math.Max(1u, drop.Num);
        uint id = drop.Id;

        if (id == 0 && (kind == "stigmata" || kind == "weapon")) id = PickByRarity(kind, drop.Rarity);
        if (id == 0)
        {
            Log.Warn($"[Gacha] 掉落解析不出 id：kind={drop.Kind} id={drop.Id} rarity={drop.Rarity}");
            return null;
        }
        if (!GachaCatalog.Exists(kind, id))
        {
            Log.Warn($"[Gacha] 掉落 id={id}（kind={kind}）不在配置表里，跳过");
            return null;
        }

        bool isEquip = kind == "weapon" || kind == "stigmata";
        return new GachaItem
        {
            ItemId = id,
            Level = isEquip && (drop.Pity || drop.Featured) ? 10u : 1u,
            Num = num,
            IsRareDrop = GachaCatalog.IsRare(kind, id)
        };
    }

    /// <summary>给角色加碎片（角色不存在时建一条 Star=0 的碎片记录，对齐 7.0）。</summary>
    private static bool AddFragment(PlayerInstance player, uint fragmentId, uint count)
    {
        var row = GachaCatalog.Fragment(fragmentId);
        if (row == null || row.AvatarId == 0) return false;
        var avatars = player.AvatarManager!.AvatarData.Avatars;
        int avatarId = (int)row.AvatarId;
        var info = avatars.FirstOrDefault(a => a.AvatarId == avatarId);
        if (info == null)
        {
            info = new AvatarInfo
            {
                AvatarId = avatarId,
                Star = 0,
                Level = 1,
                Fragment = 0,
                Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            };
            avatars.Add(info);
        }
        info.Fragment += (int)count;
        DatabaseHelper.MarkDirty(player.Uid);
        return true;
    }

    private static async ValueTask GrantAsync(PlayerInstance player, string kind, GachaItem item)
    {
        var inv = player.InventoryManager!;
        switch (kind)
        {
            case "material":
                await inv.AddItem((int)item.ItemId, (int)item.Num, ItemMainTypeEnum.Material, 1, sync: false);
                break;
            case "weapon":
            case "stigmata":
                // 目标效果：抽卡不扣补给卡、装备不入库。
                // 抽到的武器/圣痕仍写入 GachaRsp.itemList 供结算界面展示，但不写入背包/数据库。
                break;
            case "avatarfragment":
                AddFragment(player, item.ItemId, item.Num);
                break;
            case "avatarcard":
                // 角色卡本体不发仓库：解锁/重复转换由 ConvertDuplicate + UnlockAvatar 处理
                break;
            default:
                Log.Warn($"[Gacha] 未知掉落类型 kind={kind}，按材料发放");
                await inv.AddItem((int)item.ItemId, (int)item.Num, ItemMainTypeEnum.Material, 1, sync: false);
                break;
        }
    }

    /// <summary>重复角色卡转碎片（对齐 7.0 ConvertDuplicate 规则）。</summary>
    private static async ValueTask ConvertDuplicateAsync(PlayerInstance player, GachaItem item, GachaPool pool)
    {
        if (!GachaCatalog.TryGetAvatarByCard(item.ItemId, out var row) || row == null) return;
        var avatar = player.AvatarManager!.GetAvatar((int)row.AvatarId);
        if (avatar == null || avatar.Star == 0) return;

        uint perCard = row.UnlockStar switch
        {
            1 => 7u,
            2 => row.AvatarType is 1 or 2 ? 30u : 18u,
            3 => row.AvatarType == 1 ? 70u : 30u,
            _ => 0u
        };
        if (perCard == 0) return;

        uint count = perCard * item.Num;
        if (pool.GachaType == 5 && avatar.Star >= 5 && row.UnlockStar == 2 && row.AvatarType != 2)
        {
            // 扩充池：已满星的初始 A 级角色卡改为星石（材料 998），客户端走转移展示
            uint matCount = count * (row.AvatarType == 1 ? 10u : 15u);
            await player.InventoryManager!.AddItem(998, (int)matCount, ItemMainTypeEnum.Material, 1, sync: false);
            item.IsClientDisplayTransfer = true;
            item.TransferItemList.Add(new GenericItemNum { Id = 998, Num = matCount, Level = 1 });
            return;
        }

        if (row.AvatarFragmentId != 0)
        {
            AddFragment(player, row.AvatarFragmentId, count);
            item.SplitFragmentNum = count;
        }
    }

    /// <summary>抽到角色卡真解锁女武神（不发初始武器）；已有 Star=0 的碎片记录补成解锁状态。</summary>
    private static async ValueTask UnlockAvatarAsync(PlayerInstance player, uint cardId)
    {
        if (!GachaCatalog.TryGetAvatarByCard(cardId, out var row) || row == null) return;
        if (!GameData.AvatarData.ContainsKey((int)row.AvatarId)) return;

        var existing = player.AvatarManager!.GetAvatar((int)row.AvatarId);
        if (existing != null)
        {
            if (existing.Star > 0) return;
            existing.Star = (int)row.UnlockStar;
            existing.Level = Math.Max(1, existing.Level);
            if (GameData.AvatarData.TryGetValue((int)row.AvatarId, out var excel))
            {
                existing.DressId = excel.DefaultDressId;
                if (excel.DefaultDressId != 0 && !existing.DressList.Contains(excel.DefaultDressId))
                    existing.DressList.Add(excel.DefaultDressId);
                foreach (var skillId in excel.SkillList)
                    if (existing.SkillList.All(s => s.SkillId != skillId))
                        existing.SkillList.Add(new KianaBH.Database.Avatar.AvatarSkill { SkillId = skillId });
            }
            AvatarManager.MaxAvatarSkills(existing);
            DatabaseHelper.MarkDirty(player.Uid);
            return;
        }

        await player.AvatarManager.AddAvatar((int)row.AvatarId, 1, (int)row.UnlockStar, sync: false, grantInitialWeapon: false);
    }

    private static void AppendLog(PlayerData data, uint gachaType, GachaItem item)
    {
        data.GachaLogList ??= [];
        data.GachaLogList.Add(new GachaLogRecord
        {
            GachaType = gachaType,
            Time = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ItemId = item.ItemId,
            Level = item.Level,
            Num = item.Num,
            SplitFragmentNum = item.SplitFragmentNum,
            IsRare = item.IsRareDrop
        });
        // 记录只保留最近 2000 条，避免 JSON 列无限膨胀
        if (data.GachaLogList.Count > 2000)
            data.GachaLogList.RemoveRange(0, data.GachaLogList.Count - 2000);
    }

    private static void DeductMaterial(InventoryData inv, int itemId, uint count)
    {
        uint remaining = count;
        foreach (var m in inv.MaterialItems)
        {
            if (m.ItemId != itemId || remaining == 0) continue;
            int take = (int)Math.Min(remaining, (uint)Math.Max(0, m.Count));
            m.Count -= take;
            remaining -= (uint)take;
        }
    }

    public static async ValueTask<GachaRsp> Draw(PlayerInstance player, GachaReq req)
    {
        GachaRsp Fail(GachaRsp.Types.Retcode code) => new()
        {
            Retcode = code,
            GachaRandom = req.GachaRandom,
            Type = req.Type
        };

        if (req.Num != 1 && req.Num != 10) return Fail(GachaRsp.Types.Retcode.MaxTimesLimit);
        uint gtype = (uint)req.Type;
        var pool = GachaCatalog.Pool(gtype);
        if (pool == null || pool.Drops.Count == 0) return Fail(GachaRsp.Types.Retcode.GachaClosed);
        if (req.IsUseFreeGacha) return Fail(GachaRsp.Types.Retcode.FreeTypeMismatch);

        var data = player.Data;
        var inv = player.InventoryManager!;
        uint ticket = GachaCatalog.TicketFor(pool);
        long cost = (long)pool.TicketHcoinCost * req.Num;
        bool freeTicket = GachaCatalog.IsTicket(ticket);

        if (req.IsUseHcoin)
        {
            if (cost <= 0 || cost > int.MaxValue || data.HCoin < cost) return Fail(GachaRsp.Types.Retcode.HcoinLack);
        }
        else if (!freeTicket)
        {
            long held = inv.Data.MaterialItems.Where(x => x.ItemId == (int)ticket).Sum(x => (long)x.Count);
            if (held < req.Num) return Fail(GachaRsp.Types.Retcode.TicketLack);
        }

        // 目标效果：武器/圣痕不入库，仓库不会因抽卡增加，无需做 EquipmentFull 拦截
        // （客户端侧的上限提示已由补丁 max_num_tip_skip 跳过）

        // 扣费（补给卡按 7.0 锁定不扣；水晶按池价扣）
        if (req.IsUseHcoin) data.HCoin -= (int)cost;
        else if (!freeTicket) DeductMaterial(inv.Data, (int)ticket, req.Num);

        var prog = Progress(data, gtype);
        var drops = pool.Drops;
        int totalW = 0;
        foreach (var d in drops) totalW += Math.Max(0, d.Weight);
        if (totalW <= 0) return Fail(GachaRsp.Types.Retcode.Fail);

        var pityPool = drops.Where(d => d.Pity).ToList();
        if (pityPool.Count == 0) pityPool = drops.Where(d => d.Featured).ToList();
        var upPool = drops.Where(d => d.Featured).ToList();
        uint pity = pool.GuaranteeCount, upPity = pool.GuaranteeUpCount;
        bool pityOn = pity > 0 && pityPool.Count > 0;
        bool upPityOn = upPity > 0 && upPool.Count > 0;

        uint counter = prog.Low, upCounter = prog.Up;
        int pityHit = 0, upHit = 0;
        var items = new List<GachaItem>();

        for (uint i = 0; i < req.Num; i++)
        {
            bool forceUp = upPityOn && upCounter + 1 >= upPity;
            bool forcePity = pityOn && counter + 1 >= pity;

            GachaDrop drop;
            if (forceUp)
            {
                drop = RollWeighted(upPool);
                upHit++;
            }
            else
            {
                drop = Roll(drops, totalW);
                if (forcePity && !drop.Pity && !drop.Featured)
                {
                    drop = RollWeighted(pityPool);
                    pityHit++;
                }
            }

            var item = Resolve(drop);
            if (item != null)
            {
                string kind = (drop.Kind ?? "").Trim().ToLowerInvariant();
                await GrantAsync(player, kind, item);
                if (kind == "avatarcard") await ConvertDuplicateAsync(player, item, pool);
                items.Add(item);
                AppendLog(data, gtype, item);
                if (kind == "avatarcard") await UnlockAvatarAsync(player, item.ItemId);
            }

            // 高档：只有 UP 能清
            if (drop.Featured) upCounter = 0;
            else if (upPityOn) upCounter++;
            // 低档：UP 也算
            if (drop.Pity || drop.Featured) counter = 0;
            else if (pityOn) counter++;
        }

        prog.Low = counter;
        prog.Up = upCounter;
        prog.Total += req.Num;
        prog.LastEnergyAdd = 0;
        prog.LastFragmentAdd = 0;

        // 扩充池碎片能量（7.0：每抽 +50，满 210 折 1 片）
        if (pool.ExId != 0 && pool.UpAvatarId != 0)
        {
            var owner = GachaCatalog.Avatar(pool.UpAvatarId);
            if (owner != null && owner.AvatarFragmentId != 0)
            {
                uint add = req.Num * (pool.ExEnergyPerDraw != 0 ? pool.ExEnergyPerDraw : 50);
                uint need = pool.ExEnergyNeed != 0 ? pool.ExEnergyNeed : 210;
                uint energy = prog.ExEnergy + add;
                uint frags = energy / need;
                prog.ExEnergy = energy % need;
                prog.ExFragments += frags;
                prog.LastEnergyAdd = add;
                prog.LastFragmentAdd = frags;
                if (frags > 0) AddFragment(player, owner.AvatarFragmentId, frags);
            }
        }

        DatabaseHelper.MarkDirty(player.Uid);

        var rsp = new GachaRsp
        {
            Retcode = GachaRsp.Types.Retcode.Succ,
            GachaRandom = req.GachaRandom,
            Type = req.Type,
            IsUseFreeGacha = false,
            Display = BuildDisplay(player)
        };
        rsp.ItemList.AddRange(items);

        if (pool.ExId != 0 && pool.UpAvatarId != 0)
        {
            rsp.ExFragment = new GachaExFragment
            {
                ExId = pool.ExId,
                ExEnergy = prog.ExEnergy,
                ExNum = prog.ExFragments,
                ExEnergyAdd = prog.LastEnergyAdd,
                FragmentAdd = prog.LastFragmentAdd,
                ExEnergyAddOrig = prog.LastEnergyAdd,
                ExEnergyAddBonus = 0,
                AvatarId = pool.UpAvatarId
            };
        }

        Log.Info($"[Gacha] uid={player.Uid} 池#{pool.Id}(type={gtype}) 抽 {req.Num} 次 -> {items.Count} 件 ids=[{string.Join(",", items.Select(x => x.ItemId))}]" +
                 $" 保底 {counter}/{pity} UP {upCounter}/{upPity}" +
                 (pool.ExId != 0 ? $" 碎片能量 {prog.ExEnergy}/{pool.ExEnergyNeed}(+{prog.ExFragments}片)" : "") +
                 $" 消耗={(req.IsUseHcoin ? cost + "水晶" : freeTicket ? "补给卡锁定" : ticket + "x" + req.Num)}");

        return rsp;
    }

    #endregion

    #region 买票 / 记录 / 概率 / 碎片兑换 / 可选池

    public static async ValueTask<BuyGachaTicketRsp> BuyTicket(PlayerInstance player, BuyGachaTicketReq req)
    {
        var rsp = new BuyGachaTicketRsp
        {
            Retcode = BuyGachaTicketRsp.Types.Retcode.Fail,
            MaterialId = req.MaterialId,
            Num = 0
        };
        if (req.Num == 0 || req.Num > int.MaxValue) return rsp;

        uint mid = req.MaterialId != 0 ? req.MaterialId : GachaCatalog.TicketMaterialId;
        rsp.MaterialId = mid;
        if (!GameData.MaterialData.ContainsKey((int)mid) && !GachaCatalog.IsTicket(mid))
        {
            rsp.Retcode = BuyGachaTicketRsp.Types.Retcode.MaterialIdError;
            return rsp;
        }

        uint unit = 0;
        foreach (var p in GachaCatalog.Pools)
            if (GachaCatalog.TicketFor(p) == mid && p.TicketHcoinCost != 0) { unit = p.TicketHcoinCost; break; }
        if (unit == 0) unit = 280;
        long cost = (long)unit * req.Num;
        var data = player.Data;
        if (cost > int.MaxValue || data.HCoin < cost)
        {
            rsp.Retcode = BuyGachaTicketRsp.Types.Retcode.HcoinLack;
            return rsp;
        }

        data.HCoin -= (int)cost;
        var inv = player.InventoryManager!;
        await inv.AddItem((int)mid, (int)req.Num, ItemMainTypeEnum.Material, 1, sync: false);
        DatabaseHelper.MarkDirty(player.Uid);

        rsp.Retcode = BuyGachaTicketRsp.Types.Retcode.Succ;
        rsp.Num = req.Num;
        rsp.HcoinCost = (uint)cost;
        Log.Info($"[Gacha] uid={player.Uid} 买票 material={mid} num={req.Num} hcoinCost={cost}");
        return rsp;
    }

    public static GetGachaLogRsp BuildLog(PlayerInstance player)
    {
        var rsp = new GetGachaLogRsp { Retcode = GetGachaLogRsp.Types.Retcode.Succ };
        var logs = player.Data.GachaLogList ?? [];
        foreach (var group in logs.AsEnumerable().Reverse().Take(100).GroupBy(x => x.GachaType).OrderBy(g => g.Key))
        {
            var info = new GetGachaLogRsp.Types.GachaLogInfo { GachaType = (GachaType)group.Key };
            foreach (var e in group)
            {
                info.LogList.Add(new GachaLog
                {
                    Time = e.Time,
                    Item = new GachaItem
                    {
                        ItemId = e.ItemId,
                        Level = e.Level,
                        Num = e.Num,
                        SplitFragmentNum = e.SplitFragmentNum,
                        IsRareDrop = e.IsRare
                    }
                });
            }
            rsp.LogInfoList.Add(info);
        }
        return rsp;
    }

    public static GetGachaProbRsp BuildProb(uint gachaType)
    {
        var rsp = new GetGachaProbRsp
        {
            Retcode = GetGachaProbRsp.Types.Retcode.Succ,
            GachaType = gachaType
        };
        var pool = GachaCatalog.Pool(gachaType);
        if (pool == null || pool.Drops.Count == 0) return rsp;

        var drops = pool.Drops;
        int totalW = Math.Max(1, drops.Sum(d => Math.Max(0, d.Weight)));
        int featW = drops.Where(d => d.Featured).Sum(d => Math.Max(0, d.Weight));
        int pityW = drops.Where(d => d.Pity && !d.Featured).Sum(d => Math.Max(0, d.Weight));
        int otherW = Math.Max(0, totalW - featW - pityW);

        rsp.TotalProbList.Add(new GachaTotalProb { Name = "UP / 精选", Prob = $"{featW * 100.0 / totalW:F2}%", OrderValue = 1 });
        rsp.TotalProbList.Add(new GachaTotalProb { Name = "保底池", Prob = $"{pityW * 100.0 / totalW:F2}%", OrderValue = 2 });
        rsp.TotalProbList.Add(new GachaTotalProb { Name = "常规掉落", Prob = $"{otherW * 100.0 / totalW:F2}%", OrderValue = 3 });

        uint order = 1;
        foreach (var d in drops.Take(50))
        {
            rsp.DetailProbList.Add(new GachaDetailProb
            {
                Name = d.Id.ToString(),
                Star = d.Rarity.ToString(),
                Content = d.Kind,
                Prob = $"{Math.Max(0, d.Weight) * 100.0 / totalW:F2}%",
                IsUp = d.Featured,
                OrderValue = order++
            });
        }
        return rsp;
    }

    public static TakeGachaExRewardRsp TakeExReward(PlayerInstance player, TakeGachaExRewardReq req)
    {
        uint gtype = (uint)req.GachaType;
        uint need = req.ExRewardGachaTimes != 0 ? req.ExRewardGachaTimes : 210;
        var rsp = new TakeGachaExRewardRsp
        {
            Retcode = TakeGachaExRewardRsp.Types.Retcode.Fail,
            GachaType = req.GachaType,
            GachaId = req.GachaId,
            ExRewardGachaTimes = need
        };

        var prog = Progress(player.Data, gtype);
        // 7.0apk：已领过或里程碑不足都返回 1
        if (prog.ExRewardTaken >= need || prog.Total < need) return rsp;

        var pool = GachaCatalog.Pool(gtype);
        var owner = pool != null && pool.UpAvatarId != 0 ? GachaCatalog.Avatar(pool.UpAvatarId) : null;
        if (owner != null && owner.AvatarFragmentId != 0)
        {
            AddFragment(player, owner.AvatarFragmentId, 10);
            rsp.Reward = new RewardData();
            rsp.Reward.ItemList.Add(new RewardItemData { Id = owner.AvatarFragmentId, Level = 1, Num = 10 });
            Log.Info($"[Gacha] uid={player.Uid} 领碎片奖励 type={gtype} times={need} 碎片={owner.AvatarFragmentId}x10");
        }
        prog.ExRewardTaken = need;
        DatabaseHelper.MarkDirty(player.Uid);
        rsp.Retcode = TakeGachaExRewardRsp.Types.Retcode.Succ;
        return rsp;
    }

    public static ChooseOptionalGachaRsp ChooseOptional(PlayerInstance player, ChooseOptionalGachaReq req)
    {
        var prog = Progress(player.Data, (uint)req.GachaType);
        prog.OptionalSubId = req.SubGachaId;
        DatabaseHelper.MarkDirty(player.Uid);
        return new ChooseOptionalGachaRsp
        {
            Retcode = ChooseOptionalGachaRsp.Types.Retcode.Succ,
            GachaType = req.GachaType,
            SubGachaId = req.SubGachaId
        };
    }

    #endregion
}
