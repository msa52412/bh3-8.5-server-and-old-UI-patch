namespace KianaBH.Util;

public static class GameConstants
{
    public const string GAME_VERSION = "8.5.0";
    public const int MAX_STAMINA = 300;
    public const int STAMINA_RECOVERY_TIME = 360; // 6 minutes
    public const int STAMINA_RESERVE_RECOVERY_TIME = 1080; // 18 minutes
    public const int INVENTORY_MAX_EQUIPMENT = 1000;
    // 装备仓库上限的策略：max(1000, 当前持有件数 + 200)。照 7.0 GachaService.EquipmentSizeLimit()——
    // 存档已有超过 1000 件装备时，写死 1000 会让客户端先在本地拦截抽卡（补给入口/抽卡按钮不可用、GachaReq 不发）。
    public const int INVENTORY_EQUIPMENT_SLACK = 200;
    public static int EquipmentSizeLimit(int equipCount) =>
        Math.Max(INVENTORY_MAX_EQUIPMENT, equipCount + INVENTORY_EQUIPMENT_SLACK);
    public const int MAX_LINEUP_COUNT = 9;
}