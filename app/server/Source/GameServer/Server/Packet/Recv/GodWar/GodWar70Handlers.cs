using KianaBH.GameServer.Game.GodWar;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.GodWar;

// 往世乐土（GodWar）补齐的请求处理器：全部走 GodWar70Net.Dispatch（7.0apk godwar70.py 对齐）

[Opcode(CmdIds.GetGodWarRoleReq)]
public class HandlerGetGodWarRoleReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.GetGodWarRoleReq, GetGodWarRoleReq.Parser.ParseFrom(data));
}

[Opcode(CmdIds.ChangeGodWarChallengeSupportAvatarReq)]
public class HandlerChangeGodWarChallengeSupportAvatarReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.ChangeGodWarChallengeSupportAvatarReq, ChangeGodWarChallengeSupportAvatarReq.Parser.ParseFrom(data));
}

[Opcode(CmdIds.ResetGodWarChallengeReq)]
public class HandlerResetGodWarChallengeReq2 : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.ResetGodWarChallengeReq, ResetGodWarChallengeReq.Parser.ParseFrom(data));
}

[Opcode(CmdIds.RefreshGodWarTeleportEventReq)]
public class HandlerRefreshGodWarTeleportEventReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.RefreshGodWarTeleportEventReq, RefreshGodWarTeleportEventReq.Parser.ParseFrom(data));
}

[Opcode(CmdIds.SelectGodWarBuffReq)]
public class HandlerSelectGodWarBuffReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.SelectGodWarBuffReq, SelectGodWarBuffReq.Parser.ParseFrom(data));
}

[Opcode(CmdIds.LevelUpGodWarTalentReq)]
public class HandlerLevelUpGodWarTalentReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.LevelUpGodWarTalentReq, LevelUpGodWarTalentReq.Parser.ParseFrom(data));
}

[Opcode(CmdIds.AddGodWarRoleRelationExpReq)]
public class HandlerAddGodWarRoleRelationExpReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.AddGodWarRoleRelationExpReq, AddGodWarRoleRelationExpReq.Parser.ParseFrom(data));
}

[Opcode(CmdIds.LevelUpGodWarRoleRelationReq)]
public class HandlerLevelUpGodWarRoleRelationReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.LevelUpGodWarRoleRelationReq, LevelUpGodWarRoleRelationReq.Parser.ParseFrom(data));
}

[Opcode(CmdIds.TakeGodWarRoleRelationLevelRewardReq)]
public class HandlerTakeGodWarRoleRelationLevelRewardReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.TakeGodWarRoleRelationLevelRewardReq, TakeGodWarRoleRelationLevelRewardReq.Parser.ParseFrom(data));
}

[Opcode(CmdIds.GetGodWarTaleShopReq)]
public class HandlerGetGodWarTaleShopReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.GetGodWarTaleShopReq, GetGodWarTaleShopReq.Parser.ParseFrom(data));
}

[Opcode(CmdIds.BuyGodWarShopGoodsReq)]
public class HandlerBuyGodWarShopGoodsReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.BuyGodWarShopGoodsReq, BuyGodWarShopGoodsReq.Parser.ParseFrom(data));
}

[Opcode(CmdIds.TakeGodWarRoleStoryRewardReq)]
public class HandlerTakeGodWarRoleStoryRewardReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.TakeGodWarRoleStoryRewardReq, TakeGodWarRoleStoryRewardReq.Parser.ParseFrom(data));
}

[Opcode(CmdIds.PredictGodWarEventReq)]
public class HandlerPredictGodWarEventReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.PredictGodWarEventReq, PredictGodWarEventReq.Parser.ParseFrom(data));
}

[Opcode(CmdIds.RefreshGodWarBuffEventReq)]
public class HandlerRefreshGodWarBuffEventReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.RefreshGodWarBuffEventReq, RefreshGodWarBuffEventReq.Parser.ParseFrom(data));
}

[Opcode(CmdIds.GetGodWarTeleportEventReq)]
public class HandlerGetGodWarTeleportEventReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.GetGodWarTeleportEventReq, GetGodWarTeleportEventReq.Parser.ParseFrom(data));
}

[Opcode(CmdIds.SwitchGodWarChapterReq)]
public class HandlerSwitchGodWarChapterReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.SwitchGodWarChapterReq, SwitchGodWarChapterReq.Parser.ParseFrom(data));
}

[Opcode(CmdIds.FinishGodWarLobbyActionReq)]
public class HandlerFinishGodWarLobbyActionReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.FinishGodWarLobbyActionReq, FinishGodWarLobbyActionReq.Parser.ParseFrom(data));
}

[Opcode(CmdIds.RefreshGodWarShopGoodsReq)]
public class HandlerRefreshGodWarShopGoodsReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.RefreshGodWarShopGoodsReq, RefreshGodWarShopGoodsReq.Parser.ParseFrom(data));
}

[Opcode(CmdIds.SkipGodWarStoryNodeReq)]
public class HandlerSkipGodWarStoryNodeReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
        => await GodWar70Net.Dispatch(connection, CmdIds.SkipGodWarStoryNodeReq, SkipGodWarStoryNodeReq.Parser.ParseFrom(data));
}
