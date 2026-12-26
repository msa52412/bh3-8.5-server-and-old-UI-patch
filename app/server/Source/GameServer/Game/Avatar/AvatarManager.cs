using KianaBH.Data;
using KianaBH.Data.Excel;
using KianaBH.Database;
using KianaBH.Database.Avatar;
using KianaBH.Enums.Item;
using KianaBH.GameServer.Game.Player;
using KianaBH.GameServer.Server.Packet.Send.Avatar;
using KianaBH.Util.Extensions;


namespace KianaBH.GameServer.Game.Avatar;

public class AvatarManager(PlayerInstance player) : BasePlayerManager(player)
{
    public AvatarData AvatarData { get; } = DatabaseHelper.GetInstanceOrCreateNew<AvatarData>(player.Uid);
    public async ValueTask<AvatarDataExcel?> AddAvatar(int avatarId, int level = 1, int? star = null, bool sync = true, bool grantInitialWeapon = true)
    {
        if (AvatarData.Avatars.Any(a => a.AvatarId == avatarId)) return null;
        GameData.AvatarData.TryGetValue(avatarId, out var avatarExcel);
        if (avatarExcel == null) return null;

        var avatar = new AvatarInfo
        {
            Level = level,
            Timestamp = Extensions.GetUnixSec(),
            Star = star ?? avatarExcel.UnlockStar,
            DressId = avatarExcel.DefaultDressId,
            DressList = {avatarExcel.DefaultDressId},
            AvatarId = avatarExcel.AvatarID,
        };

        foreach (var skill in avatarExcel.SkillList)
        {
            avatar.SkillList.Add(new AvatarSkill
            {
                SkillId = skill
            });
        };

        // 参考 7.0：角色技能（子技能）默认全解锁并拉满（缺失的补条目，Level=MaxLv）
        MaxAvatarSkills(avatar);

        // 抽卡解锁传 grantInitialWeapon=false：7.0 参考实现明确不塞初始武器/仓库，否则客户端「获得新角色」会多一件武器
        GameData.WeaponData.TryGetValue(avatarExcel.InitialWeapon, out var weaponConfig);
        if (grantInitialWeapon && weaponConfig != null)
        {
            var item = await Player.InventoryManager!.AddItem(avatarExcel.InitialWeapon, 1, ItemMainTypeEnum.Weapon, weaponConfig.MaxLv, avatarId, sync: sync);
            if (item != null)
            {
                avatar.WeaponUniqueId = item!.UniqueId;
            };
        };

        AvatarData.Avatars.Add(avatar);
        DatabaseHelper.MarkDirty(player.Uid);

        if (sync) await Player.SendPacket(new PacketGetAvatarDataRsp(new List<AvatarInfo> { avatar }, false));

        return avatarExcel;
    }

    public AvatarInfo? GetAvatar(int avatarId)
    {
        return AvatarData.Avatars.Find(avatar => avatar.AvatarId == avatarId);
    }

    /// <summary>
    /// 角色技能（子技能）全解锁并拉满：按 AvatarSubSkillData 的 skillId 归组，
    /// 每一条子技能都写入 SubSkillList（Level=MaxLv）。缺失的技能组按 AvatarData.skillList 补齐。
    /// </summary>
    public static bool MaxAvatarSkills(AvatarInfo? avatar)
    {
        if (avatar == null) return false;
        bool changed = false;

        if (GameData.AvatarData.TryGetValue(avatar.AvatarId, out var avatarExcel) && avatarExcel.SkillList != null)
        {
            foreach (var skillId in avatarExcel.SkillList)
            {
                if (avatar.SkillList.All(s => s.SkillId != skillId))
                {
                    avatar.SkillList.Add(new AvatarSkill { SkillId = skillId });
                    changed = true;
                }
            }
        }

        foreach (var skill in avatar.SkillList)
        {
            foreach (var cfg in GameData.AvatarSubSkillData.Values.Where(x => x.SkillId == skill.SkillId))
            {
                int level = cfg.MaxLv > 0 ? cfg.MaxLv : 1;
                var sub = skill.SubSkillList.Find(x => x.SubSkillId == cfg.AvatarSubSkillId);
                if (sub == null)
                {
                    skill.SubSkillList.Add(new AvatarSubSkill
                    {
                        SubSkillId = cfg.AvatarSubSkillId,
                        Level = level
                    });
                    changed = true;
                }
                else if (sub.Level != level)
                {
                    // 只补等级，不动 IsMask：IsMask 是旧角色页「技能开关」的开关状态，由 SwitchAvatarSubSkillReq 翻转
                    sub.Level = level;
                    changed = true;
                }
            }
        }
        return changed;
    }

    /// <summary>把该玩家所有角色的技能拉满（已满则不写库）；返回是否有改动。</summary>
    public bool MaxAllAvatarSkills()
    {
        bool changed = false;
        foreach (var avatar in AvatarData.Avatars)
            changed |= MaxAvatarSkills(avatar);
        if (changed) DatabaseHelper.MarkDirty(player.Uid);
        return changed;
    }
}