using KianaBH.Database.Player;
using KianaBH.GameServer.Game.OpenWorld;
using KianaBH.GameServer.Server.Packet.Send.OpenWorld;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Recv.OpenWorld;

// 7.0apk block7_70.py 对齐的开放世界补充协议

[Opcode(CmdIds.GetOpenworldAvatarActivityReq)]
public class HandlerGetOpenworldAvatarActivityReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = GetOpenworldAvatarActivityReq.Parser.ParseFrom(data);
        var rsp = new GetOpenworldAvatarActivityRsp
        {
            Retcode = GetOpenworldAvatarActivityRsp.Types.Retcode.Succ,
            Activity = new OpenworldAvatarActivity { MapId = req.MapId, ActivityId = 0 }
        };
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.GetOpenworldAvatarActivityRsp, rsp);
    }
}

[Opcode(CmdIds.ReportOpenworldAreaEntityStateReq)]
public class HandlerReportOpenworldAreaEntityStateReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = ReportOpenworldAreaEntityStateReq.Parser.ParseFrom(data);
        uint mapId = req.MapId, areaId = req.AreaId, entityId = req.EntityId;
        uint est = req.EntityState == 0 ? 2u : req.EntityState;   // 7.0apk: est = _u(4) or 2
        var st = OwOpenWorld70.GetState(connection.Player.Data, mapId);
        if (mapId > 0 && areaId > 0 && entityId > 0)
        {
            var row = st.EntityStates.FirstOrDefault(x => x.AreaId == areaId && x.EntityId == entityId);
            if (row == null)
            {
                row = new OpenWorldEntityStateRecord { AreaId = areaId, EntityId = entityId };
                st.EntityStates.Add(row);
            }
            if (row.EntityState != est)
            {
                row.EntityState = est;
                OwOpenWorld70.Save(connection.Player);
            }
        }

        var rsp = new ReportOpenworldAreaEntityStateRsp
        {
            Retcode = ReportOpenworldAreaEntityStateRsp.Types.Retcode.Succ,
            MapId = mapId,
            AreaId = areaId,
            EntityId = entityId
        };
        var area = new OpenworldAreaEntityState { AreaId = areaId };
        foreach (var row in st.EntityStates.Where(x => x.AreaId == areaId).OrderBy(x => x.EntityId))
            area.EntityStateList.Add(new OpenworldEntityState { EntityId = row.EntityId, EntityState = row.EntityState });
        if (area.EntityStateList.Count > 0) rsp.AreaEntityStateList.Add(area);

        OwOpenWorldProtocol.Log.Info($"[OW70] ReportAreaEntityState map={mapId} area={areaId} entity={entityId} state={est} -> areaCount={area.EntityStateList.Count}");
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.ReportOpenworldAreaEntityStateRsp, rsp);
        // 7.0apk：map 601 且 state>=2 时补推地图数据
        if (mapId == 601 && est >= 2)
            await OwOpenWorldProtocol.SendProto(connection, CmdIds.GetOpenworldMapRsp,
                OwOpenWorld70.BuildMapRsp(connection.Player, mapId));
    }
}

[Opcode(CmdIds.ReportOpenworldAreaInfoReq)]
public class HandlerReportOpenworldAreaInfoReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = ReportOpenworldAreaInfoReq.Parser.ParseFrom(data);
        uint mapId = req.MapId, areaId = req.AreaId;
        if (mapId > 0 && areaId > 0 && !string.IsNullOrEmpty(req.AreaInfo))
        {
            var st = OwOpenWorld70.GetState(connection.Player.Data, mapId);
            var rec = st.AreaInfos.FirstOrDefault(x => x.AreaId == areaId);
            if (rec == null)
            {
                rec = new OpenWorldAreaInfoRecord { AreaId = areaId };
                st.AreaInfos.Add(rec);
            }
            rec.InfoList ??= [];
            if (!rec.InfoList.Contains(req.AreaInfo))
            {
                rec.InfoList.Add(req.AreaInfo);
                OwOpenWorld70.Save(connection.Player);
            }
        }
        var rsp = new ReportOpenworldAreaInfoRsp
        {
            Retcode = ReportOpenworldAreaInfoRsp.Types.Retcode.Succ,
            MapId = mapId,
            AreaId = areaId
        };
        if (mapId > 0)
        {
            var st = OwOpenWorld70.GetState(connection.Player.Data, mapId, persistDefaults: false);
            foreach (var info in st.AreaInfos.OrderBy(x => x.AreaId))
            {
                var ai = new OpenworldAreaInfo { AreaId = info.AreaId };
                ai.InfoList.AddRange(info.InfoList ?? []);
                rsp.AreaInfoList.Add(ai);
            }
        }
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.ReportOpenworldAreaInfoRsp, rsp);
    }
}

[Opcode(CmdIds.UpdateOpenworldQuestProgressReq)]
public class HandlerUpdateOpenworldQuestProgressReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        var req = UpdateOpenworldQuestProgressReq.Parser.ParseFrom(data);
        var rsp = new UpdateOpenworldQuestProgressRsp
        {
            Retcode = UpdateOpenworldQuestProgressRsp.Types.Retcode.Succ,
            FinishWay = req.FinishWay,
            FinishParaStr = req.FinishParaStr ?? ""
        };
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.UpdateOpenworldQuestProgressRsp, rsp);
    }
}

[Opcode(CmdIds.TakeOpenworldEventRewardReq)]
public class HandlerTakeOpenworldEventRewardReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = TakeOpenworldEventRewardReq.Parser.ParseFrom(data);
        var st = OwOpenWorld70.GetState(connection.Player.Data, req.MapId, persistDefaults: false);
        if (req.EventId > 0 && !st.FinishOnceEventList.Contains(req.EventId))
        {
            st.FinishOnceEventList.Add(req.EventId);
            OwOpenWorld70.Save(connection.Player);
        }
        var rsp = new TakeOpenworldEventRewardRsp
        {
            Retcode = TakeOpenworldEventRewardRsp.Types.Retcode.Succ,
            MapId = req.MapId
        };
        if (req.EventId > 0 || req.DropItemList.Count > 0)
        {
            var ev = new OpenworldEvent { EventId = req.EventId };
            ev.DropItemList.AddRange(req.DropItemList);
            rsp.OpenworldEvent = ev;
        }
        rsp.FinishOnceEventList.AddRange(st.FinishOnceEventList);
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.TakeOpenworldEventRewardRsp, rsp);
    }
}

[Opcode(CmdIds.AddTechExpReq)]
public class HandlerAddTechExpReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = AddTechExpReq.Parser.ParseFrom(data);
        uint mapId = req.MapId == 0 ? 1u : req.MapId;
        uint num = req.MaterialNum == 0 ? 1u : req.MaterialNum;
        var st = OwOpenWorld70.GetState(connection.Player.Data, mapId);
        if (st.TechLevel < 1) st.TechLevel = 1;
        uint maxLv = mapId == 2 ? 20u : 30u;
        st.TechExp += num * 100;
        while (st.TechLevel < maxLv)
        {
            uint need = 100u * Math.Max(1u, Math.Min(st.TechLevel, 5u));
            if (st.TechExp < need) break;
            st.TechExp -= need;
            st.TechLevel++;
            st.TechSkillPoint++;
        }
        if (st.TechLevel >= maxLv) st.TechExp = 0;
        OwOpenWorld70.TechMerge(st);
        OwOpenWorld70.Save(connection.Player);

        OwOpenWorldProtocol.Log.Info($"[OW70] AddTechExp map={mapId} mat={req.MaterialId}x{num} -> lv={st.TechLevel} exp={st.TechExp} sp={st.TechSkillPoint}");
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.AddTechExpRsp,
            new AddTechExpRsp { Retcode = AddTechExpRsp.Types.Retcode.Succ });
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.GetOpenworldMapRsp,
            OwOpenWorld70.BuildMapRsp(connection.Player, mapId));
        await connection.SendPacket(new PacketGetNewOpenworldRsp(connection.Player, OpenworldDataType.OpenworldDataTech));
        await connection.SendPacket(new PacketGetNewOpenworldRsp(connection.Player, OpenworldDataType.OpenworldDataAll));
    }
}

[Opcode(CmdIds.UnlockOpenworldTechSkillReq)]
public class HandlerUnlockOpenworldTechSkillReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = UnlockOpenworldTechSkillReq.Parser.ParseFrom(data);
        uint mapId = req.MapId == 0 ? 1u : req.MapId;
        var st = OwOpenWorld70.GetState(connection.Player.Data, mapId);
        if (req.SkillId > 0 && !st.UnlockSkillList.Contains(req.SkillId))
        {
            st.UnlockSkillList.Add(req.SkillId);
            st.TechSkillPoint = st.TechSkillPoint > 0 ? st.TechSkillPoint - 1 : 0;
        }
        OwOpenWorld70.TechMerge(st);
        OwOpenWorld70.Save(connection.Player);

        OwOpenWorldProtocol.Log.Info($"[OW70] UnlockTechSkill map={mapId} skill={req.SkillId} sp={st.TechSkillPoint}");
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.UnlockOpenworldTechSkillRsp,
            new UnlockOpenworldTechSkillRsp { Retcode = UnlockOpenworldTechSkillRsp.Types.Retcode.Succ, Param = (int)req.SkillId });
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.GetOpenworldMapRsp,
            OwOpenWorld70.BuildMapRsp(connection.Player, mapId));
        await connection.SendPacket(new PacketGetNewOpenworldRsp(connection.Player, OpenworldDataType.OpenworldDataTech));
        await connection.SendPacket(new PacketGetNewOpenworldRsp(connection.Player, OpenworldDataType.OpenworldDataAll));
    }
}

[Opcode(CmdIds.TakeTechCollectRewardReq)]
public class HandlerTakeTechCollectRewardReq : Handler
{
    public override async Task OnHandle(Connection connection, byte[] header, byte[] data)
    {
        if (connection.Player == null) return;
        var req = TakeTechCollectRewardReq.Parser.ParseFrom(data);
        uint mapId = req.MapId == 0 ? 1u : req.MapId;
        var st = OwOpenWorld70.GetState(connection.Player.Data, mapId);
        st.NextCollectTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600;
        OwOpenWorld70.Save(connection.Player);

        await OwOpenWorldProtocol.SendProto(connection, CmdIds.TakeTechCollectRewardRsp,
            new TakeTechCollectRewardRsp { Retcode = TakeTechCollectRewardRsp.Types.Retcode.Succ, MapId = mapId });
        await OwOpenWorldProtocol.SendProto(connection, CmdIds.GetOpenworldMapRsp,
            OwOpenWorld70.BuildMapRsp(connection.Player, mapId));
    }
}
