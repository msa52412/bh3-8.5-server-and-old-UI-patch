# 崩坏3 8.5 私服 · 一键启停

## 怎么用

| 操作 | 双击 | 等价命令 |
|---|---|---|
| 启动 | `一键启动.vbs` | `app\tools\python\python.exe app\_launch\launch_all.py start` |
| 停止 | `一键停止.vbs` | `app\tools\python\python.exe app\_launch\launch_all.py stop` |
| 看状态 | — | `... launch_all.py status` |
| 重启 | — | `... launch_all.py restart` |
| 重编译服务端 | — | `... launch_all.py build`（编译 app\server\Source 并部署到 app\server） |

VBS 只做一件事：用 `ShellExecute runas` 提权后调 Python。原因是 `BH3.exe` 的清单里写了
`requireAdministrator`，右键"结束进程"在非提权下会 access denied；VBS/脚本自己没法提权，
只能靠这个外壳。

常用附加参数：`--no-game`（本次不拉游戏）、`--mitm`（强制走 mitmdump）、`--direct`（强制直连）、
`--host 192.168.1.5`（手工指定网关 IP）、`--host keep`（不动 config.json）、`--force`（忽略"已在运行"）。

## 两套服务端（改 `server_source` 切换）

| 值 | 服务端 | 客户端连接 | 存档 | 说明 |
|---|---|---|---|---|
| `kiana`（默认） | KianaBH3 8.5 · `app\server` | KCP over **UDP 21000** | SQLite `app\server\Config\Database\kiana.db` | 原生 8.5，203 个 handler，自带 143MB 资源表 |
| `source` | PemukulPaku · `app\server` 编译产物 | TCP 16100 | MongoDB `app\BH3\存档` | 8.3 内核跑 8.5 客户端，老存档在这里 |
| `original` | PemukulPaku 原版 exe | TCP 16100 | MongoDB | 兜底 |

两套互不覆盖，改配置就能来回切。KianaBH3 默认**无窗口运行**：源码里加了 `IConsole.Headless`
判定（`Console.IsOutputRedirected` / `GetConsoleWindow()==0`），没有控制台时不设标题、
不画行内输入框、不读键盘，日志只写文件。想看实时彩色输出就把 `app\_launch\config.json`
的 `kiana_console` 设为 `1`。

KianaBH3 只监听**明文 HTTP 80**，没有 443。而客户端访问的是 `https://<游戏域名>/...`，
所以 `Proxy85.py` 在里面把 dispatch / SDK 登录这类请求直接转成 `http://127.0.0.1:80`，
不再依赖本地 443。

## 启动链路

```
mongod (127.0.0.1:27017, dbpath = app\BH3\存档)
   └─ PemukulPaku  ←  默认用 app\server 的 Release 产物；没有则回退原版 PemukulPaku.exe
        ├─ TCP 16100   游戏服（客户端连这个）
        ├─ HTTP 80 / HTTPS 443   dispatch / gateway / 账号 SDK
        └─ （可选）mitmdump 8891   只给游戏进程用，不碰系统代理
```

游戏服**不弹窗口**。日志在 `app\server\Config\Logs\<日期>-<序号>.log`，
stdout/stderr 兜底写到 `logs\kianabh.out.log`（正常应为 0 字节）。

## 代理：只绑游戏，三个分流规则

做法照搬 `D:\BH3\7.0` 那套（它的注释里记了三次踩坑），核心是**别让公网流量进 mitm 解密**。

| 流量 | 处理 | 原因 |
|---|---|---|
| 游戏 / SDK 域名（`*.honkaiimpact3.com`、`*.bh3.com`、`*.hoyoverse.com`、`*.mihoyo.com`） | 接管 + 改写目标到 `127.0.0.1:443` | 这些域名解析不到，必须打到本地服务端 |
| 本机 / 局域网 IP（`127.x`、`192.168.x`、`10.x`、`172.16-31.x`） | 接管，**不改写目标** | 改了证书 CN 就对不上，握手失败 → 登录卡在"资源更新" |
| 其它一切公网域名 | **字节级透传**，不解密不换证书 | 少了这条，浏览器所有 HTTPS 都被解密，整机明显变卡；CA 不被信的软件还会直接打不开 |
| 大文件 CDN（`bundle*.bh3.com`、`*.akamaized.net`、`hi3-cdn-*`） | 透传，不缓存 | 保证资源包下载跑满带宽 |
| `log-upload-os.mihoyo.com` / `client-report.bh3.com` | 直接空响应 | 纯遥测，省一次无效往返 |

**关键点：不改系统代理。** 启动时只给游戏进程注入 `http_proxy/https_proxy/all_proxy=127.0.0.1:8891`，
浏览器、QQ、其他软件完全不受影响。想恢复老做法（整机走代理）把 `proxy_scope` 改成 `system`，
或临时加 `--system-proxy`。

代价是**游戏必须由启动器拉起**（`start_game` 默认 1）。手动双击 `app\client\BH3.exe` 不带这个环境变量，
会直连官方 CDN 取版本清单，和本地 8.5 资源对不上时会开始下载。

## 动态 IP

每次启动都会重新探测本机 IP，写进服务端配置：

- `kiana` 模式 → `app\server\Config\Config.json` 的 `HttpServer.PublicAddress` 和 `GameServer.PublicAddress`
- 其它模式 → `app\BH3\Server\config.json` 的 `Gameserver.Host`

规则：

- 优先"默认路由所在网卡"的地址，并排除 `VMware / VirtualBox / Hyper-V / vEthernet / TAP / WSL / VPN` 之类虚拟网卡
- 探测失败则回退 `ipconfig` 解析 → 主机名解析
- 值有变化才写，首次改动会把原文件备份成 `.bak`
- 想固定值：改 `app\_launch\config.json` 的 `"host_override": "192.168.1.5"`，或启动时加 `--host`

注意：包里的原值 `198.18.0.1` 是伪装地址（Clash TUN 的 fake-ip 网段），普通机器上客户端连不上，
所以第一次启动会看到 `198.18.0.1 -> 192.168.x.x` 这一行，是正常的修复。

## 配置文件：`app\_launch\config.json`

| 键 | 默认 | 说明 |
|---|---|---|
| `server_source` | `kiana` | `kiana` 用 KianaBH3 8.5（SQLite/KCP）；`auto` 有自编译产物就用 PemukulPaku；`source`/`original` 强制对应版本 |
| `proxy_mode` | `auto` | `auto` = 起 mitmdump；`mitm` 强制；`off` 完全不用代理 |
| `proxy_scope` | `game` | `game` 只给游戏进程（推荐，系统代理不动）；`system` 整机走代理（老做法） |
| `proxy_offline` | `0` | `1` = 代理只认本地缓存，未命中直接 404，绝不出网 |
| `client_dir` | `""` | 空 = 自动探测 `BH3.exe`；可填相对/绝对路径 |
| `auto_free_ports` | `1` | `1` = 自动清理本项目残留进程占用的端口；`0` = 只报错不动手 |
| `kiana_console` | `0` | `0` = 服务端无窗口运行（只写日志）；`1` = 开控制台窗口，可敲 GM 指令 |
| `start_game` | `1` | 服务端就绪后自动拉 `app\client\BH3.exe`（带上代理环境变量） |
| `host_override` | `""` | 空 = 每次自动识别 |
| `ports` | 见文件 | mongo/game/http/https/proxy |
| `wait` | 见文件 | 各组件等待秒数 |

## GM 指令（KianaBH3）

新账号默认带 `Admin` 权限（`Config.json` 的 `DefaultPermissions`），
**在游戏里的世界聊天框发 `/指令`** 就能用（默认无窗口，没有控制台可敲）。

| 指令 | 作用 |
|---|---|
| `/valk add -1 l80 s5` | 发放全部角色，等级 80、星级 5（`-1` = 全部） |
| `/valk skill -1` | 全角色技能点满 |
| `/valk level -1 80` | 全角色等级设为 80 |
| `/valk star -1 5` | 全角色星级设为 5 |
| `/giveall weapon` | 全部满星武器 |
| `/giveall stigmata` | 全部满星圣痕 |
| `/giveall material` | 全部材料（金币类给到 9999 万） |
| `/giveall dress` | 全部服装 |
| `/elf add <ID>` | 发放人偶 |
| `/abyss bracket 9` / `/abyss temp 100` | 深渊组别 / 扰动 |
| `/help` | 列出全部指令 |

**批量补数据**：`app\_launch\console_send.py <PID> "指令"` 可把指令注入 KianaBH 的控制台
输入队列（等价于手打，需要 `kiana_console=1` 起在窗口模式）。无窗口模式下用游戏聊天框的 `/指令`。

注意 `l80` / `s5` 的写法是**不带横杠**的（源码 `CommandArg.GetOption` 只认首字母开头），
写成 `-l 80` 会被当成默认值 1。

## 存档与落盘（已改，对齐 7.0）

原版 KianaBH3 是 **write-behind**：玩家数据常驻内存（`DatabaseHelper.UidInstanceMap`），
业务逻辑只改内存对象，`SaveDatabase()` 攒够 **5 分钟** 才批量 UPDATE 一次，
而且 `OnLogoutAsync()` 里一行库都不写。结果是进程被 `taskkill` 或崩溃时，最后一段进度全丢
（实测过：`kiana.db` 停在 18:35:51，之后所有操作消失）。

SQLite 本身没有这个问题——commit 就是落盘。**是应用层把这个实时性吃掉了。**

现在照 7.0 的 `Sql.cs` 改成了近实时：

| 项 | 原版 | 现在 |
|---|---|---|
| 日志模式 | 默认 delete | **WAL**（`journal_mode=wal`）+ `busy_timeout=5000` |
| 脏标记 | 只在心跳里加 uid | **每处理完一个封包就标脏**（`Connection.ProcessMessageAsync`） |
| 刷盘间隔 | 5 分钟 | **3 秒**（`SaveIntervalSeconds` 可调） |
| 断线 | 不写库 | `SaveOnLogout: true`，登出立即落盘 |
| 手动 | 无 | `/save` 指令 |
| 保存线程 | `while(true)` 忙等，烧满一个核 | `Thread.Sleep(1000)`，实测 0% CPU |

实测：`Database saved in 0s` 每 3 秒一次，`/save` 会回“没有待保存的改动”。

**备份注意**：开了 WAL 之后，刚写的数据可能还在 `kiana.db-wal` 里。
备份要么把 `kiana.db` + `kiana.db-wal` + `kiana.db-shm` 三个一起拷，要么先 `/save`
再用 `sqlite3 kiana.db "PRAGMA wal_checkpoint(TRUNCATE);"` 合并。单拷 `kiana.db` 会丢最近的改动。

配置项（`app\server\Config\Config.json` → `ServerOption`）：

| 键 | 默认 | 说明 |
|---|---|---|
| `SaveIntervalSeconds` | `3` | 落盘间隔（秒）。想更保险设 `1`；对性能极敏感可设 `10` |
| `SaveOnLogout` | `true` | 玩家断线立即落盘 |

## 路径 / 端口 / 代理还原（都不写死）

### 路径全部运行时探测

启动器不再假设目录叫什么。规则是「按候选名找 + 特征文件确认」，找不到就扫 `app` 下所有子目录：

| 找什么 | 特征文件 | 候选目录名（按顺序） |
|---|---|---|
| 客户端 | `BH3.exe` | `client`、`8.5`、`client85`、`BH3Client`、`game`，然后全扫 |
| 服务端 | `KianaBH.exe` | `server`、`kiana85`、`kiana`、`KianaBH`，然后全扫 |
| Proxy | `mitmdump.exe` | `proxy`、`Proxy`，然后全扫 |

客户端改名/挪位置都不用改脚本；要强行指定就写死一个：

```json
"client_dir": "app/client"
```

（相对 `D:\BH3\8.5`，也可以填绝对路径）

### 端口冲突：分清「自己的残留」和「别人的程序」

同时检查 **TCP 和 UDP**（KCP 走 21000/UDP，`netstat -p TCP` 是看不到的）：

- `auto_free_ports: 1`（默认）时，占端口的进程**可执行文件在本项目目录内** → 判定为上次没退干净的残留，自动 `taskkill /T /F` 后复查，成功就继续启动
- 别家程序占着 → 打印进程名 + **完整路径** + PID，直接中止，绝不动手
- 停止时同样按端口兜底（`KianaBH.exe` 被改名也能靠 80/TCP + 21000/UDP 认出来），并等待 UDP 释放

### 代理：独立快照，异常退出也能还原

以前快照存在 `.state.json` 里，一旦这个文件被覆盖或删掉就没法还原，系统代理会一直指着已经死掉的 mitmdump（整机像断网）。现在：

- 改系统代理前，把原值单独写到 `app\_launch\.proxy_backup.json`
- 每次 `start` 一开始就自我修复：系统代理（WinINET）或 WinHTTP 还指着本机代理端口、而 mitmdump 没在跑 → 立刻按快照还原，然后继续启动
- `stop` 优先用快照还原，还原后删除快照；`status` 会显示「代理快照：有（上次没还原干净）」
- `ProxyServer` 支持 `http=host:port;https=host:port` 这种多协议写法，不只看完全相等

## 换设备 / 迁移

### 需要带走的

| 路径 | 大小 | 说明 |
|---|---|---|
| `app\client` | **56G** | 客户端本体 + 全部资源（`BH3_Data\StreamingAssets`：Asb 30G / Video 14G / Audio 11G） |
| `%USERPROFILE%\AppData\LocalLow\miHoYo\Honkai Impact 3rd` | 513M | 热更/校验数据（`Data` 290M + `Resources` 223M），不带会重新校验甚至重下 |
| `app\server` | 431M | 服务端（自包含）+ 源码 `Source\` + 存档 `Config\Database\kiana.db` + 143M 资源表 |
| `app\proxy` | 46M | mitmdump + Proxy85.py + 清单缓存 `cache`（25M） |
| `app\_launch`、`app\tools\python`、两个 VBS、`doc\README.md` | 33M | 启停脚本 + 内置 Python |

**资源不用再从公网拉**：55G 本来就在客户端目录，代理 `cache` 里那 25M 是版本清单
（DataVersion / ResourceVersion / manifest），客户端只拿它做比对，比完发现本地齐全就不下载。

### 服务端已改成自包含

`app\server` 用 `dotnet publish -r win-x64 --self-contained` 发布过，
`KianaBH.runtimeconfig.json` 里是 `includedFrameworks`，**新设备不需要装 .NET 9 运行时**。

改了源码之后不用手敲 dotnet，一条命令搞定：

```
app\tools\python\python.exe app\_launch\launch_all.py build
```

它会 `restore + build` 掉 `app\server\Source\KianaBH.sln`，先停掉正在跑的服务端，
再把 `KianaBH.dll / KianaBH.exe / KianaCommon / KianaGameServer / KianaSdkServer`
覆盖到 `app\server`，旧文件备份进 `app\server\_bak_dll_<时间戳>`。
**不会动 `KianaProto.dll` 和自包含运行时**（publish 会重新生成 Proto，体积和原包不一致，保守起见保留原版）。

要整体重做自包含发布（换机器 / 升运行时）：

```
cd app\server\Source
dotnet publish KianaBH/KianaBH.csproj -c Release -r win-x64 --self-contained true -o ..\_publish
```

然后把 `Config`、`Resources` 覆盖回 `app\server`（发布产物不含这两个目录）。

### 离线模式：一字节都不出网

`app\_launch\config.json` 里 `"proxy_offline": 1`（默认 0），打开后 `Proxy85.py`
只认本地 `cache`，未命中直接返回 404 并在日志里点名文件，**不会再去备用 CDN 或真 CDN 拉**。
适合断网、出差、不想走公网的场景。日志里出现 `OFFLINE 未命中本地缓存: xxx` 就是缺文件。

## Python 运行时

解释器连同标准库已经复制到 `app\tools\python`（约 29 MB，只带运行必需部分，
不含 site-packages / test / tkinter），所以不依赖系统 PATH，也不会因为系统 Python 升级而失效。

误删或换机器时重建：

```
python app\_launch\bootstrap_python.py --force
```

## 日志

| 文件 | 内容 |
|---|---|
| `logs\launcher_<日期>.log` | 启停全过程（含每次的 IP、端口、PID） |
| `logs\mongod.log` | MongoDB |
| `logs\mitmproxy.log` / `.err.log` | 仅 mitm 模式 |

## 本次附带修复的一个崩溃

原版（以及反编译出来的源码）`GameServer\Session.cs` 的 `DisconnectProtocol()` 无条件调用
`Player.SaveAll()`。当客户端**在登录成功前断开**（探活、重连、SDK 校验失败）时 `Player` 还是
`null`，这个空引用会抛在线程回调里，直接把整个服务端进程带走，现象就是：

```
<127.0.0.1:xxxxx> KeepAliveNotify
Unhandled exception. System.NullReferenceException: ...
   at PemukulPaku.GameServer.Session.DisconnectProtocol()
```

已在源码里加了判空 + 整段 try/catch 并重新编译。实测连续 3 次"连上就断"后进程仍存活，
16100/80/443 全部正常。

顺手一起修的两处（同一类问题：客户端异常断开的路径没写对）：

| 位置 | 原代码 | 后果 | 改成 |
|---|---|---|---|
| `Session.ClientLoop` | `Read` 返回 0 时 `continue` | 对端关闭后死循环空转一个核 | `break` 走正常断开流程 |
| `Commands\ReadLine.Start` | `ReadLine()` 返回 `null` 时 `continue` | 控制台被重定向/关闭后忙等 | 判 null 后 `Sleep(200)` |

## 资源整包（推荐，一次拉到本地）

备用线路 `https://3rd.ilulu.ink/data/8.5/Honkai_Impact_3rd.7z` 放的就是完整客户端资源
（1980 个文件 / 528 MB，含 `Data\data`、`Resources\ai`、`Resources\event`、`FBData`），有密码。

```bat
app\tools\python\python.exe app\_launch\fetch_cdn.py --full
```

- **断点续传**：中途断了直接再跑一次，会从断点接着下（服务器支持 Range），不会从头来。
- **自动校验**：下完对比 `Content-Length`，不符会自动重试；已完整则跳过下载直接解压。
- 解压目标固定为 `%USERPROFILE%\AppData\LocalLow\miHoYo\Honkai Impact 3rd`，覆盖已有文件。
- 只想下载不解压：加 `--only-download`；包已在本地只想解压：`--extract-only`。

整包拉完后，游戏**不再需要从 CDN 下载任何资源**，进游戏的加载速度只取决于硬盘。

## 排障

| 现象 | 处理 |
|---|---|
| 端口被占用 | 脚本会打印占用进程 PID；先 `一键停止.vbs`，再看是不是别的程序（IIS 占 80 等） |
| 登录卡住 / 一直转圈 | 确认 hosts 里 BH3 标记块没被安全软件删掉；确认 443 在监听 |
| 资源下载 404 | 确认 8891 在监听、`app\BH3\Server\Proxy\cache` 里有对应文件；`fetch_cdn.py --full` 可补齐整包 |
| 下载很慢 / 老断 | 用上面 `fetch_cdn.py --full` 断点续传；别用浏览器下，断了要重来 |
| 整机上网变慢、代理开着但没进程 | 重启后残留的系统代理。跑一次 `status` 会提示，`start` 会自动还原；也可手动关「设置 → 网络 → 代理」 |
| 想回到原版服务端 | 把 `app\_launch\config.json` 的 `server_source` 改成 `original`，或启动加 `--host keep --direct` 无关，改配置即可 |
| 游戏服窗口关了 / 进程没了 | 看 `logs\server.err.log`（崩溃堆栈）和 `logs\launcher_<日期>.log` |
