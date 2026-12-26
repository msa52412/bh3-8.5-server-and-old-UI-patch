using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.GodWar;

/// <summary>753 → 754：神之键升级。</summary>
public class PacketGrandKeyLevelUpRsp : BasePacket
{
    public PacketGrandKeyLevelUpRsp(GrandKeyLevelUpRsp.Types.Retcode retcode, uint keyId, uint level)
        : base(CmdIds.GrandKeyLevelUpRsp)
    {
        SetData(new GrandKeyLevelUpRsp { Retcode = retcode, KeyId = keyId, Level = level });
    }
}

/// <summary>757 → 758：神之键超限（界面上的「同步」）。</summary>
public class PacketGrandKeyBreachRsp : BasePacket
{
    public PacketGrandKeyBreachRsp(GrandKeyBreachRsp.Types.Retcode retcode, uint keyId, uint breachLevel)
        : base(CmdIds.GrandKeyBreachRsp)
    {
        SetData(new GrandKeyBreachRsp { Retcode = retcode, KeyId = keyId, BreachLevel = breachLevel });
    }
}

/// <summary>763 → 764：神之键换技能。</summary>
public class PacketGrandKeySetSkillRsp : BasePacket
{
    public PacketGrandKeySetSkillRsp(GrandKeySetSkillRsp.Types.Retcode retcode) : base(CmdIds.GrandKeySetSkillRsp)
    {
        SetData(new GrandKeySetSkillRsp { Retcode = retcode });
    }
}

/// <summary>765 → 766：神之键解锁技能（本地服已全解锁，直接回 SUCC）。</summary>
public class PacketGrandKeyUnlockSkillRsp : BasePacket
{
    public PacketGrandKeyUnlockSkillRsp(GrandKeyUnlockSkillRsp.Types.Retcode retcode) : base(CmdIds.GrandKeyUnlockSkillRsp)
    {
        SetData(new GrandKeyUnlockSkillRsp { Retcode = retcode });
    }
}

/// <summary>755 → 756：神之键重置（本地服保持满级，回 SUCC 原样带回 keyIdList）。</summary>
public class PacketGrandKeyResetRsp : BasePacket
{
    public PacketGrandKeyResetRsp(GrandKeyResetRsp.Types.Retcode retcode, IEnumerable<uint> keyIdList)
        : base(CmdIds.GrandKeyResetRsp)
    {
        SetData(new GrandKeyResetRsp { Retcode = retcode, KeyIdList = { keyIdList } });
    }
}

/// <summary>761 → 762：神之键对比。</summary>
public class PacketGrandKeyContrastRsp : BasePacket
{
    public PacketGrandKeyContrastRsp(GrandKeyContrastRsp.Types.Retcode retcode, uint uniqueId, uint uniqueIdAfter)
        : base(CmdIds.GrandKeyContrastRsp)
    {
        SetData(new GrandKeyContrastRsp { Retcode = retcode, UniqueId = uniqueId, UniqueIdAfter = uniqueIdAfter });
    }
}
