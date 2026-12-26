namespace KianaBH.Configuration;

public class ConfigContainer
{
    public HttpServerConfig HttpServer { get; set; } = new();
    public GameServerConfig GameServer { get; set; } = new();
    public PathConfig Path { get; set; } = new();
    public ServerOption ServerOption { get; set; } = new();
}

public class HttpServerConfig
{
    public string BindAddress { get; set; } = "0.0.0.0";
    public string PublicAddress { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 80;
    /// <summary>HTTPS 端口（对齐 9.2 直连方案）。0 = 不启用。</summary>
    public int HttpsPort { get; set; } = 443;
    /// <summary>HTTPS 证书（pfx，相对程序目录）。</summary>
    public string CertPath { get; set; } = "Config/Keys/leaf.pfx";
    public string CertPassword { get; set; } = "kiana";

    public string GetDisplayAddress()
    {
        return "http" + "://" + PublicAddress + ":" + Port;
    }

    public string GetBindDisplayAddress()
    {
        return "http" + "://" + BindAddress + ":" + Port;
    }

    public string GetHttpsBindDisplayAddress()
    {
        return "https" + "://" + BindAddress + ":" + HttpsPort;
    }
}

public class GameServerConfig
{
    public string BindAddress { get; set; } = "0.0.0.0";
    public string PublicAddress { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 21000;
    public int KcpAliveMs { get; set; } = 45000;
    public string DatabaseName { get; set; } = "kiana.db";
    public string GameServerId { get; set; } = "KianaBH";
    public string GameServerName { get; set; } = "KianaBH";
    public string GetDisplayAddress()
    {
        return PublicAddress + ":" + Port;
    }
}

public class PathConfig
{
    public string ResourcePath { get; set; } = "Resources";
    public string ConfigPath { get; set; } = "Config";
    public string DatabasePath { get; set; } = "Config/Database";
    public string HandbookPath { get; set; } = "Config/Handbook";
    public string LogPath { get; set; } = "Config/Logs";
    public string DataPath { get; set; } = "Config/Data";
    /// <summary>静态资源目录（对齐 9.2）：客户端请求 /asset_bundle/... 直接从磁盘给，
    /// 不需要改 hosts 指公网 CDN。相对路径按程序目录解析。</summary>
    public string StaticPath { get; set; } = "Static";
}

public class ServerOption
{
    public string Language { get; set; } = "EN";
    public string FallbackLanguage { get; set; } = "EN";
    public string[] DefaultPermissions { get; set; } = ["Admin"];
    public ServerProfile ServerProfile { get; set; } = new();
    public bool AutoCreateUser { get; set; } = true;
    public bool SavePersonalDebugFile { get; set; } = false;
    public bool AutoSendResponseWhenNoHandler { get; set; } = true;
#if DEBUG
    public bool EnableDebug { get; set; } = true;
#else
    public bool EnableDebug { get; set; } = false;
#endif
    public bool DebugMessage { get; set; } = true;
    public bool DebugDetailMessage { get; set; } = true;
    public bool DebugNoHandlerPacket { get; set; } = true;

    /// <summary>
    /// 内存数据落盘间隔（秒）。原来是写死 5 分钟，进程被结束时这一段全丢。
    /// 默认 3 秒（对齐 7.0「改完就存」的效果）；0 或负数 = 每秒检查时只要有改动就存。
    /// </summary>
    public int SaveIntervalSeconds { get; set; } = 3;

    /// <summary>玩家断线时立刻落盘。关掉就只能等定时器。</summary>
    public bool SaveOnLogout { get; set; } = true;
}

public class ServerProfile
{
    public string Name { get; set; } = "Ai-chan";
    public int Uid { get; set; } = 80;
    public int AvatarId { get; set; } = 3201;
    public int DressId { get; set; } = 593201;
    public int FrameId { get; set; } = 200001;
    public int HeadId { get; set; } = 161080;

}