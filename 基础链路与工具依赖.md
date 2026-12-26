# 崩坏3 8.5 私服 · 基础链路与工具依赖

> 适用：`D:\BH3\8.5`（开发/运行工作区）与 `D:\BH3\8.5server`（对外发布包，结构一致、不含原客户端）。
> 更新：2026-12-24（服务端新增功能、GM 卡池、补丁开关、发布包同步规则已按当前状态校对）。

开发/逆向工具优先用 `C:\bin` 下的：`zig`、`gcc`（MinGW-w64）、`IDA 9.4`、`IDA Python 3.11`、`Il2CppDumper`、`Java`、`apktool`、`ffmpeg`（见 §3）。

---

## 1. 目录总览

```
<root>\
├─ 一键启动.vbs / 一键启动-客户端.vbs / 一键停止.vbs / 一键还原断网（host）.vbs   （纯 ASCII 提权壳）
├─ 使用说明.txt / 基础链路与工具依赖.md（本文件）
├─ app\
│  ├─ _launch\        启动编排：launch_all.py、relaunch_client.py、config.json、
│  │                  bootstrap_python.py、netmon.py、udp_probe.py、shot.py、console_send.py、fetch_cdn.py
│  │                  （`--help` 是历史误重定向垃圾文件，不要带进发布包）
│  ├─ client\         客户端运行目录：BH3.exe、version.dll、p220.dll、libraries.txt、bh3patch.dll/.ini、日志
│  │                  （原客户端不在包内，需解压「崩坏3客户端8.5.7z」到这里，见 §1.1）
│  ├─ server\         KianaBH.exe + KianaBH.dll / KianaGameServer.dll / KianaSdkServer.dll / KianaCommon.dll / KianaProto.dll
│  │   ├─ Config\     Config.json、Hotfix.json、Keys\（证书）、Logs\、Database\kiana.db、
│  │   │               Data\（GM 页面/调参/卡池/开放世界/乐土等文本配置）、Handbook\
│  │   ├─ Resources\  ExcelOutput\（70 张游戏配置表）、TextMap\TextMapEN.json
│  │   ├─ Static\     静态资源（2002 个文件 / 约 512 MB，见 §2.6）
│  │   ├─ Source\     服务端 C# 工程（KianaBH.sln；模块见 §2.7）
│  │   └─ _bak_dll_*\ 历次部署前 DLL 备份（可不进发布包）
│  ├─ proxy\          遗留 mitmproxy 方案（proxy_mode=off 时不启用，保留供回退）
│  ├─ tools\          补丁/逆向/构建/运行脚本（见 §4）
│  └─ _trash_20261219\ 历史产物归档（12 项 9.9 MB，可整目录删）
├─ doc\               开发与排查文档（49 篇，含 装备物品ID表_8.5.xlsx/.csv；关键文档索引见 §6.2）
├─ logs\              launcher_<日期>.log
├─ re\                8.5 逆向产物：ida\（UserAssembly.i64）、work\meta85\、out\dec\、docs\、tools、STATUS.md 等
├─ backup\            备份：HonkaiImpact3_LocalLow_20261113(.7z)、certs_ca_20261219\、upstream\
└─ .workbuddy\memory\ 项目工作日志（YYYY-MM-DD.md）
```

### 1.1 客户端目录（`app\client\`）—— 需自行解压原始客户端

> **必须先解压原始客户端**：把 `崩坏3客户端8.5.7z`（约 56 GiB）解压到 `app\client\`，
> 让 `BH3.exe` 直接出现在 `app\client\` 根下。压缩包内顶层是 `Honkai Impact 3rd game\`，**不要多套这一层**
> （应为 `app\client\BH3.exe`，不是 `app\client\Honkai Impact 3rd game\BH3.exe`）。
> 解压完再用补丁文件覆盖（见下方 ◆）。若 `BH3.exe` 不存在：`一键启动.vbs` 只起服务端，
> `一键启动-客户端.vbs` 会报找不到客户端。

```text
app\client\
├─ BH3.exe / UnityPlayer.dll / BH3Base.dll     ★ 游戏主程序与运行时
├─ ACE-BASE.sys / AntiCheatExpert\             ★ ACE（原包自带；工作区里若被 ACE 自动升级为官方新版属正常）
├─ config.ini / pkg_area_name / pkg_version    ★ 原始配置与版本标记
├─ BH3_Data\                                   ★ 游戏数据主体（约 55 GB）
│  ├─ Managed\Metadata\global-metadata.dat     ★ Morax 加密（解码见 re\work\meta85\decode85.py）
│  ├─ Native\UserAssembly.dll                  ★ il2cpp 程序集（ImageBase 0x180000000）
│  ├─ StreamingAssets\ / Resources\ / Plugins\ ★ 资源与插件
│  └─ level0 / level1 / resources.assets / ... ★ Unity 数据
├─ version.dll                                 ◆ 代理加载器（读同目录 libraries.txt）
├─ p220.dll                                    ◆ 背景 RT 补画（必须排在 bh3patch.dll 之前）
├─ bh3patch.dll / bh3patch.ini                 ◆ 客户端统一静态补丁与开关（源码 app\tools\patch\bh3patch.c）
├─ libraries.txt                               ◆ 两行：p220.dll、bh3patch.dll
├─ hot_script.txt                              ◆ 热脚本示例（hotagent）
├─ keqing_m43_state.txt                        （GM 刻晴 M43 剑气状态文件，运行时生成）
├─ ScreenShot\                                 （运行时生成）
└─ bh3patch.log / p220.log / verhook.log       （运行时日志）
```

---

## 2. 基础链路

### 2.1 启动链路（直连模式，当前）

```
一键启动.vbs → app\_launch\launch_all.py start [--no-game] [--no-browser] [--force] [--direct|--mitm] [--host IP|auto|keep]
  ├─ 读 app\_launch\config.json（当前：server_source=kiana、proxy_mode=off、start_game=1、
  │    auto_fix_host=1、auto_free_ports=1、ports={http:80, https:443, kcp:21000}）
  ├─ 端口检查/清理：80/TCP、443/TCP、21000/UDP（auto_free_ports 只清本项目残留）
  ├─ hosts 检查：缺失自动写入 8.5 直连块（HOSTS_BEGIN/HOSTS_END，53 条）
  ├─ 启动 app\server\KianaBH.exe（cwd = app\server）
  │    ├─ SdkServer（Kestrel）：HTTP 0.0.0.0:80 + HTTPS 0.0.0.0:443（证书 Config/Keys/leaf.pfx，密码 kiana）
  │    │    ├─ 静态资源 Static\（UseStaticFiles + 无 .unity3d 后缀自动补）
  │    │    ├─ 账号/分发/SDK 接口 + SessionCompat 兼容桩
  │    │    └─ 网页 GM：/gm、/gm/gacha、/gm/config/...、/gm/api/...（见 §2.5）
  │    ├─ KCP 网关（UDP 21000）：游戏协议
  │    ├─ SQLite 存档：Config\Database\kiana.db（SaveIntervalSeconds=3 自动落盘）
  │    └─ 日志：Config\Logs\<yyyy-MM-dd>-<n>.log
  ├─ 服务端就绪后自动用默认浏览器打开 http://127.0.0.1/gm（--no-browser 或 BH3_NO_BROWSER=1 关闭）
  ├─ 启动客户端 BH3.exe（若 start_game=1；清代理变量；按 re\_inject_always.txt 预注入 bh3rpc.dll）
  └─ 结束
```

常用命令：

```bat
app\tools\python\python.exe app\_launch\launch_all.py status
app\tools\python\python.exe app\_launch\launch_all.py stop
app\tools\python\python.exe app\_launch\launch_all.py restart
app\tools\python\python.exe app\_launch\launch_all.py start --no-game     :: 只起服务端
app\tools\python\python.exe app\_launch\launch_all.py restore-hosts       :: 还原 hosts（一键还原断网 同）
app\tools\python\python.exe app\_launch\relaunch_client.py [--fast]       :: 只重启客户端
app\tools\python\python.exe app\_launch\launch_all.py build               :: 重编译服务端并部署
```

- 端口：**HTTP 80 / HTTPS 443 / KCP 21000（UDP）**；`proxy_mode=off` 时不起 mitmdump、不设 8891。
- 直连原理：hosts 把 SDK/资源域名指向 `127.0.0.1`（完整清单见附录 A.1）→ Kestrel 直接应答；
  **8.5 客户端不校验证书链**，用自签 `leaf.pfx` 即可，无需安装任何受信任 CA（旧 CA 归档 `backup\certs_ca_20261219\`）。
- 资源（DataVersion / ResourceVersion / build.status / patchconfig / .unity3d）由 `Static\` 直接提供。

### 2.2 客户端注入链路

```
BH3.exe
  ├─ version.dll（读同目录 libraries.txt）
  │    ├─ p220.dll      背景 RT 补画（先加载）
  │    └─ bh3patch.dll  统一静态补丁（配置 bh3patch.ini，日志 bh3patch.log）
  └─ re\_inject_always.txt → 启动器启动前注入 bh3rpc.dll（当前写死绝对路径 D:\BH3\8.5\app\tools\bin\bh3rpc.dll）
```

- `libraries.txt` 只有两行：`p220.dll`、`bh3patch.dll`；其余历史 DLL 已清到 `app\_trash_20261219\`。
- 临时观测/排障一律走 `bh3rpc`（`hooklog` / `hookstat` / `hookoff` / `read` / `write`），不再新增诊断 DLL。

### 2.3 bh3patch.dll 补丁分组（`app\client\bh3patch.ini`）

> 补丁全部在 `app\tools\patch\bh3patch.c`；ini 缺省值为 1（开）/0（关），文件不存在按默认运行。
> 除 `[team]`（每次点击热读）及 GM 命令文件触发的 `[keqing] patch` / `[mainui]` 外，其余在注入安装时读取，**改后需重启客户端**。
> 具体 RVA/原字节校验以 `bh3patch.c` 注释与 ini 注释为准（下表为功能总览）。

| INI 段 | 键（默认） | 作用 | 关键点 |
|---|---|---|---|
| `[patch]` | `v2_to_v1` `v2_buttons` `anim` | A/B/C 组：主界面/页面 prefab V2→V1、21 处按钮绑定判空汇流、`ResetAnimationOnSetActive` 空实现 | `anim` 站点 `0x8E457C0` |
| `[patch]` | `mapbtn` `avatarbtn` | 出击按钮→旧地图页 `WorldMapPageContext`（`0x8E54600`）；女武神按钮→旧角色页 `AvatarOverviewPageContext`（`0x8E54360`） | A/B 组配套 |
| `[avatar]` | `page_type=0` | 旧角色页 `PageType`（枚举，非开关） | 11/12 手搓会因缺配队数据崩溃，保持 0 |
| `[card]` | `enabled=1` `entry_id=2002` `entry_index=0` | 旧地图页卡片装载/点击 hook | `RefreshContainerData 0x8B09D00`、`DoClickAction 0x8B0FBB0` |
| `[entry]` | `enabled=1` `mode=2` `delay_ms=150` | 卡片点击→旧深渊入口；mode 0=强制迪拉克(2) / 1=强制量子(3) / 2=跟随服务端 | 与 GM 切换 selected_type 联动 |
| `[team]` | `enabled=1` `replace=1` `level_type=37` `ow_level_type=11` `exboss_level_type=15` `ultra_level_type=60` `avatar_fallback=101` | E 组：量子/迪拉克/记忆战场/超弦准备页「选定队伍」替换为旧角色页(type=2) | hook `MonoTeamMember.OnClick 0x7DDC1B0`；`ShowPage 0x8C1F580`；**每次点击热读** |
| `[keqing]` | `visible=1` `visible_int=1` `avatar_id=2001` `patch=1` | 刻晴角色列表可见 + 主线程安全刻晴 M43 剑气补丁（GM 页写 `keqing_m43.cmd` 触发） | `0x8C70AF0/0x8C70990/0x8C70D70` |
| `[playerinfo]` | `enabled=1` | 主界面左上角个人信息手动加载（V1 无 V2 数据） | F 组 |
| `[chatbar]` | `hide_placeholder=1` | 隐藏主界面 V1 聊天条占位文字与红包按钮 | F2 组 |
| `[mainpage]` | `hide_avatar_entry=1` | 隐藏主界面底部中央人物头像入口 | N 组 |
| `[mainui]` | `enabled=1` | 主线程安全一键隐藏主界面全部 UI（GM 页写 `main_ui_hide.cmd`） | 轮询 `BaseMonoCanvas.Update` |
| `[detail]` | `typetext_guard=1` | 旧角色页 WeaponTab 缺 TypeText 判空（`0x5FC1F1C`） | G 组 |
| `[detail]` | `skill_lock_unlock=1` `overview_skill_unlock=1` | 角色详情 SkillTab / 角色页技能入口强制解锁 | `0x4A77D09` / `0x90654F6` |
| `[detail]` | `gacha_entry_unlock=1` | 补给页抽卡入口强制显示（跳过 UnlockByTutorial(6)） | `0x75A6D93`，G5 |
| `[detail]` | `max_num_tip_skip=1` | 跳过白名单材料数量满上限提示（两站点 `0x75978D0`、`0x7597590` 改 `xor eax,eax; ret`） | G6 |
| `[detail]` | `lua_qtfix=1` | 量子奇点 20 场盘 `ChangeHardLevel` 越界 Lua 补丁（hook `lua_gettop`，>20 索引 -15） | G4（Lua 侧） |
| `[stigma]` | `meta_fallback=1` `fallback_id=30003` | 圣痕元数据查不到时回退旧圣痕，避免登录装备列表 NRE 截断 | H 组，`0xD4741B0` |
| `[nre]` | `login_ui=1` | 登录阶段主界面 UI 判空兜底（聊天板/红点/周报） | I 组 |
| `[cardimg]` | `log=1` | 卡片图片重载探测日志（`SetImageAsync 0x8B0B9D0`） | J 组，仅日志 |
| `[cover]` `[titleimg]` | `enabled=1` `entry_id=2002` `image_off=0x60/0x48` + `path` | 旧地图页卡片封面图/标题图替换 | 目标卡 `Cover_8` / `Cover_Title8` |
| `[sound]` | `btn_old=1` `bank_load=1` | 新版按钮音→旧版 UI_Click（`0x105CDB70`）；旧角色页选中加载 MainMenu 语音 bank（`0x90532F0`） | K / L 组 |
| `[grandkey]` | `skill_unlock=1` | 神之键详情页技能行（属性技能/意识同步）解锁 | M 组，`0x4A42990` |

- 补丁只维护 `app\tools\patch\bh3patch.c` 一份；临时 hook 用 `bh3rpc`。写静态补丁前必须校验原字节，且 prologue 长度落指令边界（教训：`0x7B4BD30` 序言 19 字节，写 18 字节会切在指令中间直接 AV）。
- 2026-12-24 曾试过给后崩坏书2 出击校验加 G8 静态补丁，因手算 RVA 错误导致客户端崩溃，已整体回滚并从 `bh3patch.c/.ini` 移除；DLC2 问题最终通过服务端数据（601 实体状态）解决。

### 2.4 关键业务链路（请求 → 处理器 → 数据）

```
① 旧页 / 编队 → 三深渊与记忆战场
   主界面（V1 补丁）→ 出击按钮 → 旧地图页 WorldMapPageContext → 卡片(eid=2002)
     → [entry] mode=2 跟随服务端 3433 cur_status → 3419 GetOpenworldEndlessDataReq(type=2/3)
     → 3426 StageInner → 3438 BattleBegin → 3440 BattleEnd → 3448 SetGroupProgress → 3424 FinishMonsterGroup
   各模式准备页「选定队伍」（levelType 37/11/15/60）→ [team] 替换旧角色页(type=2)
   服务端：GameServer/Game/Abyss/OwEndless{Config,Tables,State,Items,Tuning}.cs；进度 abyss_state.json，调参 abyss_ow.json
   超弦/记忆战场：UltraEndless*、ExBossService + exboss_state.json / ultra_endless_state.json

② 补给卡池（服务端 + GM 卡池设置）
   /gm → 卡池设置 → /gm/gacha → 选 UP/候选 → POST /gm/api/gacha/pool1|pool2
     → 写 Config/Data/gacha_pool_<id>.json → GachaCatalog.Load() 文本比对热加载
       （基础池 gacha_85.json 普通掉落保留 + 覆盖文件 featured/pity 特殊掉落替换）
   客户端退出补给页再进 → GetGachaDisplayReq → GachaService.BuildDisplay（读同一份合并池）
   抽卡：GachaReq → 权重 + 两档保底（10 / 100）→ 补给卡 1101~1115 锁定不扣（水晶按池价扣）；
       抽到的武器/圣痕只回显 GachaRsp.itemList 不入库；材料/角色卡/碎片/能量照旧

③ 编年史（ExtraStory）
   登录：GetExtraStoryDataReq(231) → 232（ExtraStoryChapter/Area/Act 三表，27 章/57 区域/120 act，MinPlayerLevel=0）
   打开地图页：GetExtraStoryDataReq 已下发章节 → 点章节卡片 → GetExtraStoryActivityActReq(233) → 234 ActList
   客户端顺带查询：GetExtraStoryChallengeModeDataReq(502) → 503 Succ
   处理器：Server/Packet/Recv/Story/HandlerGetExtraStory{Data,ActivityAct,ChallengeModeData}Req.cs

④ 开放世界（普通 8 图 + 后崩坏书 1/2）
   GetNewOpenworldReq(4496) → 4497（8 图：1/2/301/401/601/701/801/1001）
   GetOpenworldMapReq(4498) → 4499（委托/科技/出生点/区域实体状态；601 用 ow_70.json map_defaults）
   601 进入：GetOpenworldStageReq(4460) → 4461（ScDLC 6 角色 avatar_list）→ OpenworldStageBeginReq(4462) → 4463
   DLC 401 / ScDLC 601 / 编年史 / 科技 / 爬塔处理器见 §2.7

⑤ 往世乐土（GodWar）
   GetGodWarReq(6150) → 6151（godwar_70.json 全量常量：tales/weekly/room_events/buff 等）
   大厅/选角/进层/刻印/商店/结算：GodWar70*.cs 统一 Dispatch；StageBegin/StageEnd 挂接
```

### 2.5 服务端网页 GM

- 页面：`http://127.0.0.1/gm`（默认仅本机；`Config\Data\abyss_ow.json` 的 `allow_remote: true` 可放开）
- 一键启动会自动打开浏览器；`--no-browser` 或 `BH3_NO_BROWSER=1` 关闭。
- 已实现控制器（`SdkServer\Handlers\Gm\`）：

| 控制器 | 路由 | 功能 |
|---|---|---|
| `GmEndlessController` | `GET /gm`、`GET /gm/config/{key}`（+`/xlsx`）、`/gm/api/endless`、`/gm/api/endless/{dirac,quantum,ultra,select,reset,configs}` | 主页面与三套深渊（迪拉克/量子/超弦）调参、配置表查看、清进度；改配置 ID 会清对应模式进度 |
| `GmWeatherController` | `GET/POST /gm/api/weather` | 主界面舰桥天气（锁定/自动取真实天气），热加载 `weather.json` |
| `GmWarshipController` | `GET/POST /gm/api/warship` | EVA 舰桥主题/模块开关 |
| `GmHookController` | `GET /gm/api/hooks`、`POST /gm/api/hook` | 外部命令（读 `app\server\gm_hooks.json`；刻晴 M43 等） |
| `GmItemController` | `GET /gm/api/item_info?id=`、`POST /gm/api/give_item` | 按 ID 查/发道具（`item_catalog_85.json`：武器1702/圣痕2689/材料7497/角色115） |
| `GmGachaController` | `GET /gm/gacha`、`GET /gm/api/gacha/{index,state}`、`POST /gm/api/gacha/{pool1,pool2}` | 卡池设置页（`gacha.html` + `gm_gacha_index.json`）；保存写 `gacha_pool_<id>.json` 并热加载 |
| `GmPlaceholderController` | `/gm/api/{sessions,commands,exec,tower*}` | 旧占位（会话/命令/爬塔/单人无限深渊）保留 |

- GM 相关数据文件（`app\server\Config\Data\`）：`gm.html`、`gacha.html`、`gm_config*.html`、`gm_gacha_index.json`、`item_catalog_85.json`、`abyss_ow.json`、`ultra_endless.json`、`weather.json`、`grandkey.json`、`homology.json`、`adventure.json`、`getconfig_official.bin`（GetConfigRsp 公告）。
- 改 GM 静态页（`gm.html` / `gacha.html` / `gm_config*.html`）后刷新浏览器即可，无需重启服务端；通过 GM 页保存的深渊调参 / 卡池 / 天气由对应控制器立即应用（文件热加载或直接生效）。

### 2.6 静态资源与兼容接口（`app\server\Source\SdkServer`）

- `UseStaticFiles` 直接出 `Config.Path.StaticPath`（默认 `Static`），`ServeUnknownFileTypes=true`（`.unity3d`/`.xmf`/`.status` 等）；中间件对无 `.unity3d` 后缀但对应文件存在的请求自动补后缀。
- `SessionCompatController` 补齐上游未实现接口（retcode=0）：`POST /{productName}/combo/red_dot/list`、`GET /common/{productName}/announcement/api/getAlertAnn|getAlertPic`、`GET /combo/box/api/config/sw/precache`、`GET /admin/mi18n/{*remainder}`（`{"version":74}`）。
- `Static\` 组成（2002 文件 / 约 512 MB）：
  - `asset_bundle\usa01\1.1\data\editor_compressed\`：DataVersion.unity3d / patch\patchconfig.xmf / build.status
  - `...\data\editor_compressed\data\*.unity3d`（531 个资源包）
  - `...\event\editor_compressed\event\**`（1446 个文件：1441 个 .unity3d + 5 个 .tmp）
  - `...\event\`（build.status + android/editor/iphone 三份 ResourceVersion.unity3d）
  - `...\ai\editor_compressed\`（ResourceVersion / build.status）、`asset_bundle\eur01\1.1\...`（9 个）、`tmp\com.miHoYo.bh3global\{Audio,StreamingAsb,Video}`（7 个）

### 2.7 服务端功能模块与数据总览

`Source\GameServer\Game\`：`Abyss` `Activity` `Adventure` `Avatar` `Chat` `Collection` `Elf` `ExBoss` `Gacha` `GodWar` `Inventory` `OpenWorld` `Player`；
请求处理器在 `Source\GameServer\Server\Packet\Recv\<模块>\` 与 `Send\<模块>\`（按 CmdId 注册，日志会打印 `Recv:/Send:` 便于对包）。

| 功能 | 核心源码 | 配置/数据（`Config\Data\` 或 `Resources\`） | 备注 |
|---|---|---|---|
| 玩家/角色/装备/背包 | `Game/Avatar`、`Game/Inventory`、`Common/Database/Player/PlayerData.cs` | `Resources\ExcelOutput\*.json` | 角色/装备/材料/碎片；装备上限动态 `max(1000, count+200)`（`GameConstants.INVENTORY_EQUIPMENT_SLACK=200`） |
| 圣痕词缀 | `Game/Inventory/StigmataAffixService.cs` + `Recv/...` | 服务端内置 30 词缀池 | Refine/Select/Promote，模具自动补 9999；不扣材料（对齐 7.0apk） |
| 预设队伍/装备方案 | `PlayerData` 的 `CustomAvatarTeamList/AvatarTeamList/AvatarEquipSuiteList` + Team/Suite handlers | 存档 JSON 列 | 增删改查 + Select 调 `EquipAvatarEquipSuite` |
| 补给卡池 | `Game/Gacha/GachaCatalog.cs`、`GachaService.cs` | `gacha_85.json` + `gacha_pool_1.json`/`gacha_pool_2.json` | 热加载；不扣补给卡、装备不入库；GM 卡池页可改 UP/候选 |
| 开放世界（8 图） | `Game/OpenWorld/OwOpenWorld70.cs`、`Recv/OpenWorld/*.cs` | `ow_70.json`（quests/cycles/story_ids 1556/map_defaults 等） | 1/2/301/401/601/701/801/1001；601 实体状态全 2 才可出击 |
| 后崩坏书 1/2（DLC/ScDLC） | `Recv/DLC/Dlc70Handlers.cs`、`ScDlc70Handlers.cs` | `ow_70.json` | 401 地图、601 剧情/每日/爬塔/复活；`Fever.Level=30` |
| 编年史（ExtraStory） | `Recv/Story/HandlerGetExtraStory*.cs`、`Send/Story/PacketGetExtraStoryDataRsp.cs` | `Resources\ExcelOutput\ExtraStory{Chapter,Area,Act}.json` | 231/233/502 已实现；235/237 成就类暂未实现（会报 No handler found） |
| 往世乐土（GodWar） | `Game/GodWar/GodWar70*.cs`、`Recv/GodWar/*.cs`、`Recv/Test/Handler*GodWar*` | `godwar_70.json`；`ExcelOutput\GodWarRelationData.json`、`GodWarTaleSchedule.json` | 24 个请求方法 + StageBegin/StageEnd 挂接；`GetEquipmentDataRsp` 叠加乐土材料 |
| 三深渊 | `Game/Abyss/OwEndless*.cs`、`Recv/Endless`、`Send/Endless` | `abyss_ow.json`（调参）、`ultra_endless.json`、`abyss_state.json`、`ultra_endless_state.json` | 迪拉克/量子/超弦；结束时间动态 now+7d（`OwEndlessConfig.PeriodEnd`） |
| 记忆战场 | `Game/ExBoss/ExBossService.cs` | `exboss_state.json` | `GetExBossScheduleRsp.EndTime=now+7d`，BeginTime 仍周二04:00 周起点 |
| 活动/其他 | `Game/Activity`、`Adventure`、`Collection`、`Chat`、`Elf`、`Recv/*` | `adventure.json`、`getconfig_official.bin` 等 | 部分活动请求未实现（日志 `No handler found`，已知项） |
| GM | `SdkServer\Handlers\Gm\*.cs` | `gm.html`、`gacha.html`、`gm_hooks.json` 等 | 见 §2.5 |

- 开放世界/编年史/乐土/卡池的细节与排查记录见 `doc\`：`开放世界四图补全_7.0apk对齐_20261224.md`、`补给卡池_8.5服务端实现_20261223.md`、`往世乐土_7.0apk对齐_20261224.md`、`编年史章节活动处理_20261224.md`、`圣痕词缀系统对齐7.0apk_20261223.md`、`预设队伍与装备方案协议实现_20261223.md`、`GM面板_卡池设置_20261224.md`、`GM面板_按ID发放道具_20261223.md`、`活动结束日期动态化_四玩法_20261224.md` 等。
- `GetClientDataRsp` 按 `(Type,Id)` 精确匹配（不再全量下发），`CLIENT_DATA_AUGMENT_PERFORMANCE(5,0)` 返回 7.0apk 默认 blob（后崩2 进入所需）。

---

## 3. 开发工具（优先使用 `C:\bin`）

`C:\bin` 是开发机约定路径，不在包内，缺失不影响启动与游玩；项目脚本不写死这些路径。

| 工具 | 路径（开发机约定） | 版本/说明 | 用途 |
|---|---|---|---|
| zig | `C:\bin\zig-x86_64-windows-0.17.1\zig.exe` | 0.17.1 | 编译 `bh3patch.c` / `p220.c` / `bh3rpc.c` 等原生 DLL（首选） |
| MinGW-w64 | `C:\bin\mingw64\bin\gcc.exe` | GCC 16.2.0 (ucrt) | 备用 C/C++ 编译器、objdump 等 |
| IDA | `C:\bin\IDA94ProBable_CN\ida.exe` | IDA 9.4 Pro | 反编译 `UserAssembly.dll`（`re\ida\UserAssembly.i64`） |
| IDA Python | `C:\bin\IDA94ProBable_CN\python311\python.exe` | Python 3.11.9 | IDA 脚本用（仅开发用，别跑启动器） |
| Il2CppDumper | `C:\bin\Il2CppDumper-win-v6.7.46\Il2CppDumper.exe` | v6.7.46 | 元数据/符号转储（DummyDll、script.json） |
| Java | `C:\bin\Java\jdk-17` / `jdk-21` | JDK 17/21 | 运行 apktool / jar 工具 |
| apktool | `C:\bin\apktool_2.9.3.jar` | 2.9.3 | 反编译/回编 APK（参考 7.0apk） |
| ffmpeg | `C:\bin\ffmpeg\bin\ffmpeg.exe` | — | 资源/视频处理 |
| python.lnk | `C:\bin\python.lnk` | 指向 IDA Python 3.11 | 快捷入口 |

**示例：编译客户端补丁 DLL**

```bat
cd app\tools\patch
C:\bin\zig-x86_64-windows-0.17.1\zig.exe cc -target x86_64-windows-gnu -shared -O2 -o bh3patch.dll bh3patch.c
copy /Y bh3patch.dll ..\..\client\bh3patch.dll
```

（也可用 `C:\bin\mingw64\bin\gcc.exe -shared -O2 -o bh3patch.dll bh3patch.c`。）

---

## 4. 项目内工具（`app\tools` / `re`）

| 路径（相对 `<root>`） | 说明 |
|---|---|
| `app\tools\python\python.exe` | **随包最小 Python 运行时**（3.13.14，约 33 MB，仅标准库）；启动器/脚本统一用它 |
| `app\_launch\bootstrap_python.py` | 重建上面的 Python 运行时（`--force` 覆盖，`--source` 指定源） |
| `app\_launch\launch_all.py` | 一键启停/状态/构建/端口清理/hosts 维护/直连或代理决策（参数见 §2.1） |
| `app\_launch\config.json` | 启动器配置（当前 `proxy_mode=off`、`server_source=kiana`） |
| `app\_launch\relaunch_client.py` / `app\tools\live\relaunch.py` | 只重启客户端（带预注入） |
| `app\_launch\netmon.py` / `udp_probe.py` / `shot.py` / `console_send.py` | 抓包/探针/截图/控制台辅助 |
| `app\tools\patch\bh3patch.c` | **唯一客户端补丁源码**（见 §2.3；`*.bak_before_*` 为历史备份） |
| `app\tools\patch\bh3patch.dll` | 编译产物（当前工作区未常驻，编译后生成并复制到 `app\client\bh3patch.dll`） |
| `app\tools\patches\p220.c` | 背景 RT 补画源码（对应 `app\client\p220.dll`） |
| `app\tools\patch\luadump.c` | Lua 字节码 dump 工具 |
| `app\tools\build\bh3rpc.c` | `bh3rpc.dll`（进程内 RPC：alloc/write/read/call/hooklog/hookstat/hookoff） |
| `app\tools\bin\bh3rpc.dll` + `_rpc\` | 预注入用 DLL 与文件协议目录（`re\_inject_always.txt` 指向它） |
| `app\tools\live\bh3rpc.py` | bh3rpc 控制端（注入 + 文件协议 + 子命令封装）；同目录 `relaunch.py`、`dump85.py`、`hook_one.py`、`find_lit.py`、`snap_ui.py` 等 |
| `app\tools\lib\{kitcfg.py,tbl85.py}` + `app\tools\kit.json` + `live\const_runtime.json` | 运行脚本依赖（路径解析/运行时表；发布包需要） |
| `app\tools\gen_gacha_index_85.py` | 生成 GM 卡池候选索引 `Config\Data\gm_gacha_index.json`（`--apply` 写入；角色108/武器354/圣痕729/套装181） |
| `app\tools\keqing_m43_gm.py` / `keqing_m43_kit.py` | 刻晴 M43 剑气 GM 状态/工具 |
| `app\tools\main_ui_hide.py` | 写 `main_ui_hide.cmd` 触发主界面 UI 隐藏 |
| `app\tools\hot\` | `hotagent.c/.dll`（热脚本宿主）与 Lua 5.1 字节码解析脚本 |
| `app\tools\pipeline\`、`data\`、`ida\`、`docs\` | 元数据/IDA 批量分析管线、映射表、工具文档 |
| `re\_inject_always.txt` | 启动注入列表（当前：`D:\BH3\8.5\app\tools\bin\bh3rpc.dll`） |
| `re\work\meta85\decode85.py` | 8.5 `global-metadata.dat` 解码器 |
| `re\ida\UserAssembly.i64` | 8.5 IDA 数据库（被 IDA 占用时 grep 会锁文件，优先看 `re\out\dec\*.c`） |
| `re\out\dec\` | 8.5 反编译 C 伪代码 |
| `re\ida\ida_query_server.py` | 本地 IDA HTTP 查询服务（默认 `127.0.0.1:18080`，提供 search/decompile/xrefs/disasm） |
| `backup\HonkaiImpact3_LocalLow_20261113\` | 客户端 LocalLow 备份（`Data\` 542 个 + `Resources\event\` 1446 个） |
| `backup\certs_ca_20261219\` | 旧 CA 证书与 CA 版 leaf（回退用） |
| `backup\upstream\` | 上游 KianaBH3 8.5.0 源码与资源库克隆（含 GodWar 缺失表等对照资源） |

---

## 5. 构建与部署速查

### 5.1 服务端（C# / .NET 9）

```bat
cd app\server\Source
dotnet build KianaBH\KianaBH.csproj -c Release -v q --nologo
:: 产物在 KianaBH\bin\Release\net9.0\（KianaGameServer.dll / KianaSdkServer.dll / KianaCommon.dll / KianaBH.dll）

:: 部署（先停服，再拷变更的 DLL，再起服）
app\tools\python\python.exe app\_launch\launch_all.py stop
copy /Y app\server\Source\KianaBH\bin\Release\net9.0\KianaGameServer.dll app\server\
copy /Y app\server\Source\KianaBH\bin\Release\net9.0\KianaSdkServer.dll  app\server\   :: 仅改 SdkServer 时需要
copy /Y app\server\Source\KianaBH\bin\Release\net9.0\KianaCommon.dll      app\server\   :: 仅改 Common 时需要
app\tools\python\python.exe app\_launch\launch_all.py start --no-game
```

- 改 `GameServer\**` → `KianaGameServer.dll`；改 `SdkServer\**` → `KianaSdkServer.dll`；改 `Common\**` → `KianaCommon.dll`（以及可能受影响的 GameServer）。
- 热加载项（改文件即生效，无需重启/重编）：`Config\Data\gacha_85.json` 与 `gacha_pool_<id>.json`（文本比对）、`abyss_ow.json`、`ultra_endless.json`、`weather.json`、`ow_70.json`（`OwOpenWorld70` 静态缓存，首次读取后进程内缓存，改动后建议重启验证）、GM 静态页/HTML。
- HTTPS 配置：`Config\Config.json` 的 `HttpServer`（`HttpsPort` 443、`CertPath` `Config/Keys/leaf.pfx`、`CertPassword` `kiana`）；静态目录 `Path.StaticPath`。
- 每次换 DLL 前建议把旧 DLL 备份到 `app\server\_bak_dll_<日期>_<主题>\`。

### 5.2 客户端补丁

改 `app\tools\patch\bh3patch.c` → 按 §3 编译 → 覆盖 `app\client\bh3patch.dll` → 重启客户端（`relaunch_client.py --fast` 或一键启动-客户端）。
改 `bh3patch.ini`：`[team]` 每次点击热读；其余段安装时读一次，需重启客户端（`[keqing] patch` / `[mainui]` 由 GM 命令触发）。

### 5.3 发布包 `D:\BH3\8.5server` 同步

发布包 = 根目录脚本/说明 + `doc\` + `re\work\meta85\` + `app\_launch\` + `app\tools\{python,live,lib,bin,kit.json,patch,patches,gen_gacha_index_85.py}` + `app\client\` 补丁文件 + `app\server\` 运行文件与 `Source\`（无 `bin/obj`、无 `Logs`、无 `_bak_dll_*`、无 `*.bak*`）。
详见 `doc\发布流程_8.5server打包_20261222.md`。日常增量同步清单：

| 工作区变更 | 同步到 `8.5server` |
|---|---|
| `app\server\*.dll`（KianaGameServer/KianaSdkServer/KianaCommon/KianaBH） | `app\server\` 对应 DLL |
| `app\server\Source\**` | `app\server\Source\**`（排除 `bin/obj`、`*.bak*`） |
| `app\server\Config\Data\**` 配置/页面/卡池/调参（**不含** `*_state.json` 进度与 `Logs`） | `app\server\Config\Data\` 同名文件（`gacha_pool_*.json`、`ow_70.json`、`godwar_70.json`、`gm_gacha_index.json`、`gacha.html` 等） |
| `app\server\Resources\ExcelOutput\**` | `app\server\Resources\ExcelOutput\`（如补入的 `GodWarRelationData.json`、`GodWarTaleSchedule.json`） |
| `app\tools\patch\bh3patch.c`、`app\client\bh3patch.*`、`app\tools\gen_gacha_index_85.py` | 对应路径 |
| `doc\**`、`基础链路与工具依赖.md` | 同路径 |
| 存档 `Config\Database\kiana.db` | 默认**不同步**（发布包用自带干净种子库；确需迁移存档请单独按 `发布流程` §2.5 做 SQLite backup 快照） |
| `exboss_state.json`、`ultra_endless_state.json`、`abyss_state.json` | 运行进度，不同步（各环境独立） |

同步后自检：MD5 一致性 + 启动发布包服务端做冒烟（`Game server listening` / 资源加载无缺失 / `curl http://127.0.0.1/gm` 200 / `/gm/api/gacha/state` 返回与配置一致）。

### 5.4 热 hook（不改 DLL、不重启）

```bat
:: 客户端已启动（launch / relaunch_client.py 会按 re\_inject_always.txt 自动注入 bh3rpc）
app\tools\python\python.exe app\tools\live\bh3rpc.py info
:: Python：Agent(exe="BH3.exe").send("hooklog", hex(va), "tag") / send("hookstat") / send("hookoff", hex(va))
:: 也可用 ida_query_server：search / decompile / xrefs / disasm
```

> `hooklog` 只读、最多 12 个站点（满后需重启客户端清表）、可 `hookstat`/`hookoff`；**不要**用它改写逻辑，写错 prologue 会 AV。

---

## 6. 关键配置 / 日志 / 数据 / 文档速查

### 6.1 配置与运行文件

| 项 | 路径（相对 `<root>`） |
|---|---|
| 启动器配置 | `app\_launch\config.json` |
| 服务端配置 | `app\server\Config\Config.json`、`Hotfix.json` |
| 服务端 HTTPS 证书 | `app\server\Config\Keys\leaf.pfx`（+ `leaf.crt`/`leaf.key`/`selfsign.cnf`、`KianaBH.pfx`） |
| 静态资源目录 | `app\server\Static\`（2002 文件 / 512 MB） |
| 服务端日志 | `app\server\Config\Logs\<yyyy-MM-dd>-<n>.log` |
| 启动器日志 | `logs\launcher_<日期>.log` |
| 客户端补丁日志/开关 | `app\client\bh3patch.log` / `app\client\bh3patch.ini` |
| 客户端加载/注入列表 | `app\client\libraries.txt`、`re\_inject_always.txt` |
| 玩家存档 | `app\server\Config\Database\kiana.db`（3 秒自动落盘，改库先停服 + 备份） |
| 深渊调参/进度 | `app\server\Config\Data\abyss_ow.json`、`ultra_endless.json`；进度 `abyss_state.json`、`ultra_endless_state.json`、`exboss_state.json` |
| 卡池配置/覆盖/索引/页面 | `gacha_85.json`、`gacha_pool_1.json`、`gacha_pool_2.json`（备份 `gacha_backups\`）、`gm_gacha_index.json`、`gacha.html` |
| 开放世界/乐土配置 | `ow_70.json`、`godwar_70.json`（+ `Resources\ExcelOutput\GodWarRelationData.json`、`GodWarTaleSchedule.json`） |
| 天气/舰桥/道具目录/公告 | `weather.json`、`grandkey.json`、`homology.json`、`item_catalog_85.json`、`getconfig_official.bin` |
| 8.5 客户端二进制/元数据 | `app\client\BH3_Data\Native\UserAssembly.dll`、`Managed\Metadata\global-metadata.dat` |
| hosts 修改 | `C:\Windows\System32\drivers\etc\hosts`（系统文件；由 `launch_all.py` 维护 8.5 直连块） |

### 6.2 关键文档（`doc\`）

| 主题 | 文档 |
|---|---|
| 发布包打包与同步 | `发布流程_8.5server打包_20261222.md` |
| GM 面板 | `GM面板_卡池设置_20261224.md`、`GM面板_按ID发放道具_20261223.md`、`服务端_三深渊GM控制_20261220.md`、`服务端_GM舰桥天气_20261220.md`、`服务端_EVA舰桥GM_20261220.md`、`服务端_刻晴M43剑气GM_20261220.md` |
| 补给卡池 | `补给卡池_8.5服务端实现_20261223.md`（含 §8 入口补丁、§9 上限提示补丁、§10 目标效果） |
| 开放世界 / 后崩坏书 / 编年史 | `开放世界四图补全_7.0apk对齐_20261224.md`、`编年史章节活动处理_20261224.md` |
| 往世乐土 | `往世乐土_7.0apk对齐_20261224.md` |
| 圣痕词缀 / 预设队伍 | `圣痕词缀系统对齐7.0apk_20261223.md`、`预设队伍与装备方案协议实现_20261223.md` |
| 活动时间 | `活动结束日期动态化_四玩法_20261224.md` |
| 旧页/旧角色/编队改造 | `旧配队页改造_各模式接入旧角色页_20261223.md`、`冻结基线v1_旧版地图页_20261217.md`、`冻结基线v2_旧角色页_20261217.md`、`旧版地图页链路核查_8.5_20261217.md` |
| 客户端补丁/注入/主界面 | `客户端DLL注入检查_20261217.md`、`补丁全关状态记录_20261219.md`、`主界面底部人物头像图标隐藏_20261224.md`、`主界面聊天条占位文字与红包按钮隐藏_20261223.md`、`主界面任务图标中心空白排查_20261223.md`、`主界面隐藏全部UI_操作记录_20261221.md`、`主界面个人信息手动加载_现状与做法_20261220.md` |
| 逆向/元数据/音频 | `元数据_8.5_对照7.0完整算法_20261216.md`、`Wwise音频定位提取链路_20261221.md`、`地铁舰桥音频提取与解码_20261221.md`、`服务端架构评估.md`、`服务端结构解析.md`、`README.md` |

---

## 7. 注意事项

- `UserAssembly.dll` 的 RVA 全部相对 ImageBase `0x180000000`；写静态补丁入口前必须校验原字节，prologue 长度必须落在指令边界。
- `p220.dll` 必须在 `bh3patch.dll` 之前加载（`libraries.txt` 顺序）。
- **补丁只维护一份** `app\tools\patch\bh3patch.c`；不要新增独立 hook DLL。临时观测用 `bh3rpc` 的 `hooklog`，临时执行用 `hotagent` 的 `hot_script.txt` / GM `.cmd`。改完 `bh3patch` 务必用当前 ini 回归验证（曾因新增 G8 补丁 RVA 写错导致启动崩溃，已回滚）。
- 查反编译代码优先看 `re\out\dec\*.c`（`re\ida\UserAssembly.i64` 被 IDA 占用时会锁文件）。
- 深渊入口：`bh3patch.ini [entry] mode=2` 跟随服务端 3433 `cur_status.endless_type`；GM 切换会写 `abyss_ow.json` 的 `selected_type` 并切换服务端 `OwEndlessConfig.SelectedType`（重启保留）。`mode=0/1` 可强制固定分支。各模式准备页编队替换由 `[team]` 的 4 个 `level_type` 控制。
- 当前 `abyss_ow.json` 调参（快照，随 GM 操作变化）：`selected_type=2`（迪拉克，`battle_config_id=50008`、`hard_level=400`；量子 `qt_battle_config_id=200052`、`qt_hard_level=400`）；`ultra_endless.json`：`site_groups=[160]`、`dynamic_hard_level=400`。改 GM 配置 ID 会立即清空该模式进度，只改温度不清进度。
- 卡池覆盖文件 `gacha_pool_1.json`/`gacha_pool_2.json` 只存 featured/pity 特殊掉落 + 池元数据，**不要手删**（删了回退到 `gacha_85.json` 默认阵容）；改卡池优先走 GM 页（会自动备份到 `gacha_backups\`）。
- 后崩坏书第二章（601）依赖 `ow_70.json` 与存档中 601 实体状态全为 2（`EntityStates`）；若出现「出击灰」，先核对 `GetOpenworldMapRsp(601)` 的 `areaEntityStateList` 是否全 `entityState=2`。
- 有头/无头：KianaBH 默认无窗口（`Console.IsOutputRedirected`/无控制台时不读键盘），日志只写 `Config\Logs`；需看实时输出可在带控制台环境启动。
- 改存档（`kiana.db`）前必须先停服并备份，否则内存中的玩家状态会覆盖修改并自动保存。
- 直连依赖 hosts 的 8.5 块（53 条）；删了会回退公网解析。`launch_all.py` 的 `auto_fix_host=1` 会缺失自动补，`restore-hosts` / `一键还原断网（host）.vbs` 可移除。回退 mitmdump：`config.json` 把 `proxy_mode` 改回 `auto`（或 `--mitm`）。
- 日志里若出现 `No handler found for ...`（如 `GetStageBuffReq(1528)`、`GeneralActivityTakeTicketReq(4060)`、`GetExtraStoryAchieveDataReq(235)` 等）通常是未实现的可选活动请求，不影响主流程；排查新问题时优先看是否伴随卡流程/转圈。

---

## 附录 A：本机 hosts 配置（8.5 直连块）

> 文件：`C:\Windows\System32\drivers\etc\hosts`（修改需管理员权限）。
> `launch_all.py`（`auto_fix_host=1`）会在缺失时自动写入下面的 8.5 块；换机/新部署也可手工追加。
> 8.5 块共 53 条，全部 IPv4 → `127.0.0.1`，首尾标记 `# >>> BH3 local server ... >>>` / `# <<< BH3 local server <<<`。
> 注：同机若还装了 9.2 测试块（`# >>> BH3 9.2 local test >>>`，132 条）与 8.5 无关、互不干扰，本文件不再展开。

```text
# >>> BH3 local server (managed by migrate_to_hosts.py) >>>
# 迁移自 mitmproxy 方案：域名直连本机，证书用 cert\server.pfx（自签 + 受信任根）
127.0.0.1    global01.os.honkaiimpact3.com
127.0.0.1    westglobal01.honkaiimpact3.com
127.0.0.1    bh3-sdk-os.hoyoverse.com
127.0.0.1    bh3-sdk-os-static.hoyoverse.com
127.0.0.1    sdk.hoyoverse.com
127.0.0.1    sdk-os-static.hoyoverse.com
127.0.0.1    api-account-os.hoyoverse.com
127.0.0.1    minor-api-os.hoyoverse.com
127.0.0.1    account.hoyoverse.com
127.0.0.1    webstatic.hoyoverse.com
127.0.0.1    log-upload-os.hoyoverse.com
127.0.0.1    sg-public-data-api.hoyoverse.com
127.0.0.1    overseas01-client-report.honkaiimpact3.com
127.0.0.1    log-upload.mihoyo.com
127.0.0.1    minor-api.mihoyo.com
127.0.0.1    appsflyer-report.honkaiimpact3.com
127.0.0.1    webview.asia.bh3.com
127.0.0.1    account-pre.hoyoverse.com
127.0.0.1    api.geetest.com
127.0.0.1    static.geetest.com
127.0.0.1    gcaptcha4.geetest.com
127.0.0.1    monitor.geetest.com
127.0.0.1    sg.voice.gcloudcs.com
127.0.0.1    voice.gcloudcs.com
127.0.0.1    sg-public-api.mihoyo.com
127.0.0.1    abtest-api-data-sg.hoyoverse.com
127.0.0.1    account.mihoyo.com
127.0.0.1    user.mihoyo.com
127.0.0.1    api-sdk.mihoyo.com
127.0.0.1    api-sdk-os.mihoyo.com
127.0.0.1    api-beta-sdk.mihoyo.com
127.0.0.1    api-beta-sdk-os.mihoyo.com
127.0.0.1    sdk-static.mihoyo.com
127.0.0.1    sdk-os-static.mihoyo.com
127.0.0.1    sandbox-sdk.mihoyo.com
127.0.0.1    sandbox-sdk-os.mihoyo.com
127.0.0.1    sandbox-sdk-static.mihoyo.com
127.0.0.1    hotfix-sdk.mihoyo.com
127.0.0.1    hotfix-sdk-os.mihoyo.com
127.0.0.1    minor-api-os.mihoyo.com
127.0.0.1    gameapi-account.mihoyo.com
127.0.0.1    api-takumi.mihoyo.com
127.0.0.1    api-os-takumi.mihoyo.com
127.0.0.1    devapi-takumi.mihoyo.com
127.0.0.1    devapi-os-takumi.mihoyo.com
127.0.0.1    preapi-takumi.mihoyo.com
127.0.0.1    preapi-os-takumi.mihoyo.com
127.0.0.1    ptsapi-takumi.mihoyo.com
127.0.0.1    webstatic.mihoyo.com
127.0.0.1    webstatic-sea.mihoyo.com
127.0.0.1    webstatic-test.mihoyo.com
127.0.0.1    sg-announcement-common.hoyoverse.com
127.0.0.1    autopatchglb.honkaiimpact3.com
# <<< BH3 local server <<<
```
