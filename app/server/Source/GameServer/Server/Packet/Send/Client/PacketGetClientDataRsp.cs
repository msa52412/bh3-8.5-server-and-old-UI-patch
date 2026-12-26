using Google.Protobuf;
using KianaBH.GameServer.Game.Player;
using KianaBH.KcpSharp;
using KianaBH.Proto;

namespace KianaBH.GameServer.Server.Packet.Send.Client;

public class PacketGetClientDataRsp : BasePacket
{
    // 7.0apk gateway70.py CLIENT_DATA_ROWS[(5,0)]：
    // AugmentPerformanceLocalMessage { finished_entry_perform_id_list = [32, 36, 44] }
    private static readonly byte[] DefaultAugmentPerformance = { 0x08, 0x20, 0x08, 0x24, 0x08, 0x2C };

    public PacketGetClientDataRsp(uint id, ClientDataType type, PlayerInstance player) : base(CmdIds.GetClientDataRsp)
    {
        var proto = new GetClientDataRsp
        {
            Id = id,
            Type = type,
            Retcode = GetClientDataRsp.Types.Retcode.Succ
        };

        // 只回带请求 (type,id) 对应的客户端存档块（对齐 7.0apk GetClientDataReq 处理）。
        // 之前不分 type 全量返回，客户端请求 CLIENT_DATA_AUGMENT_PERFORMANCE(5) 时只拿到 type=6 的行，
        // 8.5 客户端打开/进入后崩坏书第二章时取不到 AugmentPerformance 数据。
        var rows = player.ClientData?.Clients.Where(x => x.Type == type && x.Id == id).ToList() ?? [];
        foreach (var row in rows)
            proto.ClientDataList.Add(row.ToProto());

        if (proto.ClientDataList.Count == 0 && type == ClientDataType.ClientDataAugmentPerformance && id == 0)
        {
            proto.ClientDataList.Add(new Proto.ClientData
            {
                Id = 0,
                Type = type,
                Data = ByteString.CopyFrom(DefaultAugmentPerformance)
            });
        }

        SetData(proto);
    }
}
