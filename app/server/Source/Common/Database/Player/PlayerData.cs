using KianaBH.Data;
using KianaBH.Proto;
using KianaBH.Util;
using KianaBH.Util.Extensions;
using SqlSugar;

namespace KianaBH.Database.Player;

[SugarTable("Player")]
public class PlayerData : BaseDatabaseDataHelper
{
    public string? Name { get; set; } = "";
    public string? Signature { get; set; } = "KianaPS";
    public int Level { get; set; } = 88;
    public int Exp { get; set; } = 0;
    public int HCoin { get; set; } = 0;
    public int Scoin { get; set; } = 0;
    public int Stamina { get; set; } = 240;

    // 资源锁定（null = 不锁）：设置后每次下发与落盘都会强制回到锁定值
    public int? LockHCoin { get; set; }
    public int? LockScoin { get; set; }
    public int? LockStamina { get; set; }

    public void EnforceResourceLocks()
    {
        if (LockHCoin is >= 0) HCoin = LockHCoin.Value;
        if (LockScoin is >= 0) Scoin = LockScoin.Value;
        if (LockStamina is >= 0) Stamina = LockStamina.Value;
    }
    public int HeadIcon { get; set; } = 161001;
    public int HeadFrame { get; set; } = 200001;
    public int WarshipId { get; set; } = 0;
    public int PhonePendantId { get; set; } = 350005;
    public int AssistantAvatarId { get; set; } = 101;
    public int BirthDay { get; set; } = 0;
    [SugarColumn(IsJson = true)] public List<int> ExBossMonster { get; set; } = [51016, 4021, 36112];
    [SugarColumn(IsJson = true)] public WarshipAvatarData WarshipAvatar { get; set; } = new();
    [SugarColumn(IsNullable = true)] public long LastActiveTime { get; set; }
    [SugarColumn(IsJson = true)] public UltraEndless Abyss { get; set; } = new();
    // 预设队伍（CustomAvatarTeam，TeamId 1..10）与关卡队伍（AvatarTeam，按 StageType 存）
    [SugarColumn(IsJson = true)] public List<CustomTeamRecord> CustomAvatarTeamList { get; set; } = [];
    [SugarColumn(IsJson = true)] public List<StageTeamRecord> AvatarTeamList { get; set; } = [];
    // 装备方案（按角色存，SuiteId 1..N）
    [SugarColumn(IsJson = true)] public List<EquipSuiteRecord> AvatarEquipSuiteList { get; set; } = [];
    // 补给卡池：保底进度（按 gacha_type 一条）与抽卡记录
    [SugarColumn(IsJson = true)] public List<GachaProgressRecord> GachaProgressList { get; set; } = [];
    [SugarColumn(IsJson = true)] public List<GachaLogRecord> GachaLogList { get; set; } = [];
    // 开放世界（7.0apk 实现对齐）：普通 OW 地图状态 / 后崩坏书 DLC / 后崩坏书第二章 ScDLC
    [SugarColumn(IsJson = true)] public List<OpenWorldMapStateRecord> OpenWorldStateList { get; set; } = [];
    [SugarColumn(IsJson = true)] public DlcStateRecord DlcState { get; set; } = new();
    [SugarColumn(IsJson = true)] public ScDlcStateRecord ScDlcState { get; set; } = new();
    // 往世乐土（GodWar）状态 JSON（7.0apk godwar70.py 的 gm_config("godwar70") 结构）
    [SugarColumn(ColumnDataType = "TEXT", IsNullable = true)] public string? GodWarData { get; set; }
    public long RegisterTime { get; set; } = Extensions.GetUnixSec();

    public static PlayerData? GetPlayerByUid(long uid)
    {
        var result = DatabaseHelper.GetInstance<PlayerData>((int)uid);
        return result;
    }
    public GetMainDataRsp ToProto()
    {
        EnforceResourceLocks();

        return new GetMainDataRsp
        {
            IsAll = true,
            AssistantAvatarId = (uint)AssistantAvatarId,
            Birthday = (uint)BirthDay,
            Nickname = Name,
            Level = (uint)Level,
            Exp = (uint)Exp,
            Hcoin = (uint)HCoin,
            Scoin = (uint)Scoin,
            CustomHeadId = (uint)HeadIcon,
            RegisterTime = (uint)RegisterTime,
            WarshipAvatar = new Proto.WarshipAvatarData
            {
                WarshipFirstAvatarId = (uint)WarshipAvatar.FirstAvatarId,
                WarshipSecondAvatarId = (uint)WarshipAvatar.SecondAvatarId,
            },
            SelfDesc = Signature,
            UseFrameId = (uint)HeadFrame,
            OnPhonePendantId = (uint)PhonePendantId,
            // 佩戴勋章：读 MedalSettings 表，和 450 / 452 判定口径一致（未佩戴/过期回 0/null）
            OnMedalId = MedalService.Current((uint)Uid),
            OnMedal = MedalService.CurrentMedal((uint)Uid),
            Stamina = (uint)Stamina,
            StaminaRecoverConfigTime = GameConstants.STAMINA_RECOVERY_TIME,
            StaminaRecoverLeftTime = GameConstants.STAMINA_RECOVERY_TIME,
            EquipmentSizeLimit = GameConstants.INVENTORY_MAX_EQUIPMENT,
            TypeList = { Enumerable.Range(2, 38).Select(i => (uint)i) },
            LevelLockId = 1,
            // 舰桥天气/设置读 WarshipSettings 表（IsWeatherFixed + WeatherIdx），
            // 和 GetWarshipDataRsp / SetWarship 回包保持同一份数据
            WarshipTheme = WarshipSettings.ThemeOf((uint)Uid, (uint)WarshipId),
            TotalLoginDays = 1
        };
    }

    public uint GetCupNum()
    {
        uint GroupLevel = (uint)Abyss.GroupLevel;
        if (GroupLevel > 6) return (GroupLevel - 6) * 367 + 900;
        else if (GroupLevel > 1) return (GroupLevel - 2) * 200 + 100;
        else return 0;
    }

    public List<UltraEndlessSite> ToUltraEndlessSiteProto()
    {
        int currentSiteId = Abyss.SiteId;

        var currentSiteData = GameData.UltraEndlessSiteData.Values
            .FirstOrDefault(x => x.SiteID == currentSiteId);

        if (currentSiteData == null) return [];

        if (currentSiteData.SiteNodeName.StartsWith("Area") &&
            int.TryParse(currentSiteData.SiteNodeName.Substring(4), out int areaNumber) &&
            areaNumber > 1) currentSiteId -= (areaNumber - 1);

        var siteIds = Enumerable.Range(0, 4).Select(i => currentSiteId + i).ToHashSet();

        var siteDatas = GameData.UltraEndlessSiteData.Values
            .Where(site => siteIds.Contains(site.SiteID));

        return siteDatas.Select(site => new UltraEndlessSite
        {
            SiteId = (uint)site.SiteID,
            FloorList =
            {
                GameData.UltraEndlessFloorData.Values
                    .SelectMany(floorList => floorList)
                    .Where(floor => floor.StageID == site.StageID)
                    .Select(floor => new UltraEndlessFloor
                    {
                        Floor = (uint)floor.FloorID,
                        MaxScore = site.SiteNodeName == "Area3" ? 0 : (uint)floor.MaxScore
                    })
            }
        }).ToList();
    }
}

public class WarshipAvatarData
{
    public int FirstAvatarId { get; set; } = 101;
    public int SecondAvatarId { get; set; } = 0;
}

public class UltraEndless
{
    public int SiteId { get; set; } = 6691;
    public int GroupLevel { get; set; } = 8;
    public int DynamicHard { get; set; } = 100;

}

/// <summary>预设队伍存储记录（对应 proto CustomAvatarTeam）。</summary>
public class CustomTeamRecord
{
    public const uint MaxTeamId = 10;
    public const int MaxNameLen = 24;

    public uint TeamId { get; set; }
    public string Name { get; set; } = "";
    public List<uint> AvatarIdList { get; set; } = [];
    public List<uint> ElfIdList { get; set; } = [];
    public uint AstraMateId { get; set; }
    public bool IsUsingAstraMate { get; set; }

    public CustomAvatarTeam ToProto()
    {
        var proto = new CustomAvatarTeam
        {
            TeamId = TeamId,
            Name = Name ?? "",
            AstraMateId = AstraMateId,
            IsUsingAstraMate = IsUsingAstraMate
        };
        proto.AvatarIdList.AddRange(AvatarIdList ?? []);
        proto.ElfIdList.AddRange(ElfIdList ?? []);
        return proto;
    }

    public static CustomTeamRecord FromProto(CustomAvatarTeam team) => new()
    {
        TeamId = team.TeamId,
        Name = team.Name ?? "",
        AvatarIdList = team.AvatarIdList.ToList(),
        ElfIdList = team.ElfIdList.ToList(),
        AstraMateId = team.AstraMateId,
        IsUsingAstraMate = team.IsUsingAstraMate
    };
}

/// <summary>关卡队伍存储记录（对应 proto AvatarTeam，按 StageType 唯一）。</summary>
public class StageTeamRecord
{
    public uint StageType { get; set; }
    public List<uint> AvatarIdList { get; set; } = [];

    public AvatarTeam ToProto()
    {
        var proto = new AvatarTeam { StageType = StageType };
        proto.AvatarIdList.AddRange(AvatarIdList ?? []);
        return proto;
    }
}

/// <summary>卡池进度（按 GachaType 唯一，对应 7.0 EquipmentScheme.GachaProgress）。</summary>
public class GachaProgressRecord
{
    public uint GachaType { get; set; }
    /// <summary>低档保底计数（guarantee_count，每 10 抽必出 A/5★）。</summary>
    public uint Low { get; set; }
    /// <summary>高档保底计数（guarantee_up_count，每 100 抽必出 UP）。</summary>
    public uint Up { get; set; }
    /// <summary>该池累计抽数（碎片兑换里程碑按它判断）。</summary>
    public uint Total { get; set; }
    /// <summary>碎片能量余数（7.0：每抽 +50，满 210 折 1 片）。</summary>
    public uint ExEnergy { get; set; }
    /// <summary>已累计兑换出的 UP 碎片数（下发 ex_num）。</summary>
    public uint ExFragments { get; set; }
    public uint ExRewardTaken { get; set; }
    public uint OptionalSubId { get; set; }
    public uint LastEnergyAdd { get; set; }
    public uint LastFragmentAdd { get; set; }
}

/// <summary>抽卡记录（每次抽到一件写一行）。</summary>
public class GachaLogRecord
{
    public uint GachaType { get; set; }
    public uint Time { get; set; }
    public uint ItemId { get; set; }
    public uint Level { get; set; }
    public uint Num { get; set; }
    public uint SplitFragmentNum { get; set; }
    public bool IsRare { get; set; }
}

/// <summary>装备方案存储记录（对应 proto AvatarEquipSuite + 所属 AvatarId）。</summary>
public class EquipSuiteRecord
{
    public uint AvatarId { get; set; }
    public uint SuiteId { get; set; }
    public uint WeaponUniqueId { get; set; }
    public uint StigmataUniqueId1 { get; set; }
    public uint StigmataUniqueId2 { get; set; }
    public uint StigmataUniqueId3 { get; set; }
    public string SuiteName { get; set; } = "";

    public AvatarEquipSuite ToProto() => new()
    {
        SuiteId = SuiteId,
        WeaponUniqueId = WeaponUniqueId,
        StigmataUniqueId1 = StigmataUniqueId1,
        StigmataUniqueId2 = StigmataUniqueId2,
        StigmataUniqueId3 = StigmataUniqueId3,
        SuiteName = SuiteName ?? ""
    };
}

// ================= 开放世界（7.0apk 实现对齐）存档记录 =================

public class OpenWorldEntityStateRecord
{
    public uint AreaId { get; set; }
    public uint EntityId { get; set; }
    public uint EntityState { get; set; }
}

public class OpenWorldAreaInfoRecord
{
    public uint AreaId { get; set; }
    public List<string> InfoList { get; set; } = [];
}

/// <summary>单张开放世界地图状态（对应 7.0apk 的 OpenWorlds 行 + tech + 实体状态 + 区域信息）。</summary>
public class OpenWorldMapStateRecord
{
    public uint MapId { get; set; }
    public uint Cycle { get; set; }
    public uint HasTakeFinishRewardCycle { get; set; }
    public string SpawnPoint { get; set; } = "";
    public uint TechLevel { get; set; }
    public uint TechExp { get; set; }
    public uint TechSkillPoint { get; set; }
    public List<uint> UnlockSkillList { get; set; } = [];
    public long NextCollectTime { get; set; }
    public List<OpenWorldEntityStateRecord> EntityStates { get; set; } = [];
    public List<OpenWorldAreaInfoRecord> AreaInfos { get; set; } = [];
    public List<uint> FinishOnceEventList { get; set; } = [];
}

public class DlcTalentStateRecord
{
    public uint TalentId { get; set; }
    public uint Level { get; set; }
    public uint AffixSetId { get; set; }
    public uint WaitAffixSetId { get; set; }
}

public class DlcAvatarStateRecord
{
    public uint AvatarId { get; set; }
    public List<DlcTalentStateRecord> Talents { get; set; } = [];
    public List<uint> Equipped { get; set; } = [];
}

public class DlcFloorScoreRecord
{
    public uint Floor { get; set; }
    public uint MaxScore { get; set; }
}

/// <summary>后崩坏书（APHO1 / DLC，mapId=401）状态。</summary>
public class DlcStateRecord
{
    public List<DlcAvatarStateRecord> Avatars { get; set; } = [];
    public uint TowerScheduleId { get; set; } = 485;
    public uint TowerProgress { get; set; }
    public uint TowerMaxProgress { get; set; }
    public List<DlcFloorScoreRecord> TowerFloorScores { get; set; } = [];
}

public class ScDlcSuiteRecord
{
    public uint SuiteId { get; set; }
    public string SuiteName { get; set; } = "";
    public List<uint> SkillChipIdList { get; set; } = [];
}

public class ScDlcTalentStateRecord
{
    public uint TalentId { get; set; }
    public uint TalentLevel { get; set; }
}

public class ScDlcAvatarStateRecord
{
    public uint AvatarId { get; set; }
    public uint Level { get; set; }
    public List<ScDlcTalentStateRecord> Talents { get; set; } = [];
    public List<uint> Equipped { get; set; } = [];
}

/// <summary>后崩坏书第二章（ScDLC / DLC2，mapId=601）状态。</summary>
public class ScDlcStateRecord
{
    public uint ActiveSuiteId { get; set; } = 1;
    public List<ScDlcSuiteRecord> Suites { get; set; } = [];
    public List<uint> ActiveAbilityGroups { get; set; } = [1];
    public List<ScDlcAvatarStateRecord> Avatars { get; set; } = [];
    public uint TowerScheduleId { get; set; } = 254;
    public uint TowerCurFloor { get; set; }
    public uint TowerMaxScore { get; set; }
}