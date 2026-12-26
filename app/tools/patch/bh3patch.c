/*
 * bh3patch.dll —— 8.5 综合静态补丁（单一 DLL，随 libraries.txt 启动加载）
 *
 * 集成内容（全部由同目录 bh3patch.ini 控制开关，缺省=全开）：
 *   A. 主界面/页面 V2 -> V1（原 p206.dll 的 A/B/C 三组）
 *      A0     主界面路径调用点 0x8E3FD74 (call 0x568B010) 返回串尾部截 "V2"
 *      A1~A7  7 个页面级 GetViewPrefabPath 入口 hook（同上截断）
 *      B      21 个按钮绑定块：3 处判空汇流（跳过绑定，不抛 NRE）
 *      C      ResetAnimationOnSetActive 0x8E457C0 入口空实现 [41 57 -> C3 90]
 *   B. 旧版页面重建（原 hotagent.dll 的两个主界面按钮 hook）
 *      MapBtn    0x8E54600 -> 旧版地图页 WorldMapPageContext（首点先走原生新页，800ms 后切旧页）
 *      AvatarBtn 0x8E54360 -> 旧版角色页 AvatarOverviewPageContext
 *   C. 旧地图页卡片 -> 旧深渊入口（原 bh3card.dll，迪拉克/量子共用同一入口）
 *      RefreshContainerData 0x8B09D00  卡片装载判定 (eid/index 可配)
 *      DoClickAction        0x8B0FBB0  点击 -> delay_ms -> 重建旧地图页 + 写 TwoEndless 模式 + 进入
 *      入口分支：ini [entry] mode = 0 强制迪拉克(2) / 1 强制量子(3) / 2 跟随服务端（GM 切换 selected_type）
 *      （参考 7.0 bh3bypass：module+0xB8=TwoEndless, +0x20=_currentMode, +0x40=endless_type）
 *   D. 刻晴(avatar 2001) 角色列表可见（参考 7.0 apply_keqing / apply_keqing_int）
 *      UIUtil.IsAvatartDoNotShow       0x8C70AF0 (AvatarDataItem*) 命中 2001 -> 返回 false
 *      UIUtil.IsCollaborationAvatarDoNotShow 0x8C70990 同上
 *      UIUtil.IsAvatartDoNotShowEx     0x8C70D70 (uint avatarID)  命中 2001 -> 返回 false
 *   E. 开放世界/准备页「选定队伍」-> 旧版角色页(type=2 TeamEdit)（原 bh3team.dll 热注入，已固化）
 *      MonoTeamMember.OnClick 0x7DDC1B0  命中 levelType==37(量子)/11(迪拉克)/15(记忆战场)/60(超弦空间) 时不走原生新版编队页，
 *      改为 object_new(AvatarOverviewPageContext 0x50000D1AFA8)+ctor 0x904FFB0
 *      + type=2/+selectedAvatarID/levelType/teamCount/team => ShowPage(ctx,2)
 *      配置 [team] enabled/replace/level_type/ow_level_type/exboss_level_type/ultra_level_type/avatar_fallback（每次点击热读，可即时回滚）
 *   G. 旧角色页二级详情页 WeaponTab 缺 TypeText 节点判空兼容
 *      MonoAvatarDetailWeaponTab.SetupWeaponInfo 内 0x5FC1F1C：FindChild("Info/Title/Equipment/TypeText")
 *      返回 0 时原逻辑跳 NRE 桩；改为跳过该文案块（继续 0x5FC2054），避免 SetupView 中断导致全部 tab 半初始化
 *      + SkillTab 锁图标解锁：AvatarDetailPageContext.SetupMeiHairFade 0x4A77D09 强制 v2=1，
 *        隐藏 TabBtns/SkillTabBtn/Lock（原逻辑依赖 UnlockUIData id=2 / unlockByMission=10001 进度）
 *
 * 配置文件：DLL 同目录 bh3patch.ini
 *   [patch]  v2_to_v1=1  v2_buttons=1  anim=1  mapbtn=1  avatarbtn=1
 *   [card]   enabled=1  entry_id=2002  entry_index=0
 *   [entry]  enabled=1  mode=2  delay_ms=150   ; mode 0/1 强制, 2 跟随服务端
 *   [keqing] visible=1  visible_int=1  avatar_id=2001
 *   [team]   enabled=1  replace=1  level_type=37  ow_level_type=11  exboss_level_type=15  ultra_level_type=60  avatar_fallback=101
 *   [detail] typetext_guard=1  ; G 组 TypeText 判空兼容
 *   [detail] skill_lock_unlock=1 ; G 组 SkillTab 锁图标解锁
 *   [detail] overview_skill_unlock=1 ; G 组 角色页技能入口解锁
 *   [detail] gacha_entry_unlock=1 ; G5 补给页抽卡入口强制显示（跳过 UnlockByTutorial(6) 判定）
 *   [detail] lua_qtfix=1 ; G4 量子奇点 ChangeHardLevel 越界 Lua 补丁（运行时注入包装）
 *   H. 圣痕元数据查不到时回退（[stigma] meta_fallback=1 fallback_id=30003）
 *      AGHPKBEKEJN 0xD4741B0 尾部 0xD474250 尾调用 0xD473D50 改为跳 cave：
 *      查表返回空时改用 fallback_id 再查一次，避免 GetEquipmentDataRsp 循环中途 NRE 截断后面的圣痕
 *   I. 登录阶段主界面 UI 判空兜底（[nre] login_ui=1）
 *      ShowMainPageChatBoard 0x8E44050 / <RedDotCoroutine>d__131.MoveNext 0x8E64650 /
 *      FOIILEGBDJJ.OnGetWeeklyReportRsp 0x3B88950：函数内判空抛 NRE 桩统一改道到 cave，
 *      跳到原收尾直接返回（跳过 V1 prefab 缺失的组件），不再抛 NRE
 *   K. 新版通用按钮音 -> 旧版 UI_Click（[sound] btn_old=1）
 *      AkSoundEngine.PostEvent(string eventName, ...) 0x105CDB70：
 *      入口检测事件名 "PJMS_UI_Button_Click" 时换成自建 Il2CppString "UI_Click" 再转原函数，
 *      其它事件（角色语音 VO_* 等）原样通过
 *   L. 旧角色页选中时加载角色 MainMenu 语音 bank（[sound] bank_load=1）
 *      hook AvatarOverviewPageContext.OnSelectedAvatarIDChange 0x90532F0：
 *      取 avatarID -> AvatarMetaData 字段 (3,149)（BK_<角色>_MainMenu）-> AkSoundEngine.LoadBank(string,out uint)
 *      0x105CF0E0，修复旧页选中语音只有常驻 BK_MAINMENU 里初始角色有声的问题
 *      同一 hook 顺带记住上次选中角色（[avatar] remember_last=1，存 bh3patch_avatar.txt），
 *      女武神按钮开旧页时把 +0x1F8 设为该 id（无记录回退 101），不再固定 101
 *   （兼容旧文件 bh3patch_keepanim.txt：存在时等价 [patch] anim=0）
 *
 * 不含：hot_script 热脚本、每帧 tick hook、只读探针。
 * 日志：DLL 同目录 bh3patch.log
 */
#include <windows.h>
#include <stdio.h>
#include <stdarg.h>
#include <string.h>
#include <stdlib.h>

typedef unsigned long long u64;
typedef unsigned int u32;

static BYTE *g_base;
static char  g_dir[MAX_PATH];

/* ================= 配置 ================= */

static int  g_cfg_v2v1 = 1;          /* [patch] v2_to_v1   A0~A7 */
static int  g_cfg_v2btn = 1;         /* [patch] v2_buttons B 组 21 块 */
static int  g_cfg_anim = 1;          /* [patch] anim       C 组空实现 */
static int  g_cfg_mapbtn = 1;        /* [patch] mapbtn     出击按钮 -> 旧地图页 */
static int  g_cfg_avbtn = 1;         /* [patch] avatarbtn  女武神按钮 -> 旧角色页 */
static int  g_cfg_av_page_type = 12; /* [avatar] page_type 旧角色页 PageType（12=OpenWorldTeamEdit 显示编队按钮） */
static int  g_cfg_card = 1;          /* [card]  enabled    卡片装载/点击 hook */
static int  g_cfg_card_eid = 2002;   /* [card]  entry_id */
static int  g_cfg_card_idx = 0;      /* [card]  entry_index */
static int  g_cfg_entry_en = 1;      /* [entry] enabled */
static int  g_cfg_entry_mode = 2;    /* [entry] mode  0=强制迪拉克 1=强制量子 2=跟随服务端(GM/3433) */
static int  g_cfg_entry_delay = 150; /* [entry] delay_ms */
static int  g_cfg_kq_visible = 1;    /* [keqing] visible */
static int  g_cfg_kq_visible_int = 1;/* [keqing] visible_int */
static LONG g_cfg_kq_avatar = 2001;  /* [keqing] avatar_id */
static int  g_cfg_team_en = 1;       /* [team] enabled */
static int  g_cfg_team_replace = 1;  /* [team] replace */
static int  g_cfg_team_lt = 37;      /* [team] level_type */
static int  g_cfg_team_avfb = 101;   /* [team] avatar_fallback */
static int  g_cfg_pinfo = 1;         /* [playerinfo] enabled  主界面左上角个人信息手动加载 */
static int  g_cfg_chatbar_hide = 1;  /* [chatbar] hide_placeholder 隐藏 V1 聊天条占位文字与红包按钮 */
static int  g_cfg_hud_bleedfix = 1;  /* [hud] bleeding_path_fix 旧流血图标挂点路径兼容 Root 层 */
static int  g_cfg_hide_avatar_entry = 1; /* [mainpage] hide_avatar_entry 隐藏主界面底部中央人物头像入口(MailBtn/2) */
static void aventry_poll(void);       /* N 组：主线程轮询隐藏 MailBtn/2 */
static int  g_cfg_mainui = 1;        /* [mainui] enabled 主线程安全一键隐藏主界面 UI（GM 命令文件触发） */
static int  g_cfg_kq_patch = 1;      /* [keqing] patch 主线程安全刻晴 M43 剑气补丁（GM 命令文件触发） */
static void keqing_poll_cmd(void);
static void mainui_start_timer(void);
static void mainui_poll_cmd(void);
static int  g_cfg_detail_typetext = 1; /* [detail] typetext_guard 旧角色页二级详情 WeaponTab TypeText 判空 */
static int  g_cfg_detail_skill_unlock = 1; /* [detail] skill_lock_unlock 旧角色页二级详情 SkillTab 锁图标解锁 */
static int  g_cfg_overview_skill_unlock = 1; /* [detail] overview_skill_unlock 旧角色页技能入口解锁 */
static int  g_cfg_gacha_entry_unlock = 1;    /* [detail] gacha_entry_unlock 补给页抽卡入口强制显示 */
static int  g_cfg_max_num_tip_skip = 1;      /* [detail] max_num_tip_skip 跳过「数量已达上限请及时处理」提示 */
static int  g_cfg_lua_qtfix = 1;             /* [detail] lua_qtfix 量子 ChangeHardLevel 越界 Lua 补丁 */
static int  g_cfg_stigma_fallback = 1;     /* [stigma] meta_fallback 圣痕元数据查不到时回退到 fallback_id */
static u32  g_cfg_stigma_fallback_id = 30003; /* [stigma] fallback_id */
static int  g_cfg_nre_login_ui = 1;        /* [nre] login_ui 登录阶段主界面 UI 判空兜底 */
static int  g_cfg_btn_old = 1;             /* [sound] btn_old 新版通用按钮音 -> 旧版 UI_Click */
static int  g_cfg_bank_load = 1;           /* [sound] bank_load 旧角色页选中时加载角色 MainMenu 语音 bank */
static int  g_cfg_av_remember = 1;         /* [avatar] remember_last 旧角色页记住上次选中的角色 */
static int  g_last_avatar = 0;             /* 最近一次选中的 avatarID（持久化 bh3patch_avatar.txt） */
static int  g_cfg_gk_skill_unlock = 1;      /* [grandkey] skill_unlock 神之键技能行(属性技能/意识同步)强制已解锁 */
static int  g_cfg_cardimg_log = 1;         /* [cardimg] log 记录 SetImageAsync 调用 */
static int  g_cardimg_log_count = 0;
static int  g_cfg_cover_en = 0;            /* [cover] enabled */
static int  g_cfg_cover_eid = 2002;        /* [cover] entry_id */
static int  g_cfg_cover_off = 0;           /* [cover] image_off */
static WCHAR g_cover_w[256];
static int  g_cover_wlen = 0;
static BYTE g_cover_buf[0x400];
static int  g_cfg_timg_en = 0;             /* [titleimg] enabled */
static int  g_cfg_timg_eid = 2002;         /* [titleimg] entry_id */
static int  g_cfg_timg_off = 0;            /* [titleimg] image_off */
static WCHAR g_timg_w[256];
static int  g_timg_wlen = 0;
static BYTE g_timg_buf[0x400];
static int  g_cardimg_installed = 0;       /* SetImageAsync hook 是否已延迟安装 */
static int  g_cover_hits = 0;
static int  g_timg_hits = 0;
static u64  g_str_hdr[2];                  /* 从任一 Il2CppString 抓的 klass/monitor 头，用于自建字符串 */
static int  patch_card_image(void);        /* 前向声明：由 MapBtn / RefreshContainerData 懒安装 */

/* ================= 基础设施 ================= */

static void lg(const char *fmt, ...)
{
    char buf[1024];
    char path[MAX_PATH];
    if (!g_dir[0]) return;
    lstrcpynA(path, g_dir, MAX_PATH);
    lstrcatA(path, "bh3patch.log");
    va_list ap;
    va_start(ap, fmt);
    int n = _vsnprintf(buf, sizeof(buf) - 2, fmt, ap);
    va_end(ap);
    if (n < 0) return;
    if (n > (int)sizeof(buf) - 2) n = (int)sizeof(buf) - 2;
    buf[n++] = '\r';
    buf[n++] = '\n';
    HANDLE f = CreateFileA(path, FILE_APPEND_DATA,
                           FILE_SHARE_READ | FILE_SHARE_WRITE, NULL,
                           OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (f != INVALID_HANDLE_VALUE) {
        SetFilePointer(f, 0, NULL, FILE_END);
        DWORD w = 0;
        WriteFile(f, buf, (DWORD)n, &w, NULL);
        CloseHandle(f);
    }
}

/* ---- 旧角色页记住上次选中角色（持久化到 DLL 同目录 bh3patch_avatar.txt） ---- */
static void av_remember_load(void)
{
    char path[MAX_PATH];
    char buf[32];
    DWORD n = 0;
    if (!g_dir[0]) return;
    lstrcpynA(path, g_dir, MAX_PATH);
    lstrcatA(path, "bh3patch_avatar.txt");
    HANDLE f = CreateFileA(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                           NULL, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
    if (f == INVALID_HANDLE_VALUE) return;
    if (ReadFile(f, buf, sizeof(buf) - 1, &n, NULL)) {
        buf[n] = 0;
        int v = atoi(buf);
        if (v > 0 && v < 100000) g_last_avatar = v;
    }
    CloseHandle(f);
}

static void av_remember_save(int avatarID)
{
    char path[MAX_PATH];
    char buf[32];
    if (!g_dir[0] || avatarID <= 0) return;
    lstrcpynA(path, g_dir, MAX_PATH);
    lstrcatA(path, "bh3patch_avatar.txt");
    int n = wsprintfA(buf, "%d", avatarID);
    HANDLE f = CreateFileA(path, GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                           NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (f != INVALID_HANDLE_VALUE) {
        DWORD w = 0;
        WriteFile(f, buf, (DWORD)n, &w, NULL);
        CloseHandle(f);
    }
}

static void av_remember_set(int avatarID)
{
    static int log_n = 0;
    if (avatarID <= 0) return;
    if (g_last_avatar == avatarID) return;
    g_last_avatar = avatarID;
    av_remember_save(avatarID);
    if (log_n++ < 20) lg("[avatar] remember last_avatar=%d", avatarID);
}

static void *alloc_near(void *site, SIZE_T size)
{
    SYSTEM_INFO si;
    GetSystemInfo(&si);
    SIZE_T gran = si.dwAllocationGranularity ? si.dwAllocationGranularity : 0x10000;
    ULONG_PTR base = (ULONG_PTR)site & ~(ULONG_PTR)(gran - 1);
    for (SIZE_T d = gran; d < 0x40000000ULL; d += gran) {
        void *p = VirtualAlloc((void *)(base - d), size, MEM_COMMIT | MEM_RESERVE,
                               PAGE_EXECUTE_READWRITE);
        if (p) return p;
        p = VirtualAlloc((void *)(base + d), size, MEM_COMMIT | MEM_RESERVE,
                         PAGE_EXECUTE_READWRITE);
        if (p) return p;
        if (base < d) break;
    }
    return NULL;
}

/* 入口 hook：site 改成 E9 -> 近处 FF25 绝对跳转桩；tramp = 原序言 + FF25 回 site+plen */
static int direct_hook_site(BYTE *site, const BYTE *prolog, int plen, void *fn,
                            void **tramp_out, const char *tag)
{
    if (!site) { lg("%s site=NULL", tag); return 0; }
    if (memcmp(site, prolog, plen) != 0) {
        lg("%s 序言不匹配，跳过 site=%p", tag, site);
        return 0;
    }
    BYTE *blk = (BYTE *)alloc_near(site, 160);
    if (!blk) { lg("%s alloc 失败", tag); return 0; }
    BYTE *stub = blk, *tramp = blk + 56;
    stub[0] = 0xFF; stub[1] = 0x25;
    *(INT32 *)(stub + 2) = 0;
    *(void **)(stub + 6) = fn;
    memcpy(tramp, prolog, plen);
    BYTE *t = tramp + plen;
    t[0] = 0xFF; t[1] = 0x25;
    *(INT32 *)(t + 2) = 0;
    *(void **)(t + 6) = (void *)(site + plen);
    DWORD old;
    if (!VirtualProtect(site, plen, PAGE_EXECUTE_READWRITE, &old)) return 0;
    site[0] = 0xE9;
    *(INT32 *)(site + 1) = (INT32)(stub - (site + 5));
    for (int k = 5; k < plen; ++k) site[k] = 0x90;
    VirtualProtect(site, plen, old, &old);
    FlushInstructionCache(GetCurrentProcess(), site, plen);
    *tramp_out = tramp;
    lg("%s 直接 HOOK ok site=%p plen=%d", tag, site, plen);
    return 1;
}

static int direct_hook(DWORD rva, const BYTE *prolog, int plen, void *fn,
                       void **tramp_out, const char *tag)
{
    return direct_hook_site(g_base + rva, prolog, plen, fn, tramp_out, tag);
}

static void load_cfg(void)
{
    char ini[MAX_PATH];
    char path[MAX_PATH];
    if (!g_dir[0]) return;
    lstrcpynA(ini, g_dir, MAX_PATH);
    lstrcatA(ini, "bh3patch.ini");

    g_cfg_v2v1          = (int)GetPrivateProfileIntA("patch", "v2_to_v1", 1, ini);
    g_cfg_v2btn         = (int)GetPrivateProfileIntA("patch", "v2_buttons", 1, ini);
    g_cfg_anim          = (int)GetPrivateProfileIntA("patch", "anim", 1, ini);
    g_cfg_mapbtn        = (int)GetPrivateProfileIntA("patch", "mapbtn", 1, ini);
    g_cfg_avbtn         = (int)GetPrivateProfileIntA("patch", "avatarbtn", 1, ini);

    g_cfg_card          = (int)GetPrivateProfileIntA("card", "enabled", 1, ini);
    g_cfg_card_eid      = (int)GetPrivateProfileIntA("card", "entry_id", 2002, ini);
    g_cfg_card_idx      = (int)GetPrivateProfileIntA("card", "entry_index", 0, ini);

    g_cfg_entry_en      = (int)GetPrivateProfileIntA("entry", "enabled", 1, ini);
    g_cfg_entry_mode    = (int)GetPrivateProfileIntA("entry", "mode", 2, ini);
    g_cfg_entry_delay   = (int)GetPrivateProfileIntA("entry", "delay_ms", 150, ini);
    if (g_cfg_entry_delay < 1) g_cfg_entry_delay = 1;
    if (g_cfg_entry_delay > 2000) g_cfg_entry_delay = 2000;
    if (g_cfg_entry_mode < 0 || g_cfg_entry_mode > 2) g_cfg_entry_mode = 2;

    g_cfg_kq_visible     = (int)GetPrivateProfileIntA("keqing", "visible", 1, ini);
    g_cfg_kq_visible_int = (int)GetPrivateProfileIntA("keqing", "visible_int", 1, ini);
    g_cfg_kq_avatar      = (LONG)GetPrivateProfileIntA("keqing", "avatar_id", 2001, ini);
    if (g_cfg_kq_avatar <= 0) g_cfg_kq_avatar = 2001;

    g_cfg_av_page_type = (int)GetPrivateProfileIntA("avatar", "page_type", 12, ini);
    g_cfg_av_remember  = (int)GetPrivateProfileIntA("avatar", "remember_last", 1, ini);
    av_remember_load();
    if (g_cfg_av_page_type < 0 || g_cfg_av_page_type > 16) g_cfg_av_page_type = 12;

    g_cfg_team_en      = (int)GetPrivateProfileIntA("team", "enabled", 1, ini);
    g_cfg_team_replace = (int)GetPrivateProfileIntA("team", "replace", 1, ini);
    g_cfg_team_lt      = (int)GetPrivateProfileIntA("team", "level_type", 37, ini);
    g_cfg_team_avfb    = (int)GetPrivateProfileIntA("team", "avatar_fallback", 101, ini);
    if (g_cfg_team_avfb <= 0) g_cfg_team_avfb = 101;
    g_cfg_pinfo = (int)GetPrivateProfileIntA("playerinfo", "enabled", 1, ini);
    g_cfg_chatbar_hide = (int)GetPrivateProfileIntA("chatbar", "hide_placeholder", 1, ini);
    g_cfg_hide_avatar_entry = (int)GetPrivateProfileIntA("mainpage", "hide_avatar_entry", 1, ini);
    g_cfg_hud_bleedfix = (int)GetPrivateProfileIntA("hud", "bleeding_path_fix", 1, ini);
    g_cfg_mainui = (int)GetPrivateProfileIntA("mainui", "enabled", 1, ini);
    g_cfg_kq_patch = (int)GetPrivateProfileIntA("keqing", "patch", 1, ini);
    g_cfg_detail_typetext = (int)GetPrivateProfileIntA("detail", "typetext_guard", 1, ini);
    g_cfg_detail_skill_unlock = (int)GetPrivateProfileIntA("detail", "skill_lock_unlock", 1, ini);
    g_cfg_overview_skill_unlock = (int)GetPrivateProfileIntA("detail", "overview_skill_unlock", 1, ini);
    g_cfg_gacha_entry_unlock = (int)GetPrivateProfileIntA("detail", "gacha_entry_unlock", 1, ini);
    g_cfg_max_num_tip_skip = (int)GetPrivateProfileIntA("detail", "max_num_tip_skip", 1, ini);
    g_cfg_lua_qtfix = (int)GetPrivateProfileIntA("detail", "lua_qtfix", 1, ini);
    g_cfg_stigma_fallback = (int)GetPrivateProfileIntA("stigma", "meta_fallback", 1, ini);
    g_cfg_stigma_fallback_id = (u32)GetPrivateProfileIntA("stigma", "fallback_id", 30003, ini);
    if (g_cfg_stigma_fallback_id < 1) g_cfg_stigma_fallback_id = 30003;
    g_cfg_nre_login_ui = (int)GetPrivateProfileIntA("nre", "login_ui", 1, ini);
    g_cfg_btn_old = (int)GetPrivateProfileIntA("sound", "btn_old", 1, ini);
    g_cfg_bank_load = (int)GetPrivateProfileIntA("sound", "bank_load", 1, ini);
    g_cfg_gk_skill_unlock = (int)GetPrivateProfileIntA("grandkey", "skill_unlock", 1, ini);
    g_cfg_cardimg_log = (int)GetPrivateProfileIntA("cardimg", "log", 1, ini);
    {
        char buf[256];
        g_cfg_cover_en = (int)GetPrivateProfileIntA("cover", "enabled", 0, ini);
        g_cfg_cover_eid = (int)GetPrivateProfileIntA("cover", "entry_id", 2002, ini);
        GetPrivateProfileStringA("cover", "image_off", "0", buf, sizeof(buf), ini);
        g_cfg_cover_off = (int)strtoul(buf, NULL, 0);
        GetPrivateProfileStringA("cover", "path", "", buf, sizeof(buf), ini);
        if (g_cfg_cover_en) {
            int n = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, buf, -1, g_cover_w, 256);
            if (n <= 0) n = MultiByteToWideChar(CP_ACP, 0, buf, -1, g_cover_w, 256);
            g_cover_wlen = n > 0 ? n - 1 : 0;
            if (g_cover_wlen <= 0 || g_cover_wlen * 2 + 0x18 > (int)sizeof(g_cover_buf)) {
                g_cfg_cover_en = 0;
                lg("[cover] path 为空或过长，自动关闭");
            }
        }
        g_cfg_timg_en = (int)GetPrivateProfileIntA("titleimg", "enabled", 0, ini);
        g_cfg_timg_eid = (int)GetPrivateProfileIntA("titleimg", "entry_id", 2002, ini);
        GetPrivateProfileStringA("titleimg", "image_off", "0", buf, sizeof(buf), ini);
        g_cfg_timg_off = (int)strtoul(buf, NULL, 0);
        GetPrivateProfileStringA("titleimg", "path", "", buf, sizeof(buf), ini);
        if (g_cfg_timg_en) {
            int n = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, buf, -1, g_timg_w, 256);
            if (n <= 0) n = MultiByteToWideChar(CP_ACP, 0, buf, -1, g_timg_w, 256);
            g_timg_wlen = n > 0 ? n - 1 : 0;
            if (g_timg_wlen <= 0 || g_timg_wlen * 2 + 0x18 > (int)sizeof(g_timg_buf)) {
                g_cfg_timg_en = 0;
                lg("[titleimg] path 为空或过长，自动关闭");
            }
        }
    }

    /* 兼容旧开关文件：bh3patch_keepanim.txt 存在 = [patch] anim=0 */
    lstrcpynA(path, g_dir, MAX_PATH);
    lstrcatA(path, "bh3patch_keepanim.txt");
    if (GetFileAttributesA(path) != INVALID_FILE_ATTRIBUTES) {
        g_cfg_anim = 0;
        lg("检测到 bh3patch_keepanim.txt -> anim=0");
    }

    lg("config: patch[v2v1=%d v2btn=%d anim=%d mapbtn=%d avbtn=%d avtype=%d] "
       "card[en=%d eid=%d idx=%d] entry[en=%d mode=%d(%s) delay=%d] "
       "keqing[vis=%d vis_int=%d avatar=%ld]",
       g_cfg_v2v1, g_cfg_v2btn, g_cfg_anim, g_cfg_mapbtn, g_cfg_avbtn, g_cfg_av_page_type,
       g_cfg_card, g_cfg_card_eid, g_cfg_card_idx,
       g_cfg_entry_en, g_cfg_entry_mode,
       g_cfg_entry_mode == 1 ? "quantum" : (g_cfg_entry_mode == 0 ? "dirac" : "auto"), g_cfg_entry_delay,
       g_cfg_kq_visible, g_cfg_kq_visible_int, g_cfg_kq_avatar);
    lg("config: team[en=%d replace=%d level_type=%d avatar_fallback=%d] (每次点击热读)",
       g_cfg_team_en, g_cfg_team_replace, g_cfg_team_lt, g_cfg_team_avfb);
    lg("config: playerinfo[enabled=%d]", g_cfg_pinfo);
    lg("config: mainui[enabled=%d]", g_cfg_mainui);
    lg("config: keqing[visible=%d visible_int=%d avatar=%ld patch=%d]", g_cfg_kq_visible, g_cfg_kq_visible_int, g_cfg_kq_avatar, g_cfg_kq_patch);
    lg("config: detail[typetext_guard=%d skill_lock_unlock=%d overview_skill_unlock=%d gacha_entry_unlock=%d max_num_tip_skip=%d lua_qtfix=%d]", g_cfg_detail_typetext, g_cfg_detail_skill_unlock, g_cfg_overview_skill_unlock, g_cfg_gacha_entry_unlock, g_cfg_max_num_tip_skip, g_cfg_lua_qtfix);
    lg("config: stigma[meta_fallback=%d fallback_id=%u]", g_cfg_stigma_fallback, g_cfg_stigma_fallback_id);
    lg("config: nre[login_ui=%d] sound[btn_old=%d bank_load=%d] avatar[remember_last=%d last=%d]", g_cfg_nre_login_ui, g_cfg_btn_old, g_cfg_bank_load, g_cfg_av_remember, g_last_avatar);
    lg("config: grandkey[skill_unlock=%d]", g_cfg_gk_skill_unlock);
    lg("config: cardimg[log=%d] cover[en=%d eid=%d off=%X len=%d] titleimg[en=%d eid=%d off=%X len=%d]",
       g_cfg_cardimg_log, g_cfg_cover_en, g_cfg_cover_eid, g_cfg_cover_off, g_cover_wlen,
       g_cfg_timg_en, g_cfg_timg_eid, g_cfg_timg_off, g_timg_wlen);
}

/* ================= A 组：V2 -> V1（原 p206） ================= */

/* Il2CppString: +0x10 int32 length, +0x14 UTF-16 chars；尾部是 "V2" 就截掉 */
static void cut_v2(void *s)
{
    if (!s) return;
    int *plen = (int *)((char *)s + 0x10);
    wchar_t *w = (wchar_t *)((char *)s + 0x14);
    int len = *plen;
    if (len >= 2 && len < 0x400 && w[len - 2] == L'V' && w[len - 1] == L'2') {
        *(int *)((char *)s + 0x10) = len - 2;
        w[len - 2] = 0;
        w[len - 1] = 0;
    }
}

/* ---- A0：主界面路径调用点 0x8E3FD74 (call 0x568B010) ---- */
#define R_MAINPREFAB_CALL 0x8E3FD74u
#define R_MAINPREFAB_FN   0x568B010u

typedef void *(__fastcall *FN_GETPATH)(void *self);

static __attribute__((noinline)) void * __fastcall h_main_prefab(void *self)
{
    void *s = ((FN_GETPATH)(g_base + R_MAINPREFAB_FN))(self);
    cut_v2(s);
    return s;
}

static int hook_a0(void)
{
    BYTE *site = g_base + R_MAINPREFAB_CALL;
    if (site[0] != 0xE8) { lg("A0 站点不是 call: %02X", site[0]); return 0; }
    INT32 rel = *(INT32 *)(site + 1);
    BYTE *tgt = site + 5 + rel;
    if (tgt != g_base + R_MAINPREFAB_FN) {
        lg("A0 call 目标不符: RVA %llX", (u64)(tgt - g_base));
        return 0;
    }
    BYTE *stub = (BYTE *)alloc_near(site, 64);
    if (!stub) { lg("A0 alloc 失败"); return 0; }
    stub[0] = 0xFF; stub[1] = 0x25;
    *(INT32 *)(stub + 2) = 0;
    *(void **)(stub + 6) = (void *)h_main_prefab;
    DWORD old;
    if (!VirtualProtect(site, 5, PAGE_EXECUTE_READWRITE, &old)) return 0;
    *(INT32 *)(site + 1) = (INT32)(stub - (site + 5));
    VirtualProtect(site, 5, old, &old);
    FlushInstructionCache(GetCurrentProcess(), site, 5);
    lg("A0 HOOK ok prefab site=%p mode=cut-v2", site);
    return 1;
}

/* ---- A1~A7：7 个页面级 GetViewPrefabPath 入口 ---- */
static void *g_page_tramp[7];

static __attribute__((noinline)) void * __fastcall hook_page_dispatch(void *self, void *arg2, u64 idx)
{
    void *s = NULL;
    if (idx < 7 && g_page_tramp[idx]) {
        typedef void *(__fastcall *FN2)(void *, void *);
        s = ((FN2)g_page_tramp[idx])(self, arg2);
    }
    cut_v2(s);
    return s;
}

static int page_hook(DWORD rva, const BYTE *prolog, int plen, int idx, const char *tag)
{
    BYTE *site = g_base + rva;
    if (memcmp(site, prolog, plen) != 0) {
        lg("%s 序言不匹配，跳过 rva=%X", tag, rva);
        return 0;
    }
    BYTE *blk = (BYTE *)alloc_near(site, 160);
    if (!blk) { lg("%s alloc 失败", tag); return 0; }
    BYTE *thunk = blk, *tramp = blk + 64;
    /* thunk: mov r8, idx ; mov rax, hook_page_dispatch ; jmp rax */
    thunk[0] = 0x49; thunk[1] = 0xB8;
    *(u64 *)(thunk + 2) = (u64)idx;
    thunk[10] = 0x48; thunk[11] = 0xB8;
    *(void **)(thunk + 12) = (void *)hook_page_dispatch;
    thunk[20] = 0xFF; thunk[21] = 0xE0;
    /* tramp: 原序言 + jmp abs64 site+plen */
    memcpy(tramp, prolog, plen);
    BYTE *t = tramp + plen;
    t[0] = 0xFF; t[1] = 0x25;
    *(INT32 *)(t + 2) = 0;
    *(void **)(t + 6) = (void *)(site + plen);
    DWORD old;
    if (!VirtualProtect(site, plen, PAGE_EXECUTE_READWRITE, &old)) return 0;
    site[0] = 0xE9;
    *(INT32 *)(site + 1) = (INT32)(thunk - (site + 5));
    for (int k = 5; k < plen; ++k) site[k] = 0x90;
    VirtualProtect(site, plen, old, &old);
    FlushInstructionCache(GetCurrentProcess(), site, plen);
    g_page_tramp[idx] = tramp;
    lg("%s HOOK ok rva=%X plen=%d", tag, rva, plen);
    return 1;
}

static const BYTE P_A1[7] = { 0x56,0x57,0x53,0x48,0x83,0xEC,0x30 };
static const BYTE P_A2[7] = { 0x56,0x57,0x53,0x48,0x83,0xEC,0x20 };
static const BYTE P_A3[7] = { 0x56,0x57,0x53,0x48,0x83,0xEC,0x20 };
static const BYTE P_A4[6] = { 0x56,0x57,0x48,0x83,0xEC,0x28 };
static const BYTE P_A5[5] = { 0x56,0x48,0x83,0xEC,0x20 };
static const BYTE P_A6[6] = { 0x56,0x57,0x48,0x83,0xEC,0x28 };
static const BYTE P_A7[6] = { 0x56,0x57,0x48,0x83,0xEC,0x28 };

/* ---- B 组：21 个按钮绑定块（判空汇流到跳过） ---- */
static const DWORD B_SITES[21] = {
    0x8E4712E, 0x8E4721F, 0x8E47310, 0x8E47401, 0x8E474F2, 0x8E475E3, 0x8E476D4,
    0x8E477C5, 0x8E478B6, 0x8E479A7, 0x8E47A98, 0x8E47B89, 0x8E47C7A, 0x8E47D6B,
    0x8E47E5C, 0x8E47F4D, 0x8E4803E, 0x8E4812F, 0x8E48220, 0x8E48311, 0x8E48402
};

static int patch_buttons(void)
{
    int ok = 0;
    for (int i = 0; i < 21; ++i) {
        BYTE *p = g_base + B_SITES[i];
        /* site+0x17: 74 62 (je -> +0x79)；site+0x2C: 74 52 (je -> +0x80)；site+0x76: E8 (NRE 桩) */
        if (p[0x17] != 0x74 || p[0x18] != 0x62 ||
            p[0x2C] != 0x74 || p[0x2D] != 0x52 ||
            p[0x76] != 0xE8) {
            lg("B[%d] site 0x%X 模式不符，跳过", i, B_SITES[i]);
            continue;
        }
        DWORD old;
        if (!VirtualProtect(p, 0xF6, PAGE_EXECUTE_READWRITE, &old)) continue;
        p[0x18] = 0x5D;                       /* je1 rel8: 0x62 -> 0x5D，目标改 +0x76 */
        p[0x2D] = 0x48;                       /* je2 rel8: 0x52 -> 0x48，目标改 +0x76 */
        p[0x76] = 0xE9;                       /* 原 NRE 桩改成 jmp 下一块起点(+0xF6) */
        *(INT32 *)(p + 0x77) = 0x7B;
        VirtualProtect(p, 0xF6, old, &old);
        FlushInstructionCache(GetCurrentProcess(), p, 0xF6);
        ++ok;
    }
    lg("B 组按钮绑定块 patched %d/21", ok);
    return ok;
}

/* ---- C 组：ResetAnimationOnSetActive 空实现 ---- */
static int patch_anim(void)
{
    if (!g_cfg_anim) {
        lg("C 组：anim=0，跳过");
        return 1;
    }
    BYTE *p = g_base + 0x8E457C0u;
    if (p[0] != 0x41 || p[1] != 0x57) {
        lg("C 组站点字节不符: %02X %02X", p[0], p[1]);
        return 0;
    }
    DWORD old;
    if (!VirtualProtect(p, 2, PAGE_EXECUTE_READWRITE, &old)) return 0;
    p[0] = 0xC3;
    p[1] = 0x90;
    VirtualProtect(p, 2, old, &old);
    FlushInstructionCache(GetCurrentProcess(), p, 2);
    lg("C 组 ResetAnimationOnSetActive 已空实现 [41 57 -> C3 90]");
    return 1;
}

/* ================= B 组：旧版页面重建（原 hotagent） ================= */

#define R_OBJ_NEW     0x2C7080u
#define R_SETUP_VIEW  0x44F65E0u
#define R_SHOW_PAGE   0x8C1F580u
#define WM_KLASS      0x50000D36A08ULL

/* 旧深渊入口链路（迪拉克 / 量子共用） */
#define R_GET_MODULE   0x867FB80u   /* get__module(0) -> OWEndlessModule */
#define R_OW_GOTO_RSP  0x4F5B170u   /* OnGetOWEndlessRspForGotoEndless(module) */

typedef void *(*FN_OBJNEW)(void *klass);
typedef void  (*FN_SETUPVIEW)(void *self, int a2, int a3, u64 a4);
typedef void  (*FN_SHOWPAGE)(void *self, int uiType);
typedef void *(*FN_GETMODULE)(void *arg);
typedef void  (*FN_OWGOTO)(void *module);
typedef void  (*FN4)(void *a, void *b, void *c, void *d);

/* ---- 地图按钮：0x8E54600 -> 旧地图页 ---- */
#define R_MAPBTN      0x8E54600u
#define LEN_MAPBTN    10
static const BYTE P_MAPBTN[LEN_MAPBTN] = { 0x56,0x57,0x53,0x48,0x83,0xEC,0x30,0x48,0x89,0xCE };

static void *g_tramp_map;

static void map_open_worldmap(void)
{
    void *ctx;
    if (!g_base) return;
    ctx = ((FN_OBJNEW)(g_base + R_OBJ_NEW))((void *)WM_KLASS);
    if (!ctx) { lg("MapBtn object_new 返回 0"); return; }
    ((FN_SETUPVIEW)(g_base + R_SETUP_VIEW))(ctx, 0, 0, 0);
    ((FN_SHOWPAGE)(g_base + R_SHOW_PAGE))(ctx, 2);
    lg("MapBtn WorldMapPageContext ctx=%p ShowPage(ctx,2) ok", ctx);
}

/* 首次点击标记：1 = 还没走过原生新出击页流程 */
static volatile LONG g_map_first = 1;

/* 首次点击：原生新页打开后，延迟 800ms 再压上旧页（新页打开是异步生效，同帧会被盖掉） */
static VOID CALLBACK map_old_timer(HWND hwnd, UINT msg, UINT_PTR id, DWORD tick)
{
    (void)hwnd; (void)msg; (void)tick;
    KillTimer(NULL, id);
    lg("MapBtn 首次：定时器到期，切旧地图页");
    map_open_worldmap();
}

static __attribute__((noinline)) void __fastcall h_mapbtn(void *a, void *b, void *c, void *d)
{
    patch_card_image();   /* 打开地图页时才安装 SetImageAsync hook（懒安装，幂等） */
    if (InterlockedExchange(&g_map_first, 0) != 0) {
        if (g_tramp_map) {
            ((FN4)g_tramp_map)(a, b, c, d);
            lg("MapBtn 首次：原生新页已打开，800ms 后切旧地图页");
            SetTimer(NULL, 0, 800, (TIMERPROC)map_old_timer);
            return;
        }
        lg("MapBtn 首次：g_tramp_map 为空，直接旧页");
    }
    map_open_worldmap();
}

/* ---- 女武神按钮：0x8E54360 -> 旧角色页 ---- */
#define R_AVATBTN     0x8E54360u
#define LEN_AVATBTN   10
static const BYTE P_AVATBTN[LEN_AVATBTN] = { 0x56,0x57,0x53,0x48,0x83,0xEC,0x30,0x48,0x89,0xCE };
#define AV_KLASS      0x50000D1AFA8ULL   /* AvatarOverviewPageContext */
#define R_AV_CTOR     0x904FFB0u         /* 旧页 ctor（7 参） */
#define AV_MOD_KLASS  0x50000C0A3C0ULL   /* AvatarModule klass（堆扫描锚点） */
#define R_TEAMPROV_G  0x1F0BAA0u         /* teamMemberProvider 静态链入口 */

static void *g_tramp_avbtn;

typedef void (__fastcall *FN_AV_CTOR)(void *ctx, void *a2, void *a3, u64 a4,
                                     u64 a5, u64 a6, u64 a7);

/* AvatarModule 活体实例：扫堆找首字段 == klass 的对象 */
static void *av_find_avatar_module(void)
{
    u64 addr = 0x70000000000ULL;
    const u64 hi = 0x80000000000ULL;
    while (addr < hi) {
        MEMORY_BASIC_INFORMATION mbi;
        if (!VirtualQuery((LPCVOID)addr, &mbi, sizeof(mbi))) break;
        u64 rbase = (u64)mbi.BaseAddress;
        u64 rsize = (u64)mbi.RegionSize;
        if (!rsize) break;
        DWORD prot = mbi.Protect;
        int readable = (mbi.State == MEM_COMMIT)
            && (prot & (PAGE_READONLY | PAGE_READWRITE | PAGE_WRITECOPY | PAGE_EXECUTE_READ
                        | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY))
            && !(prot & (PAGE_GUARD | PAGE_NOACCESS));
        if (readable && rsize >= 0x1000 && rsize <= 0x4000000ULL) {
            const u64 *p = (const u64 *)rbase;
            u64 n = rsize / 8;
            for (u64 i = 0; i < n; ++i) {
                if (p[i] == AV_MOD_KLASS) {
                    u64 va = rbase + i * 8;
                    if (va != 0xc9f880ULL) return (void *)va;
                }
            }
        }
        addr = rbase + rsize;
    }
    return NULL;
}

/* teamMemberProvider：global -> [+8] -> [+0x10] -> [+0x10] -> [+0x40] -> [0] -> [+0x60] */
static void *av_resolve_team_provider(void)
{
    if (!g_base) return NULL;
    u64 a = *(u64 *)(g_base + R_TEAMPROV_G);
    if (a < 0x10000ULL) return NULL;
    a = *(u64 *)(a + 0x8);  if (a < 0x10000ULL) return NULL;
    a = *(u64 *)(a + 0x10); if (a < 0x10000ULL) return NULL;
    a = *(u64 *)(a + 0x10); if (a < 0x10000ULL) return NULL;
    a = *(u64 *)(a + 0x40); if (a < 0x10000ULL) return NULL;
    a = *(u64 *)(a);        if (a < 0x10000ULL) return NULL;
    a = *(u64 *)(a + 0x60);
    return (void *)a;
}

static volatile LONG g_av_busy;

static void avatar_open_oldpage(void)
{
    static void *s_mod, *s_prov;
    void *ctx;
    if (!g_base) return;
    if (InterlockedExchange(&g_av_busy, 1)) return;
    if (!s_mod)  s_mod  = av_find_avatar_module();
    if (!s_prov) s_prov = av_resolve_team_provider();
    if (!s_mod || !s_prov) {
        lg("AvatarBtn 依赖解析失败 mod=%p prov=%p", s_mod, s_prov);
        g_av_busy = 0;
        return;
    }
    ctx = ((FN_OBJNEW)(g_base + R_OBJ_NEW))((void *)AV_KLASS);
    if (!ctx) { lg("AvatarBtn object_new 返回 0"); g_av_busy = 0; return; }
    /* a4 = readonlyMode：必须为 0，只读模式会禁用编队相关交互 */
    ((FN_AV_CTOR)(g_base + R_AV_CTOR))(ctx, s_mod, s_prov, 0, 0, 0, 0);
    /* 关键：PageType（+0x1F4）决定「编入队伍」按钮是否显示。
     * OnLandedFromBackPage 里 _hasTeamEdit(+0x211) = _bittest(0x1B1C, type) || type==13，
     * 0x1B1C 覆盖 {2 TeamEdit,3 CustomTeamEdit,4 RogueTeamEdit,8 DemonstrateReplace,
     *            9 BronyaExEdit,12 OpenWorldTeamEdit}，再加 13 TeamAssaultTeamEdit。
     * 量子/迪拉克属于开放世界编队，用 12 = OpenWorldTeamEdit。 */
    *(int *)((char *)ctx + 0x1F4) = g_cfg_av_page_type;
    /* _selectedAvatarID：优先用上次在旧页选中的角色（L 组 hook 记录并持久化），否则回退 101。
     * 旧页 OnLandedFromBackPage 只在 +0x1F8 == 0 时才自行选默认，非 0 则原样使用。 */
    int sel = (g_cfg_av_remember && g_last_avatar > 0) ? g_last_avatar : 101;
    *(int *)((char *)ctx + 0x1F8) = sel;
    ((FN_SHOWPAGE)(g_base + R_SHOW_PAGE))(ctx, 2);
    lg("AvatarBtn 旧角色页 ctx=%p mod=%p prov=%p type=%d sel=%d readonly=0 ShowPage(ctx,2) ok",
       ctx, s_mod, s_prov, g_cfg_av_page_type, sel);
    g_av_busy = 0;
}

static __attribute__((noinline)) void __fastcall h_avatarbtn(void *a, void *b, void *c, void *d)
{
    (void)a; (void)b; (void)c; (void)d;
    avatar_open_oldpage();
}

/* ================= C 组：旧地图页卡片 -> 旧深渊入口（迪拉克/量子） ================= */

#define R_REFRESH   0x8B09D00u
#define LEN_REFRESH 11
#define R_DOCLICK   0x8B0FBB0u
#define LEN_DOCLICK 12

static const BYTE P_REFRESH[LEN_REFRESH] = {
    0x56,0x57,0x55,0x53,0x48,0x83,0xEC,0x28,0x48,0x89,0xCE
};
static const BYTE P_DOCLICK[LEN_DOCLICK] = {
    0x55,0x41,0x57,0x41,0x56,0x56,0x57,0x53,0x48,0x83,0xEC,0x58
};

static volatile LONG g_card_loaded;
static volatile LONG g_pending;
static void          *g_target_self;
static void          *g_tramp_refresh;
static void          *g_tramp_doclick;

/* ---- 卡片装载：RefreshContainerData ---- */
typedef void (*FN_REFRESH)(void *self);

static __attribute__((noinline)) void __fastcall h_refresh(void *self, void *b, void *c, void *d)
{
    (void)b; (void)c; (void)d;
    patch_card_image();   /* 卡片装载时懒安装 SetImageAsync hook（幂等） */
    if (self) {
        int eid = *(int *)((char *)self + 0x18);
        int idx = *(int *)((char *)self + 0x1C);
        if (eid == g_cfg_card_eid && idx == g_cfg_card_idx) {
            if (InterlockedExchange(&g_card_loaded, 1) == 0) {
                g_target_self = self;
                lg("card loaded eid=%d idx=%d self=%p", eid, idx, self);
            }
        }
    }
    if (g_tramp_refresh) ((FN_REFRESH)g_tramp_refresh)(self);
}

/* ---- 旧地图页重建 + 进入旧深渊 ---- */
static void construct_old_map(void)
{
    if (!g_base) return;
    lg("construct begin");
    void *ctx = ((FN_OBJNEW)(g_base + R_OBJ_NEW))((void *)WM_KLASS);
    if (!ctx) { lg("construct object_new failed"); return; }
    ((FN_SETUPVIEW)(g_base + R_SETUP_VIEW))(ctx, 0, 0, 0);
    ((FN_SHOWPAGE)(g_base + R_SHOW_PAGE))(ctx, 2);
    lg("construct done ctx=%p", ctx);
}

/* 8.5 的旧深渊模式状态（反编译 0x9089A80 GetNextMode / 0x9089330 Refresh）：
 *   OWEndlessModule + 0xB8 -> TwoEndless (BIPBMBPBLLL)
 *   TwoEndless     + 0x20 -> 当前 EndlessStatus 对象
 *   EndlessStatus  + 0x40 -> endless_type（2=迪拉克之海, 3=量子奇点）
 * 参考 7.0 bh3bypass.c 的 [entry] mode 分支：进入前显式写目标类型。
 *
 * 注意（2026-12-18 实测）：客户端旧地图页会周期性发 3432/3433 刷新状态，
 * 3433 响应会经 TwoEndless.Refresh(0x9089330) 重新赋值 TwoEndless+0x20
 * （把 endless_type 覆盖回服务端的 cur_status）。只写一次会在下一包 3433 被冲掉，
 * 所以这里同时 hook TwoEndless.Refresh：原函数返回后把当前 EndlessStatus+0x40
 * 再强制写回 [entry] mode 对应的类型。 */
#define OFF_TWO_ENDLESS  0xB8
#define OFF_CUR_MODE     0x20
#define OFF_STATUS_TYPE  0x40
#define R_TWO_REFRESH    0x9089330u
#define LEN_TWO_REFRESH  18
static const BYTE P_TWO_REFRESH[LEN_TWO_REFRESH] = {
    0x41,0x57,0x41,0x56,0x56,0x57,0x55,0x53,0x48,0x83,0xEC,0x28,0x48,0x89,0xD7,0x48,0x89,0xCE
};

static void *g_tramp_two_refresh;

typedef double (__fastcall *FN_TWO_REFRESH)(void *self, void *rsp);

static __attribute__((noinline)) double __fastcall h_two_refresh(void *self, void *rsp)
{
    double ret = 0.0;
    if (g_tramp_two_refresh)
        ret = ((FN_TWO_REFRESH)g_tramp_two_refresh)(self, rsp);
    if (self) {
        unsigned char *cur = *(unsigned char **)((char *)self + OFF_CUR_MODE);
        if (cur) {
            int want = g_cfg_entry_mode == 1 ? 3 : 2;
            int old = *(int *)(cur + OFF_STATUS_TYPE);
            if (old != want) {
                *(int *)(cur + OFF_STATUS_TYPE) = want;
                lg("two_refresh force endless_type %d -> %d (%s)", old, want,
                   want == 3 ? "quantum" : "dirac");
            }
        }
    }
    return ret;
}

static void enter_endless(void)
{
    void *module;
    if (!g_base) return;
    if (!g_cfg_entry_en) { lg("entry: disabled by ini [entry] enabled=0"); return; }
    module = ((FN_GETMODULE)(g_base + R_GET_MODULE))((void *)0);
    lg("enter_endless mode=%d(%s) module=%p", g_cfg_entry_mode,
       g_cfg_entry_mode == 1 ? "quantum-force" : (g_cfg_entry_mode == 0 ? "dirac-force" : "auto/follow-server"),
       module);
    if (!module) { lg("enter_endless module NULL, skip"); return; }

    /* mode=2（auto）：不强制改 endless_type，完全跟随服务端 3433 的 cur_status
     * （GM 页面切换 selected_type 后，客户端 Refresh 收到新类型即自动走对应分支）。 */
    if (g_cfg_entry_mode != 2) {
        int want = g_cfg_entry_mode == 1 ? 3 : 2;
        unsigned char *two = *(unsigned char **)((char *)module + OFF_TWO_ENDLESS);
        if (two) {
            unsigned char *cur = *(unsigned char **)(two + OFF_CUR_MODE);
            if (cur) {
                int old = *(int *)(cur + OFF_STATUS_TYPE);
                *(int *)(cur + OFF_STATUS_TYPE) = want;
                lg("entry %s: module=%p two=%p cur=%p endless_type %d -> %d",
                   want == 3 ? "quantum" : "dirac", module, two, cur, old, want);
            } else {
                lg("entry: cur_mode NULL (two=%p), keep original type", two);
            }
        } else {
            lg("entry: TwoEndless NULL (module=%p), keep original type", module);
        }
    } else {
        unsigned char *two = *(unsigned char **)((char *)module + OFF_TWO_ENDLESS);
        unsigned char *cur = two ? *(unsigned char **)(two + OFF_CUR_MODE) : NULL;
        int curType = cur ? *(int *)(cur + OFF_STATUS_TYPE) : -1;
        lg("entry auto: follow server endless_type=%d", curType);
    }

    ((FN_OWGOTO)(g_base + R_OW_GOTO_RSP))(module);
    lg("enter_endless called (OnGetOWEndlessRspForGotoEndless)");
}

static VOID CALLBACK on_timer(HWND hwnd, UINT msg, UINT_PTR id, DWORD tick)
{
    (void)hwnd; (void)msg; (void)tick;
    KillTimer(NULL, id);
    if (InterlockedExchange(&g_pending, 0) == 0) return;
    construct_old_map();
    enter_endless();
}

static __attribute__((noinline)) void __fastcall h_doclick(void *self, void *b, void *c, void *d)
{
    if (self && g_card_loaded) {
        int eid = *(int *)((char *)self + 0x18);
        int idx = *(int *)((char *)self + 0x1C);
        if (eid == g_cfg_card_eid && idx == g_cfg_card_idx) {
            lg("card clicked self=%p -> schedule %dms", self, g_cfg_entry_delay);
            InterlockedExchange(&g_pending, 1);
            SetTimer(NULL, 0, (UINT)g_cfg_entry_delay, on_timer);
        }
    }
    if (g_tramp_doclick) ((FN4)g_tramp_doclick)(self, b, c, d);
}

/* ================= D 组：刻晴(2001) 角色列表可见 ================= */
/*
 * 8.5 对应函数（反编译确认）：
 *   UIUtil.IsAvatartDoNotShow(AvatarDataItem*)         @ 0x8C70AF0
 *   UIUtil.IsCollaborationAvatarDoNotShow(AvatarDataItem*) @ 0x8C70990
 *   UIUtil.IsAvatartDoNotShowEx(uint avatarID)          @ 0x8C70D70
 * AvatarDataItem.avatarID 偏移 = 0xAC（UIUtil 内部用 *(a1+172) 查表/查 buff）。
 * 返回 true = 隐藏；命中 avatar_id 时直接返回 false（可见），其它角色原逻辑不变。
 * 入口覆盖字节均取指令边界：
 *   0x8C70AF0 / 0x8C70990: 41 56 56 57 53 48 83 EC 28 48 89 CF/CE  (12B)
 *   0x8C70D70:             56 48 83 EC 20 89 CE                    (7B)
 */
#define RVA_KQ_ITEM    0x8C70AF0u
#define RVA_KQ_COLLAB  0x8C70990u
#define LEN_KQ_ITEM    12
static const BYTE ORIG_KQ_ITEM[LEN_KQ_ITEM] = {
    0x41,0x56, 0x56, 0x57, 0x53, 0x48,0x83,0xEC,0x28, 0x48,0x89,0xCF
};
static const BYTE ORIG_KQ_COLLAB[LEN_KQ_ITEM] = {
    0x41,0x56, 0x56, 0x57, 0x53, 0x48,0x83,0xEC,0x28, 0x48,0x89,0xCE
};
#define RVA_KQ_EX      0x8C70D70u
#define LEN_KQ_EX      7
static const BYTE ORIG_KQ_EX[LEN_KQ_EX] = {
    0x56, 0x48,0x83,0xEC,0x20, 0x89,0xCE
};
#define KQ_AVATAR_OFF  0xAC

/* 指针参数版本（IsAvatartDoNotShow / IsCollaborationAvatarDoNotShow） */
static int patch_kq_item(DWORD rva, const BYTE *orig, const char *tag)
{
    BYTE *site = g_base + rva;
    if (memcmp(site, orig, LEN_KQ_ITEM) != 0) {
        lg("[keqing] %s 序言不匹配，跳过 rva=%X", tag, rva);
        return 0;
    }
    BYTE *stub = (BYTE *)alloc_near(site, 256);
    if (!stub) { lg("[keqing] %s alloc 失败", tag); return 0; }

    BYTE *p = stub;
    BYTE *resume = site + LEN_KQ_ITEM;
    int jz_o, jne_o, orig_at;
    u64 sv;

    *p++ = 0x48; *p++ = 0x85; *p++ = 0xC9;              /* test rcx,rcx */
    *p++ = 0x74; jz_o = (int)(p - stub); *p++ = 0;      /* jz  orig */
    *p++ = 0x8B; *p++ = 0x81;                           /* mov eax,[rcx+0xAC] */
    memcpy(p, &(int){ KQ_AVATAR_OFF }, 4); p += 4;
    *p++ = 0x3D; memcpy(p, &g_cfg_kq_avatar, 4); p += 4;/* cmp eax,avatar_id */
    *p++ = 0x75; jne_o = (int)(p - stub); *p++ = 0;     /* jne orig */
    *p++ = 0x31; *p++ = 0xC0; *p++ = 0xC3;              /* xor eax,eax; ret (show) */

    orig_at = (int)(p - stub);
    stub[jz_o]  = (BYTE)(orig_at - (jz_o + 1));
    stub[jne_o] = (BYTE)(orig_at - (jne_o + 1));

    memcpy(p, orig, LEN_KQ_ITEM); p += LEN_KQ_ITEM;
    *p++ = 0xFF; *p++ = 0x25; *p++ = 0; *p++ = 0; *p++ = 0; *p++ = 0;
    memcpy(p, &resume, 8); p += 8;                      /* jmp [rip+0] -> resume */

    FlushInstructionCache(GetCurrentProcess(), stub, (DWORD)(p - stub));

    /* 入口 12 字节正好放 mov rax,imm64 ; jmp rax */
    BYTE entry[LEN_KQ_ITEM];
    entry[0] = 0x48; entry[1] = 0xB8;
    sv = (u64)(ULONG_PTR)stub;
    memcpy(entry + 2, &sv, 8);
    entry[10] = 0xFF; entry[11] = 0xE0;

    DWORD old;
    if (!VirtualProtect(site, LEN_KQ_ITEM, PAGE_EXECUTE_READWRITE, &old)) {
        lg("[keqing] %s VirtualProtect 失败", tag);
        return 0;
    }
    memcpy(site, entry, LEN_KQ_ITEM);
    VirtualProtect(site, LEN_KQ_ITEM, old, &old);
    FlushInstructionCache(GetCurrentProcess(), site, LEN_KQ_ITEM);
    if (memcmp(site, entry, LEN_KQ_ITEM) == 0) {
        lg("[keqing] %s HOOK ok rva=%X avatar=%ld -> 放行(show)", tag, rva, g_cfg_kq_avatar);
        return 1;
    }
    lg("[keqing] %s 写入后回读不一致", tag);
    return 0;
}

/* int 参数版本：IsAvatartDoNotShowEx(uint avatarID) */
static int patch_kq_ex(void)
{
    BYTE *site = g_base + RVA_KQ_EX;
    if (memcmp(site, ORIG_KQ_EX, LEN_KQ_EX) != 0) {
        lg("[keqing] int 版序言不匹配，跳过 rva=%X", RVA_KQ_EX);
        return 0;
    }
    BYTE *stub = (BYTE *)alloc_near(site, 160);
    if (!stub) { lg("[keqing] int 版 alloc 失败"); return 0; }

    BYTE *p = stub;
    BYTE *resume = site + LEN_KQ_EX;

    *p++ = 0x81; *p++ = 0xF9;                            /* cmp ecx,avatar_id */
    memcpy(p, &g_cfg_kq_avatar, 4); p += 4;
    *p++ = 0x75; *p++ = 0x03;                            /* jne orig (+3 跳过 return) */
    *p++ = 0x31; *p++ = 0xC0; *p++ = 0xC3;               /* xor eax,eax; ret (show) */
    memcpy(p, ORIG_KQ_EX, LEN_KQ_EX); p += LEN_KQ_EX;    /* orig: 原 7 字节 */
    *p++ = 0xFF; *p++ = 0x25; *p++ = 0; *p++ = 0; *p++ = 0; *p++ = 0;
    memcpy(p, &resume, 8); p += 8;

    FlushInstructionCache(GetCurrentProcess(), stub, (DWORD)(p - stub));

    DWORD old;
    if (!VirtualProtect(site, LEN_KQ_EX, PAGE_EXECUTE_READWRITE, &old)) return 0;
    site[0] = 0xE9;
    *(INT32 *)(site + 1) = (INT32)(stub - (site + 5));
    site[5] = 0x90;
    site[6] = 0x90;
    VirtualProtect(site, LEN_KQ_EX, old, &old);
    FlushInstructionCache(GetCurrentProcess(), site, LEN_KQ_EX);
    if (site[0] == 0xE9) {
        lg("[keqing] int 版 HOOK ok rva=%X avatar=%ld -> 放行(show)", RVA_KQ_EX, g_cfg_kq_avatar);
        return 1;
    }
    lg("[keqing] int 版写入后回读不一致");
    return 0;
}

/* ================= E 组：量子准备页「选定队伍」-> 旧角色页(type=2) ================= */

#define R_TEAM_ONCLICK   0x7DDC1B0u
#define LEN_TEAM_ONCLICK 14
static const BYTE P_TEAM_ONCLICK[LEN_TEAM_ONCLICK] = {
    0x41,0x57,0x41,0x56,0x41,0x54,0x56,0x57,0x55,0x53,0x48,0x83,0xEC,0x40
};
/* 复用 B 组已定义的 R_OBJ_NEW / AV_KLASS / R_AV_CTOR / R_SHOW_PAGE */
#define R_AV_SETSEL    0x904FA20u        /* get__separateExAvatar（实为 setter -> +0x1F8） */

typedef void (__fastcall *FN_TEAM_ONCLICK)(void *self);
static void *g_tramp_team;
static volatile LONG g_team_busy;

/* [team] 每次点击热读 bh3patch.ini（改 replace/enabled 即时生效，不必重启） */
static int team_cfg_int(const char *key, int def)
{
    char ini[MAX_PATH];
    if (!g_dir[0]) return def;
    lstrcpynA(ini, g_dir, MAX_PATH);
    lstrcatA(ini, "bh3patch.ini");
    return (int)GetPrivateProfileIntA("team", key, def, ini);
}

static __attribute__((noinline)) void __fastcall h_team_onclick(void *self)
{
    if (!g_base || !g_tramp_team) return;
    if (!self || team_cfg_int("enabled", 1) == 0) {
        ((FN_TEAM_ONCLICK)g_tramp_team)(self);
        return;
    }
    int lt = *(int *)((char *)self + 0x20);
    int want = team_cfg_int("level_type", 37);
    int want_ow = team_cfg_int("ow_level_type", 11);
    int want_ex = team_cfg_int("exboss_level_type", 15);
    int want_ultra = team_cfg_int("ultra_level_type", 60);
    if (lt != want && (want_ow <= 0 || lt != want_ow) && (want_ex <= 0 || lt != want_ex)
        && (want_ultra <= 0 || lt != want_ultra)) {
        ((FN_TEAM_ONCLICK)g_tramp_team)(self);
        return;
    }
    if (InterlockedCompareExchange(&g_team_busy, 1, 0) != 0) {
        ((FN_TEAM_ONCLICK)g_tramp_team)(self);
        return;
    }

    int rep = team_cfg_int("replace", 1);
    void *mod  = *(void **)((char *)self + 0x98);   /* _avatarModule */
    void *prov = *(void **)((char *)self + 0xA0);   /* _teamMemberProvider */
    int cnt  = *(int *)((char *)self + 0x24);       /* _teamCount */
    int team = *(int *)((char *)self + 0x28);       /* _team */
    int idx  = *(int *)((char *)self + 0x2C);       /* _index */
    void *ad = *(void **)((char *)self + 0x18);     /* _avatarData（初始常为 0） */
    int aid = 0;
    if (ad) aid = *(int *)((char *)ad + 0xAC);
    /* 槽位无角色时：优先用上次在旧角色页选中的角色（remember_last），再回退 avatar_fallback */
    if (aid <= 0 && g_cfg_av_remember && g_last_avatar > 0) aid = g_last_avatar;
    if (aid <= 0) aid = team_cfg_int("avatar_fallback", 101);
    if (aid <= 0) aid = 101;

    lg("[team] OnClick hit lt=%d replace=%d mod=%p prov=%p cnt=%d team=%d idx=%d ad=%p aid=%d",
       lt, rep, mod, prov, cnt, team, idx, ad, aid);

    if (!rep || !mod || !prov) {
        g_team_busy = 0;
        ((FN_TEAM_ONCLICK)g_tramp_team)(self);
        return;
    }

    void *ctx = ((void *(*)(void *))(g_base + R_OBJ_NEW))((void *)AV_KLASS);
    lg("[team] object_new(AvatarOverviewPageContext) -> %p", ctx);
    if (!ctx) {
        g_team_busy = 0;
        ((FN_TEAM_ONCLICK)g_tramp_team)(self);
        return;
    }

    ((void (*)(void *, void *, void *, int, void *, void *, void *))(g_base + R_AV_CTOR))
        (ctx, mod, prov, 0, 0, 0, 0);
    *(int *)((char *)ctx + 0x1F4) = 2;                 /* PageType.TeamEdit */
    ((void (*)(void *, int))(g_base + R_AV_SETSEL))(ctx, aid);
    *(int *)((char *)ctx + 0x1F0) = lt;
    *(int *)((char *)ctx + 0x1FC) = cnt > 0 ? cnt : 1;
    *(int *)((char *)ctx + 0x200) = team > 0 ? team : 1;
    *(int *)((char *)ctx + 0x208) = idx;
    *(unsigned char *)((char *)ctx + 0x206) = 0;
    lg("[team] fields set type=2 levelType=%d teamCount=%d team=%d idx=%d aid=%d; ShowPage",
       lt, cnt, team, idx, aid);

    ((void (*)(void *, int))(g_base + R_SHOW_PAGE))(ctx, 2);
    lg("[team] ShowPage returned");
    g_team_busy = 0;
}

/* ================= F 组：主界面左上角个人信息手动加载（V1 无 V2 时） =================
 *
 * 背景（2026-12-20 内存核查）：
 *   V1 下 MainPageContext._playerInfoCmpt(+0x178)=NULL；
 *   CacheUIReference 在 MainPage(Clone) 视图根下找 "TeamBriefPanel" 返回空
 *   （实际 TeamBriefPanel 挂在 PlayerStatusPanel(Clone) 子视图下）。
 *   即使建出 MainPagePlayerInfoCmpt，其 CacheUIReference 按 V2 的 Root/... 9 条路径也全落空。
 *
 * 本组最小实现（阶段 0，主线程）：
 *   - hook MainPageContext.DoSetupView 返回后：若 _playerInfoCmpt 仍为空，手动创建并绑定 V1 节点
 *   - hook MainPagePlayerInfoCmpt.SetupView：对 V1 手动对象只调用 SetupPlayerInfo（避免 V2 缺失字段崩）
 *   - 不使用 bh3rpc call 触碰任何 UI Setup。
 */
#define R_MPINFO_KLASS   0x50000DE9D00ULL  /* MainPagePlayerInfoCmpt */
#define R_PSW_KLASS      0x50000D525B8ULL  /* PlayerStatusWidgetContext */
#define R_MAIN_DOSETUP   0x8E48640u        /* MainPageContext.SetupView */
#define R_PINFO_SETUPVIEW 0x448ACA0u       /* MainPagePlayerInfoCmpt.SetupView */
#define R_PINFO_SETUPPINFO 0x448B0B0u      /* MainPagePlayerInfoCmpt.SetupPlayerInfo */
#define R_PINFO_CACHE    0x448D6F0u        /* MainPagePlayerInfoCmpt.CacheUIReference */
#define R_CLASS_INIT     0x2B8090u         /* Class::Init(klass) */
#define R_SUB_ATTACH5    0x42235E0u        /* (owner, pathStr, 0, 1, typeDesc) -> cmpt */
#define R_SUB_COMP5      0x4238160u        /* (cmpt, pathStr, 0, 1, typeDesc) -> component */
#define SLOT_TD_PINFO    0x1F29E60u        /* MainPageContext.CacheUIReference 的 playerInfo 类型槽 */
#define SLOT_STR_TEAM    0x202C850u        /* "TeamBriefPanel" 字面量槽 */
#define SLOT_G1          0x1E27A90u        /* GetBindView 函数指针槽 */
#define SLOT_G2          0x1E29310u        /* FindChild 函数指针槽 */
#define SLOT_TD_TEXT     0x1F0C180u        /* UnityEngine.UI.Text 类型描述符槽 */
#define R_GO_SETACTIVE   0x10D58230u       /* GameObject.SetActive(bool) thunk */
#define GO_NATIVE_ACTIVE 0x5Eu             /* native GameObject activeSelf byte */
#define R_SAFE_BIND      0x51C4E50u        /* MonoBaseUIComponent.SafeBindViewCallback(obj,path,act,bool) */
#define SLOT_UA_CLASS    0x1E41BF0u        /* UnityAction klass slot */
#define SLOT_MI_ONBTN    0x1F1BB60u        /* MethodInfo OnBtnClick (0x448CA70) */
#define SLOT_MI_ACCBTN   0x1F1BB70u        /* MethodInfo OnAccountBuffBtnClick (0x448D4D0) */
#define R_MAIN_SETACTIVE 0x8E45220u        /* MainPageContext.SetActive(bool) */
#define PINFO_CTX_OFF    0x178u            /* MainPageContext._playerInfoCmpt */
#define PINFO_F_SWT      0x60u
#define PINFO_F_SWB      0x68u
#define PINFO_F_BUFF1    0x70u
#define PINFO_F_BUFF2    0x78u
#define PINFO_F_NAME     0x80u
#define PINFO_F_LEVEL    0x88u
#define PINFO_F_EXP      0x90u
#define PINFO_F_BP       0x98u
#define PINFO_F_RED      0xA0u

static const BYTE P_MAIN_DOSETUP[10] = {
    0x56,0x57,0x53,0x48,0x83,0xEC,0x20,0x48,0x89,0xCE
};
static const BYTE P_PINFO_SETUPVIEW[10] = {
    0x56,0x57,0x53,0x48,0x83,0xEC,0x20,0x48,0x89,0xCE
};
static const BYTE P_MAIN_SETACTIVE[14] = {
    0x41,0x56,0x56,0x57,0x53,0x48,0x83,0xEC,0x38,0x89,0xD3,0x48,0x89,0xCE
};

static void *g_tramp_main_dosetup;
static void *g_tramp_pinfo_setupview;
static void *g_tramp_main_setactive;
static void *g_pinfo_tb_mgd_go;
static int   g_pinfo_tb_state = -1;
static void *g_pinfo_status_ctx;
static void *g_pinfo_ctx;
static int   g_pinfo_klass_ok;
static volatile LONG g_pinfo_busy;
static volatile LONG g_pinfo_retry;
static volatile LONG g_pinfo_logged;

typedef void *(__fastcall *FN_ATTACH5)(void *, void *, u64, u64, u64);
typedef void *(__fastcall *FN_COMP5)(void *, void *, u64, u64, u64);
typedef void  (__fastcall *FN_VOID1)(void *);
typedef void *(__fastcall *FN_PTR1)(void *);
typedef void *(__fastcall *FN_PTR2)(void *, void *);
typedef void  (__fastcall *FN_SETACTIVE)(void *, int);
typedef void  (__fastcall *FN_SAFEBIND4)(void *, void *, void *, int);
typedef void *(__fastcall *FN_OBJNEW1)(void *);
typedef void  (__fastcall *FN_VOID1B)(void *, int);

/* 手造 Il2CppString：klass 从真实字面量对象首 qword 取；仅作 Find 的只读入参 */
static __attribute__((aligned(8))) unsigned char g_pinfo_fake_str[160];
static void *g_pinfo_str_klass;

static void *pinfo_mk_str(const char *s)
{
    if (!s || !g_pinfo_str_klass) return NULL;
    int len = lstrlenA(s);
    if (len <= 0 || len > 60) return NULL;
    memset(g_pinfo_fake_str, 0, sizeof(g_pinfo_fake_str));
    *(void **)g_pinfo_fake_str = g_pinfo_str_klass;      /* klass */
    *(int *)(g_pinfo_fake_str + 0x10) = len;             /* length */
    unsigned short *w = (unsigned short *)(g_pinfo_fake_str + 0x14);
    for (int i = 0; i < len; ++i) w[i] = (unsigned char)s[i];
    w[len] = 0;
    return (void *)g_pinfo_fake_str;
}

/* 在 il2cpp 受管堆范围扫描首字段 == PlayerStatusWidgetContext klass 的对象 */
static void *pinfo_find_status_ctx(void)
{
    u64 addr = 0x70000000000ULL;
    const u64 hi = 0x80000000000ULL;
    while (addr < hi) {
        MEMORY_BASIC_INFORMATION mbi;
        if (!VirtualQuery((LPCVOID)(ULONG_PTR)addr, &mbi, sizeof(mbi))) break;
        u64 rbase = (u64)(ULONG_PTR)mbi.BaseAddress;
        u64 rsize = (u64)mbi.RegionSize;
        if (!rsize) break;
        DWORD prot = mbi.Protect;
        int readable = (mbi.State == MEM_COMMIT)
            && (prot & (PAGE_READONLY | PAGE_READWRITE | PAGE_WRITECOPY | PAGE_EXECUTE_READ
                        | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY))
            && !(prot & (PAGE_GUARD | PAGE_NOACCESS));
        if (readable && rsize >= 0x1000 && rsize <= 0x4000000ULL) {
            const u64 *p = (const u64 *)rbase;
            u64 n = rsize / 8;
            for (u64 i = 0; i < n; ++i) {
                if (p[i] == R_PSW_KLASS) {
                    u64 va = rbase + i * 8;
                    if (va != 0xc9f880ULL && va != 0xc9f880ULL + 0x60) return (void *)va;
                }
            }
        }
        addr = rbase + rsize;
    }
    return NULL;
}

/* 按 MainPagePlayerInfoCmpt.BindViewCallbacks 的标准做法：造 UnityAction(闭包) + SafeBindViewCallback */
static int pinfo_bind_click(void *obj, const char *path, u32 mi_slot_rva)
{
    void *ua_cls, *act, *s;
    u64 mi;
    if (!g_base || !obj) return 0;
    ua_cls = *(void **)(g_base + SLOT_UA_CLASS);
    mi = *(u64 *)(g_base + mi_slot_rva);
    if (!ua_cls || !mi) {
        lg("[pinfo] bind %s 跳过：ua_cls=%p mi=%p", path, ua_cls, (void *)mi);
        return 0;
    }
    act = ((FN_OBJNEW1)(g_base + R_OBJ_NEW))(ua_cls);
    if (!act) { lg("[pinfo] bind %s UnityAction object_new=0", path); return 0; }
    /* 与 BindViewCallbacks 内联构造一致：+0x10=methodPointer, +0x20=self, +0x28=MethodInfo* */
    *(u64 *)((char *)act + 0x10) = *(u64 *)(mi);
    *(u64 *)((char *)act + 0x28) = mi;
    *(u64 *)((char *)act + 0x20) = (u64)(ULONG_PTR)obj;
    s = pinfo_mk_str(path);
    if (!s) { lg("[pinfo] bind %s 路径串构造失败", path); return 0; }
    ((FN_SAFEBIND4)(g_base + R_SAFE_BIND))(obj, s, act, 1);
    lg("[pinfo] bind click path=%s mi_slot=0x%X action=%p ok", path, mi_slot_rva, act);
    return 1;
}

/* 主线程：手动创建 MainPagePlayerInfoCmpt 并绑定 V1 TeamBriefPanel 节点 */
static void *pinfo_try_create(void *ctx)
{
    void *obj = NULL;
    void *sctx;
    u64 td, td_text;
    void *s_team;
    void *g1, *g2, *view;

    if (!g_base || !ctx) return NULL;
    if (*(void **)((char *)ctx + PINFO_CTX_OFF)) return *(void **)((char *)ctx + PINFO_CTX_OFF);
    if (InterlockedExchange(&g_pinfo_busy, 1) != 0) return NULL;

    if (!g_pinfo_klass_ok) {
        ((FN_VOID1)(g_base + R_CLASS_INIT))((void *)(ULONG_PTR)R_MPINFO_KLASS);
        if (!*(void **)(ULONG_PTR)R_MPINFO_KLASS) {
            lg("[pinfo] Class::Init 失败 (klass+0 仍为 0)");
            goto out;
        }
        g_pinfo_klass_ok = 1;
        lg("[pinfo] Class::Init ok vt=%p flags=0x%02X",
           *(void **)(ULONG_PTR)R_MPINFO_KLASS,
           *(unsigned char *)(ULONG_PTR)(R_MPINFO_KLASS + 0xD6));
    }

    sctx = g_pinfo_status_ctx;
    if (sctx && *(u64 *)sctx != R_PSW_KLASS) { sctx = NULL; g_pinfo_status_ctx = NULL; }
    if (!sctx) {
        sctx = pinfo_find_status_ctx();
        if (!sctx) { lg("[pinfo] 未找到 PlayerStatusWidgetContext 实例"); goto out; }
        g_pinfo_status_ctx = sctx;
        lg("[pinfo] PlayerStatusWidgetContext=%p", sctx);
    }

    td = *(u64 *)(g_base + SLOT_TD_PINFO);
    s_team = *(void **)(g_base + SLOT_STR_TEAM);
    if (!td || !s_team) {
        lg("[pinfo] 字面量/类型槽未初始化 td=%p str=%p", (void *)td, s_team);
        goto out;
    }

    obj = ((FN_ATTACH5)(g_base + R_SUB_ATTACH5))(sctx, s_team, 0, 1, td);
    if (!obj) { lg("[pinfo] attach(TeamBriefPanel) 返回 0"); goto out; }
    lg("[pinfo] 手动创建 MainPagePlayerInfoCmpt=%p (owner=status ctx=%p)", obj, sctx);

    /* 初始化 9 条路径字面量与类型描述符槽（V2 路径全落空 -> 字段为 0，无副作用） */
    ((FN_VOID1)(g_base + R_PINFO_CACHE))(obj);

    /* 取 System.String klass 必须在 CacheUIReference 之后、任何 pinfo_mk_str 之前（此时字面量槽已有值） */
    if (!g_pinfo_str_klass && s_team) g_pinfo_str_klass = *(void **)s_team;
    if (!g_pinfo_str_klass) lg("[pinfo] System.String klass 未解析，后续 Find 可能失败");

    /* V1 实际节点绑定：NickName/NicknameText、LevelText（Text） */
    td_text = *(u64 *)(g_base + SLOT_TD_TEXT);
    if (!td_text) {
        lg("[pinfo] Text 类型槽为空，跳过文本绑定");
    } else {
        void *p = pinfo_mk_str("NickName/NicknameText");
        void *t = p ? ((FN_COMP5)(g_base + R_SUB_COMP5))(obj, p, 0, 1, td_text) : NULL;
        if (t) *(void **)((char *)obj + PINFO_F_NAME) = t; else lg("[pinfo] 绑定 NickName/NicknameText 失败");
        p = pinfo_mk_str("LevelText");
        t = p ? ((FN_COMP5)(g_base + R_SUB_COMP5))(obj, p, 0, 1, td_text) : NULL;
        if (t) *(void **)((char *)obj + PINFO_F_LEVEL) = t; else lg("[pinfo] 绑定 LevelText 失败");
    }

    /* V1 实际节点绑定：Buff 图标（RectTransform，经 GetBindView + FindChild） */
    g1 = *(void **)(g_base + SLOT_G1);
    g2 = *(void **)(g_base + SLOT_G2);
    if (g1 && g2) {
        view = ((FN_PTR1)g1)(obj);
        if (view) {
            void *p, *r;
            p = pinfo_mk_str("NickName/AccountBuff/Btn01");
            r = p ? ((FN_PTR2)g2)(view, p) : NULL;
            if (r) *(void **)((char *)obj + PINFO_F_BUFF1) = r; else lg("[pinfo] 绑定 Btn01 失败");
            p = pinfo_mk_str("NickName/AccountBuff/Btn02");
            r = p ? ((FN_PTR2)g2)(view, p) : NULL;
            if (r) *(void **)((char *)obj + PINFO_F_BUFF2) = r; else lg("[pinfo] 绑定 Btn02 失败");
        } else {
            lg("[pinfo] GetBindView(obj) 返回 0，跳过 Buff 绑定");
        }
    } else {
        lg("[pinfo] g1/g2 槽为空 g1=%p g2=%p", g1, g2);
    }

    /* 不绑 V1 不存在的 _switchBtnTrans/_switchBtn/_expSlider/_bpEntranceCmpt/_switchBtnRedDot（保持 0） */

    /* V1 prefab 里 TeamBriefPanel 静态 inactive（无运行时代码会改回）；组件本身即挂在 TeamBriefPanel 上：
     *   obj+0x10 = native Component -> +0x30 = native GameObject -> +0x28 = managed GameObject
     * 取 managed GameObject 后调 GameObject.SetActive(true)（UA thunk 0x10D58230，主线程）。 */
    {
        void *nat_comp = *(void **)((char *)obj + 0x10);
        void *nat_go = NULL, *mgd_go = NULL;
        if (nat_comp && (u64)(ULONG_PTR)nat_comp > 0x10000ULL)
            nat_go = *(void **)((char *)nat_comp + 0x30);
        if (nat_go && (u64)(ULONG_PTR)nat_go > 0x10000ULL)
            mgd_go = *(void **)((char *)nat_go + 0x28);
        if (mgd_go && (u64)(ULONG_PTR)mgd_go > 0x10000ULL) {
            unsigned char before = *(unsigned char *)((char *)nat_go + GO_NATIVE_ACTIVE);
            g_pinfo_tb_mgd_go = mgd_go;
            ((FN_SETACTIVE)(g_base + R_GO_SETACTIVE))(mgd_go, 1);
            g_pinfo_tb_state = 1;
            unsigned char after = *(unsigned char *)((char *)nat_go + GO_NATIVE_ACTIVE);
            lg("[pinfo] TeamBriefPanel SetActive(true) managedGO=%p natGO=%p activeSelf %d -> %d",
               mgd_go, nat_go, (int)before, (int)after);
        } else {
            lg("[pinfo] TeamBriefPanel SetActive 跳过：nat_comp=%p nat_go=%p mgd_go=%p",
               nat_comp, nat_go, mgd_go);
        }
    }

    /* 点击入口：V2 是 Root/ExpPanel；V1 对应 TeamBriefPanel/Button（Button 组件） */
    pinfo_bind_click(obj, "Button", SLOT_MI_ONBTN);
    /* 账号 Buff 入口：V2 是 Root/AccountBuff；V1 对应 NickName/AccountBuff（Button 组件） */
    pinfo_bind_click(obj, "NickName/AccountBuff", SLOT_MI_ACCBTN);

    *(void **)((char *)ctx + PINFO_CTX_OFF) = obj;
    lg("[pinfo] 已写入 MainPageContext+0x178=%p | name=%p level=%p buff1=%p buff2=%p",
       obj, *(void **)((char *)obj + PINFO_F_NAME), *(void **)((char *)obj + PINFO_F_LEVEL),
       *(void **)((char *)obj + PINFO_F_BUFF1), *(void **)((char *)obj + PINFO_F_BUFF2));

out:
    InterlockedExchange(&g_pinfo_busy, 0);
    return obj;
}

static void pinfo_apply(void *ctx)
{
    void *obj;
    if (!g_base || !ctx) return;
    obj = *(void **)((char *)ctx + PINFO_CTX_OFF);
    if (!obj) return;
    /* 阶段 0：只调用 SetupPlayerInfo（昵称/等级），不碰 SetupView 其余分支 */
    ((FN_VOID1)(g_base + R_PINFO_SETUPPINFO))(obj);
    lg("[pinfo] SetupPlayerInfo(obj=%p) returned", obj);
}

static VOID CALLBACK pinfo_retry_timer(HWND hwnd, UINT msg, UINT_PTR id, DWORD tick)
{
    void *ctx = g_pinfo_ctx;
    void *obj;
    (void)hwnd; (void)msg; (void)tick;
    KillTimer(NULL, id);
    if (!ctx || !g_base) return;
    obj = pinfo_try_create(ctx);
    if (obj) {
        lg("[pinfo] retry #%ld 成功 ctx=%p obj=%p", g_pinfo_retry, ctx, obj);
        InterlockedExchange(&g_pinfo_retry, 0);
        pinfo_apply(ctx);
        return;
    }
    LONG n = InterlockedIncrement(&g_pinfo_retry);
    if (n <= 15) {
        SetTimer(NULL, 0, 200, pinfo_retry_timer);
    } else {
        lg("[pinfo] retry 超过 15 次，放弃（团队面板可能未加载）");
    }
}

static void pinfo_attempt(void *ctx)
{
    void *obj;
    if (!g_cfg_pinfo || !ctx || !g_base) return;
    g_pinfo_ctx = ctx;
    if (*(void **)((char *)ctx + PINFO_CTX_OFF)) return;
    obj = pinfo_try_create(ctx);
    if (obj) {
        pinfo_apply(ctx);
        return;
    }
    if (InterlockedCompareExchange(&g_pinfo_retry, 1, 0) == 0) {
        lg("[pinfo] 首次创建失败，200ms 后重试（最多 15 次） ctx=%p", ctx);
        SetTimer(NULL, 0, 200, pinfo_retry_timer);
    }
}

/* ================= F2：主界面 V1 聊天条占位文字 / 红包按钮隐藏 =================
 * 背景：V1 mainpage.prefab 的 Talk/Talk2Line 下有两套消息面板：
 *   - Talk/Talk2Line/MessagePanel（运行时可见）：仅 Content（HyperText 静态占位
 *     USERNAME:/TESTUI）与 RedEnvelopes（右侧红包按钮 Image+Animation）两个子节点；
 *   - Talk/Talk2Line/MessageContent（prefab/运行时均 inactive）：同样的副本。
 * 8.5 运行时刷新逻辑走 V2 路径 Talk/Talk2Line/RootAni/...，V1 无 RootAni 查找失败，
 * 故占位文字与红包按钮一直保持 prefab 默认显示。
 * 做法：MainPageContext.SetupView 返回后（主线程）Find 上述两个节点并 SetActive(false)。
 */
#define SLOT_GO_GET_TRANSFORM 0x1E2A0E8u   /* ctx+0x18 -> Transform（ShowMainPageChatBoard 同款） */
#define SLOT_TRANSFORM_FIND   0x1E29310u   /* Transform.Find(path) 函数指针槽（同 G2） */
#define SLOT_TRANSFORM_GET_GO 0x1E27A98u   /* Transform/Component.get_gameObject 函数指针槽 */
#define SLOT_STR_TALK2LINE    0x203E708u   /* "Talk/Talk2Line" 字面量槽（取 System.String klass） */

static __attribute__((aligned(8))) unsigned char g_chatbar_fake_str[160];
static void *g_chatbar_str_klass;
static volatile LONG g_chatbar_hidden;

static void *chatbar_mk_str(const char *s)
{
    if (!s || !g_chatbar_str_klass) return NULL;
    int len = lstrlenA(s);
    if (len <= 0 || len > 60) return NULL;
    memset(g_chatbar_fake_str, 0, sizeof(g_chatbar_fake_str));
    *(void **)g_chatbar_fake_str = g_chatbar_str_klass;
    *(int *)(g_chatbar_fake_str + 0x10) = len;
    unsigned short *w = (unsigned short *)(g_chatbar_fake_str + 0x14);
    for (int i = 0; i < len; ++i) w[i] = (unsigned char)s[i];
    w[len] = 0;
    return (void *)g_chatbar_fake_str;
}

static int chatbar_hide_node(void *tr, const char *path, const char *tag)
{
    void *find = *(void **)(g_base + SLOT_TRANSFORM_FIND);
    void *getgo = *(void **)(g_base + SLOT_TRANSFORM_GET_GO);
    void *p, *node, *mgd_go, *nat_go;
    unsigned char before, after;
    if (!find || !getgo || !tr) return 0;
    p = chatbar_mk_str(path);
    if (!p) { lg("[chatbar] %s 路径串构造失败", tag); return 0; }
    node = ((FN_PTR2)find)(tr, p);
    if (!node) { lg("[chatbar] %s 未找到 path=%s", tag, path); return 0; }
    mgd_go = ((FN_PTR1)getgo)(node);
    if (!mgd_go) { lg("[chatbar] %s get_gameObject=0 node=%p", tag, node); return 0; }
    nat_go = *(void **)((char *)mgd_go + 0x10);
    before = (nat_go && (u64)(ULONG_PTR)nat_go > 0x10000ULL)
             ? *(unsigned char *)((char *)nat_go + GO_NATIVE_ACTIVE) : 0xFF;
    ((FN_SETACTIVE)(g_base + R_GO_SETACTIVE))(mgd_go, 0);
    after = (nat_go && (u64)(ULONG_PTR)nat_go > 0x10000ULL)
            ? *(unsigned char *)((char *)nat_go + GO_NATIVE_ACTIVE) : 0xFF;
    lg("[chatbar] %s SetActive(false) node=%p mgdGO=%p natGO=%p activeSelf %d -> %d",
       tag, node, mgd_go, nat_go, (int)before, (int)after);
    return 1;
}

static void chatbar_hide_extra(void *ctx)
{
    void *root, *gettr, *tr, *lit;
    if (!g_cfg_chatbar_hide || !ctx || !g_base) return;
    if (InterlockedCompareExchange(&g_chatbar_hidden, 0, 0) != 0) return;
    root = *(void **)((char *)ctx + 0x18);
    if (!root) return;
    if (!g_chatbar_str_klass) {
        lit = *(void **)(g_base + SLOT_STR_TALK2LINE);
        if (lit) g_chatbar_str_klass = *(void **)lit;
        if (!g_chatbar_str_klass && g_pinfo_str_klass) g_chatbar_str_klass = g_pinfo_str_klass;
    }
    if (!g_chatbar_str_klass) { lg("[chatbar] System.String klass 未解析，跳过"); return; }
    gettr = *(void **)(g_base + SLOT_GO_GET_TRANSFORM);
    if (!gettr) { lg("[chatbar] get_transform 槽为空"); return; }
    tr = ((FN_PTR1)gettr)(root);
    if (!tr) { lg("[chatbar] MainPage transform=0"); return; }
    if (chatbar_hide_node(tr, "Talk/Talk2Line/MessagePanel", "Talk2Line/MessagePanel")) {
        chatbar_hide_node(tr, "Talk/Talk2Line/MessageContent", "Talk2Line/MessageContent");
        InterlockedExchange(&g_chatbar_hidden, 1);
    }
}

/* ================= N 组：隐藏主界面底部中央人物头像入口 =================
 * 现象：V1 mainpage.prefab 的 MainPage/MailBtn（底部中央 480x180 容器）本身无子节点，
 *   客户端运行期由 MainPageActivityEntry 旧表 ID=2（Type=2 GradeRewardBtn）动态挂出子节点
 *   "2"（100x100，结构与 V2 prefab 的 MailBtn/GradeRewardBtn 一致）；V1 下点击回调未绑定，
 *   点它无任何反应。用户要求直接关闭该图标。
 * 做法：MainPageContext.SetupView（MainPageContext_DoSetupView）返回后记录 ctx，由主线程
 *   200ms timer 节流 250ms 轮询 Transform.Find("MailBtn/2")，节点出现且 activeSelf=1 时
 *   调 GameObject.SetActive(false)；若后续被重建会再次隐藏（仅状态变化时写日志）。
 */
static __attribute__((aligned(8))) unsigned char g_aventry_fake_str[160];
static void *g_aventry_str_klass;
static void *g_aventry_ctx;
static DWORD g_aventry_last_tick;

static void *aventry_mk_str(const char *s)
{
    if (!s || !g_aventry_str_klass) return NULL;
    int len = lstrlenA(s);
    if (len <= 0 || len > 60) return NULL;
    memset(g_aventry_fake_str, 0, sizeof(g_aventry_fake_str));
    *(void **)g_aventry_fake_str = g_aventry_str_klass;
    *(int *)(g_aventry_fake_str + 0x10) = len;
    unsigned short *w = (unsigned short *)(g_aventry_fake_str + 0x14);
    for (int i = 0; i < len; ++i) w[i] = (unsigned char)s[i];
    w[len] = 0;
    return (void *)g_aventry_fake_str;
}

static void aventry_poll(void)
{
    void *root, *gettr, *find, *getgo, *lit, *tr, *p, *node, *mgd_go, *nat_go;
    unsigned char before, after;
    DWORD now;
    if (!g_cfg_hide_avatar_entry || !g_base) return;
    now = GetTickCount();
    if (now - g_aventry_last_tick < 250) return;
    g_aventry_last_tick = now;
    if (!g_aventry_ctx) return;
    root = *(void **)((char *)g_aventry_ctx + 0x18);
    if (!root) return;
    if (!g_aventry_str_klass) {
        lit = *(void **)(g_base + SLOT_STR_TALK2LINE);
        if (lit) g_aventry_str_klass = *(void **)lit;
        if (!g_aventry_str_klass && g_pinfo_str_klass) g_aventry_str_klass = g_pinfo_str_klass;
    }
    if (!g_aventry_str_klass) return;
    gettr = *(void **)(g_base + SLOT_GO_GET_TRANSFORM);
    find  = *(void **)(g_base + SLOT_TRANSFORM_FIND);
    getgo = *(void **)(g_base + SLOT_TRANSFORM_GET_GO);
    if (!gettr || !find || !getgo) return;
    tr = ((FN_PTR1)gettr)(root);
    if (!tr) return;
    p = aventry_mk_str("MailBtn/2");
    if (!p) return;
    node = ((FN_PTR2)find)(tr, p);
    if (!node) return;
    mgd_go = ((FN_PTR1)getgo)(node);
    if (!mgd_go) return;
    nat_go = *(void **)((char *)mgd_go + 0x10);
    if (!nat_go || (u64)(ULONG_PTR)nat_go < 0x10000ULL) return;
    before = *(unsigned char *)((char *)nat_go + GO_NATIVE_ACTIVE);
    if (before == 0) return;   /* 已隐藏，静默 */
    ((FN_SETACTIVE)(g_base + R_GO_SETACTIVE))(mgd_go, 0);
    after = *(unsigned char *)((char *)nat_go + GO_NATIVE_ACTIVE);
    lg("[aventry] MailBtn/2 SetActive(false) node=%p mgdGO=%p natGO=%p activeSelf %d -> %d",
       node, mgd_go, nat_go, (int)before, (int)after);
}

/* DoSetupView 完成后触发（主线程） */
static __attribute__((noinline)) void __fastcall h_main_dosetup(void *self)
{
    if (g_tramp_main_dosetup) ((FN_VOID1)g_tramp_main_dosetup)(self);
    mainui_start_timer();   /* M 组：主线程启动 200ms 命令轮询定时器（一次） */
    if (g_cfg_chatbar_hide && self) chatbar_hide_extra(self);
    if (g_cfg_hide_avatar_entry && self) { g_aventry_ctx = self; aventry_poll(); }
    if (!g_cfg_pinfo || !self) return;
    if (!*(void **)((char *)self + PINFO_CTX_OFF)) {
        if (InterlockedExchange(&g_pinfo_logged, 1) == 0)
            lg("[pinfo] MainPageContext.SetupView returned, ctx=%p _playerInfoCmpt=NULL -> 尝试手动加载", self);
        pinfo_attempt(self);
    }
}

/* 仅主界面显示 TeamBriefPanel：其他页面盖上来时 MainPageContext.SetActive(false) -> 隐藏 */
static void pinfo_apply_tb_active(int on)
{
    if (!g_base || !g_pinfo_tb_mgd_go) return;
    if (g_pinfo_tb_state == on) return;
    ((FN_SETACTIVE)(g_base + R_GO_SETACTIVE))(g_pinfo_tb_mgd_go, on ? 1 : 0);
    g_pinfo_tb_state = on;
    lg("[pinfo] TeamBriefPanel SetActive(%d) [page-scope] managedGO=%p", on ? 1 : 0, g_pinfo_tb_mgd_go);
}

static __attribute__((noinline)) void __fastcall h_main_setactive(void *self, int active)
{
    if (g_tramp_main_setactive) ((FN_VOID1B)g_tramp_main_setactive)(self, active);
    mainui_start_timer();   /* M 组兜底 */
    if (g_cfg_pinfo && self && self == g_pinfo_ctx) {
        int on = active ? 1 : 0;
        lg("[pinfo] MainPageContext.SetActive(%d) -> TeamBriefPanel active=%d", active, on);
        pinfo_apply_tb_active(on);
    }
}

/* MainPagePlayerInfoCmpt.SetupView 守卫：V1 手动对象只走 SetupPlayerInfo */
static __attribute__((noinline)) void __fastcall h_pinfo_setupview(void *self)
{
    if (!self) return;
    if (g_cfg_pinfo && !*(void **)((char *)self + PINFO_F_EXP)) {
        /* V1 手动对象：没有 V2 exp slider（0x90=0），只做昵称/等级刷新，避开其余 V2 分支 */
        void *nm = *(void **)((char *)self + PINFO_F_NAME);
        void *lv = *(void **)((char *)self + PINFO_F_LEVEL);
        lg("[pinfo] SetupView V1-guard self=%p name=%p level=%p", self, nm, lv);
        if (nm && lv) ((FN_VOID1)(g_base + R_PINFO_SETUPPINFO))(self);
        return;
    }
    if (g_tramp_pinfo_setupview) ((FN_VOID1)g_tramp_pinfo_setupview)(self);
}

/* ================= M 组：主线程安全的一键隐藏主界面 UI =================
 * GM 页面的 hook 只写命令文件 <bh3patch.dll 目录>\main_ui_hide.cmd；
 * 本组在 BaseMonoCanvas.Update（0x18664F020，Unity 主线程每帧）里节流(200ms)轮询该文件，
 * 命中后在主线程扫描受管堆，对主界面两个 UI 视图根调用 GameObject.SetActive(false)：
 *   MainPageContext            klass 0x50000D30EC0 -> ctx+0x18 视图根 MainPage(Clone)
 *   PlayerStatusWidgetContext  klass 0x50000D525B8 -> ctx+0x18 视图根 PlayerStatusPanel(Clone)
 * 樱花粒子/人物模型在 3D 场景中，不在这两个根下，不受影响。
 * 文件内容以 s/S 开头为恢复显示(show)，其它（hide）为隐藏；处理完即删除文件。
 * 主界面尚未加载完时（扫不到实例）保留文件继续重试，最多 15 秒。
 */
#define R_CANVAS_UPDATE    0x65DFBA0u     /* MonoMainCanvas.Update（IDA 0x1865DFBA0，每帧，主线程；BaseMonoCanvas.Update 实际不被调用） */
#define UI_KLASS_MAIN      0x50000D30EC0ULL
#define UI_KLASS_PSW       0x50000D525B8ULL
#define UI_GO_KLASS        0x50000A8E698ULL
#define UI_VIEW_OFF        0x18u          /* context+0x18 = 托管 GameObject 视图根 */

static DWORD g_mainui_last_poll;
static DWORD g_mainui_cmd_since;
static volatile LONG g_mainui_timer_started;

typedef void (__fastcall *FN_SETACTIVE_MUI)(void *, int);

/* 主线程 WM_TIMER 回调：Unity 主线程消息泵会派发 WM_TIMER，因此这里等于主线程执行 */
static VOID CALLBACK mainui_timer(HWND hwnd, UINT msg, UINT_PTR id, DWORD tick)
{
    (void)hwnd; (void)msg; (void)id; (void)tick;
    if (g_cfg_mainui) mainui_poll_cmd();
    if (g_cfg_kq_patch) keqing_poll_cmd();
    if (g_cfg_hide_avatar_entry) aventry_poll();
}

/* 由主线程 hook（MainPageContext.SetupView）调用：只建一次 200ms 定时器 */
static void mainui_start_timer(void)
{
    if (!g_cfg_mainui && !g_cfg_kq_patch && !g_cfg_hide_avatar_entry) return;
    if (InterlockedCompareExchange(&g_mainui_timer_started, 1, 0) != 0) return;
    UINT_PTR id = SetTimer(NULL, 0, 200, mainui_timer);
    if (id) {
        lg("[mainui] 主线程 timer 已启动 id=%llu（200ms 轮询 main_ui_hide.cmd / keqing_m43.cmd）", (unsigned long long)id);
    } else {
        InterlockedExchange(&g_mainui_timer_started, 0);
        lg("[mainui] SetTimer 失败 err=%lu", GetLastError());
    }
}

/* 主线程：扫堆找 context 实例并对视图根调 SetActive(on)。返回实际切换数量。 */
static int mainui_apply(int on)
{
    int done = 0;
    if (!g_base) return 0;
    const u64 klasses[2] = { UI_KLASS_MAIN, UI_KLASS_PSW };
    const char *labels[2] = { "MainPage(Clone)", "PlayerStatusPanel(Clone)" };
    u64 addr = 0x70000000000ULL;
    while (addr < 0x80000000000ULL) {
        MEMORY_BASIC_INFORMATION mbi;
        if (!VirtualQuery((LPCVOID)(ULONG_PTR)addr, &mbi, sizeof(mbi))) break;
        u64 rbase = (u64)(ULONG_PTR)mbi.BaseAddress;
        u64 rsize = (u64)mbi.RegionSize;
        if (!rsize) break;
        DWORD prot = mbi.Protect;
        int readable = (mbi.State == MEM_COMMIT)
            && (prot & (PAGE_READONLY | PAGE_READWRITE | PAGE_WRITECOPY | PAGE_EXECUTE_READ
                        | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY))
            && !(prot & (PAGE_GUARD | PAGE_NOACCESS));
        if (readable && rsize >= 0x1000 && rsize <= 0x4000000ULL) {
            const u64 *p = (const u64 *)rbase;
            u64 n = rsize / 8;
            for (u64 i = 0; i < n; ++i) {
                u64 v = p[i];
                int which = (v == klasses[0]) ? 0 : (v == klasses[1]) ? 1 : -1;
                if (which < 0) continue;
                u64 va = rbase + i * 8;
                /* 只接受 monitor 字段为 0 的对象头，避免静态引用槽误命中 */
                if (*(u64 *)(va + 8) != 0) continue;
                u64 view = *(u64 *)(va + UI_VIEW_OFF);
                if (view < 0x70000000000ULL || view >= 0x80000000000ULL) continue;
                if (*(u64 *)view != UI_GO_KLASS) continue;
                u64 nat = *(u64 *)(view + 0x10);
                if (nat < 0x10000ULL) continue;
                unsigned char before = *(unsigned char *)(nat + GO_NATIVE_ACTIVE);
                if (before == (unsigned char)(on ? 1 : 0)) continue;   /* 已是目标状态 */
                ((FN_SETACTIVE_MUI)(g_base + R_GO_SETACTIVE))((void *)view, on ? 1 : 0);
                unsigned char after = *(unsigned char *)(nat + GO_NATIVE_ACTIVE);
                lg("[mainui] %s %s ctx=%llX view=%llX activeSelf %d -> %d",
                   on ? "show" : "hide", labels[which], (unsigned long long)va,
                   (unsigned long long)view, (int)before, (int)after);
                if (after == (unsigned char)(on ? 1 : 0)) done++;
            }
        }
        addr = rbase + rsize;
    }
    return done;
}

/* 主线程节流轮询命令文件 */
static void mainui_poll_cmd(void)
{
    DWORD now = GetTickCount();
    if (now - g_mainui_last_poll < 150) return;
    g_mainui_last_poll = now;

    char path[MAX_PATH];
    lstrcpynA(path, g_dir, MAX_PATH);
    lstrcatA(path, "main_ui_hide.cmd");
    if (GetFileAttributesA(path) == INVALID_FILE_ATTRIBUTES) {
        g_mainui_cmd_since = 0;
        return;
    }
    if (g_mainui_cmd_since == 0) g_mainui_cmd_since = now;
    if (now - g_mainui_cmd_since > 15000) {
        lg("[mainui] 命令文件 15s 未处理（主界面尚未就绪？），放弃并删除");
        DeleteFileA(path);
        g_mainui_cmd_since = 0;
        return;
    }

    char buf[32];
    ZeroMemory(buf, sizeof(buf));
    HANDLE f = CreateFileA(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                           NULL, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
    if (f == INVALID_HANDLE_VALUE) return;
    DWORD rd = 0;
    ReadFile(f, buf, sizeof(buf) - 1, &rd, NULL);
    CloseHandle(f);
    int on = (buf[0] == 's' || buf[0] == 'S') ? 1 : 0;   /* show / hide */
    int n = mainui_apply(on);
    if (n > 0) {
        lg("[mainui] 命令 %s 完成：%d 个 UI 根（主线程）", on ? "show" : "hide", n);
        DeleteFileA(path);
        g_mainui_cmd_since = 0;
    } else if (now - g_mainui_cmd_since > 3000) {
        static DWORD last_log;
        if (now - last_log > 3000) {
            last_log = now;
            lg("[mainui] 未找到主界面 UI 根（不在主界面/仍在加载），继续重试");
        }
    }
}

/* ================= K 组：主线程安全刻晴 M43 剑气补丁 =================
 * GM 页面 _keqing-m43-wave 只写命令文件 <bh3patch.dll 目录>\keqing_m43.cmd；
 * 本组在 M 组的主线程 200ms 定时器里轮询该文件，命中后在进程内扫描受管堆
 * （ACE 会拦外部进程 RPM，必须进程内读写），找到 WeaponData 24244 行
 * （slot ids [1160,2211,2212] + prop1 Param1=21.764193）后把 84 字节改成
 * kit "wave"：(slot1=1159 取自 21444 槽1, slot2/3 清空)，写回并校验。
 * 只改进程内存、不落盘（重启即还原）；处理完删除命令文件并写状态文件供 GM 状态显示。
 * 若还没打开武器详情界面（行未加载），保留文件继续重试，最多 15 秒。
 */
#define KQ_ROW_LEN      84
#define KQ_SLOT         28
static const BYTE KQ_TARGET[KQ_ROW_LEN] = {
    0x87,0x04,0x00,0x00,0x2B,0xD9,0x01,0x3E,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
    0xFC,0xFC,0xF7,0x39,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
    0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
    0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
    0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
    0x00,0x00,0x00,0x00
};
/* prop1 Param1 的 float 字节：原值 21.764193 = 11 1D AE 41；目标 0.126805 = 2B D9 01 3E */
static const BYTE KQ_P1_ORIG[4] = { 0x11, 0x1D, 0xAE, 0x41 };
static const BYTE KQ_P1_WAVE[4] = { 0x2B, 0xD9, 0x01, 0x3E };

static DWORD g_kq_last_scan;
static DWORD g_kq_cmd_since;
static DWORD g_kq_last_log;

static void kq_write_state(u64 row, int slot1)
{
    char path[MAX_PATH];
    lstrcpynA(path, g_dir, MAX_PATH);
    lstrcatA(path, "keqing_m43_state.txt");
    char buf[128];
    int n = wsprintfA(buf, "pid=%lu row=0x%08lX%08lX slot1=%d\r\n",
                      (unsigned long)GetCurrentProcessId(),
                      (unsigned long)(row >> 32), (unsigned long)(row & 0xFFFFFFFFULL), slot1);
    HANDLE f = CreateFileA(path, GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                           NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (f != INVALID_HANDLE_VALUE) {
        DWORD w = 0;
        WriteFile(f, buf, (DWORD)n, &w, NULL);
        CloseHandle(f);
    }
}

/* 在主线程进程内扫描受管堆找 24244 行；找到后写入 wave kit。
 * 返回 1=已处理（写入成功或已是目标态），0=未找到/失败。 */
static int keqing_apply(void)
{
    u64 addr = 0x70000000000ULL;
    while (addr < 0x80000000000ULL) {
        MEMORY_BASIC_INFORMATION mbi;
        if (!VirtualQuery((LPCVOID)(ULONG_PTR)addr, &mbi, sizeof(mbi))) break;
        u64 rbase = (u64)(ULONG_PTR)mbi.BaseAddress;
        u64 rsize = (u64)mbi.RegionSize;
        if (!rsize) break;
        DWORD prot = mbi.Protect;
        int readable = (mbi.State == MEM_COMMIT)
            && (prot & (PAGE_READONLY | PAGE_READWRITE | PAGE_WRITECOPY | PAGE_EXECUTE_READ
                        | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY))
            && !(prot & (PAGE_GUARD | PAGE_NOACCESS));
        if (readable && mbi.Type == MEM_PRIVATE && rsize >= 0x1000 && rsize <= 0x4000000ULL) {
            const BYTE *p = (const BYTE *)rbase;
            u64 n = rsize;
            for (u64 i = 4; i + KQ_SLOT * 3 <= n; ++i) {
                if (p[i] != 0x11 && p[i] != 0x2B) continue;
                int is_orig = (p[i] == 0x11 && p[i + 1] == 0x1D && p[i + 2] == 0xAE && p[i + 3] == 0x41);
                int is_wave = (!is_orig && p[i] == 0x2B && p[i + 1] == 0xD9 && p[i + 2] == 0x01 && p[i + 3] == 0x3E);
                if (!is_orig && !is_wave) continue;
                BYTE *row = (BYTE *)(p + i - 4);
                int s1 = *(int *)(row + 0);
                int s2 = *(int *)(row + KQ_SLOT);
                int s3 = *(int *)(row + KQ_SLOT * 2);
                if (is_orig) {
                    if (s1 != 1160 || s2 != 2211 || s3 != 2212) continue;
                    lg("[keqing] 找到 24244 行 row=%p（slot %d/%d/%d），写入 wave kit", row, s1, s2, s3);
                    memcpy(row, KQ_TARGET, KQ_ROW_LEN);
                    if (memcmp(row, KQ_TARGET, KQ_ROW_LEN) != 0) {
                        lg("[keqing] 写入后回读不一致，失败");
                        return 0;
                    }
                    lg("[keqing] 写入成功 84B：slot1 1160 -> 1159（剑气），slot2/3 清空；row=%p",
                       row);
                    kq_write_state((u64)(ULONG_PTR)row, 1159);
                    return 1;
                } else {
                    if (s1 != 1159 || s2 != 0 || s3 != 0) continue;
                    lg("[keqing] row=%p 已经是 wave 状态（slot 1159/0/0），无需重复写", row);
                    kq_write_state((u64)(ULONG_PTR)row, 1159);
                    return 1;
                }
            }
        }
        addr = rbase + rsize;
    }
    return 0;
}

static void keqing_poll_cmd(void)
{
    DWORD now = GetTickCount();
    char path[MAX_PATH];
    lstrcpynA(path, g_dir, MAX_PATH);
    lstrcatA(path, "keqing_m43.cmd");
    if (GetFileAttributesA(path) == INVALID_FILE_ATTRIBUTES) {
        g_kq_cmd_since = 0;
        return;
    }
    if (g_kq_cmd_since == 0) g_kq_cmd_since = now;
    if (now - g_kq_cmd_since > 15000) {
        lg("[keqing] 命令文件 15s 未处理（武器表未加载/没打开武器详情界面？），放弃并删除");
        DeleteFileA(path);
        g_kq_cmd_since = 0;
        return;
    }
    if (now - g_kq_last_scan < 800) return;   /* 扫描较重，未命中时最多 800ms 一次 */
    g_kq_last_scan = now;
    if (keqing_apply()) {
        lg("[keqing] 命令完成（主线程）");
        DeleteFileA(path);
        g_kq_cmd_since = 0;
    } else if (now - g_kq_cmd_since > 2500 && now - g_kq_last_log > 3000) {
        g_kq_last_log = now;
        lg("[keqing] 未找到 24244 行（请先打开刻晴 M43 武器详情界面），继续重试");
    }
}

/* ================= G 组：旧角色页二级详情页 WeaponTab 缺 TypeText 节点判空兼容 =================
 * MonoAvatarDetailWeaponTab.SetupWeaponInfo (0x5FC1B50)：
 *   0x5FC1F13 call FindChild(view, "Info/Title/Equipment/TypeText")
 *   0x5FC1F19 test rax,rax
 *   0x5FC1F1C jz 0x5FC1F94        ; 原逻辑：FindChild 返回 0 -> 调 NRE helper
 *   0x5FC1F1E mov r14,rax         ; 5 字节：74 76 49 89 C6
 * 旧 prefab 无该节点，导致 NRE 并中断整个 AvatarDetailPageContext.SetupView。
 * 这里整段 5 字节改 E9 -> 近处 cave：rax==0 时跳到同函数 TypeText 为空时的既有续点
 * 0x5FC2054（后续 3dModel/Resistance 等逻辑不依赖本块），否则原样 mov r14,rax 后回 0x5FC1F21。
 */
#define R_DETAIL_WTEXT_SITE 0x5FC1F1Cu
#define R_DETAIL_WTEXT_NULL 0x5FC2054u
#define R_DETAIL_WTEXT_CONT 0x5FC1F21u

static int patch_detail_weapon_typetext(void)
{
    if (!g_cfg_detail_typetext) {
        lg("[detail] typetext_guard=0，跳过");
        return 0;
    }
    static const BYTE orig[5] = { 0x74, 0x76, 0x49, 0x89, 0xC6 };
    BYTE *site = g_base + R_DETAIL_WTEXT_SITE;
    if (memcmp(site, orig, sizeof(orig)) != 0) {
        lg("[detail] TypeText 站点字节不符: %02X %02X %02X %02X %02X，跳过",
           site[0], site[1], site[2], site[3], site[4]);
        return 0;
    }
    BYTE *cave = (BYTE *)alloc_near(site, 64);
    if (!cave) { lg("[detail] TypeText cave alloc 失败"); return 0; }
    /* cave:
     *   48 85 C0              test rax, rax
     *   0F 84 rel32           jz   0x5FC2054
     *   49 89 C6              mov  r14, rax
     *   E9 rel32              jmp  0x5FC1F21
     */
    int i = 0;
    cave[i++] = 0x48; cave[i++] = 0x85; cave[i++] = 0xC0;
    cave[i++] = 0x0F; cave[i++] = 0x84;
    *(INT32 *)(cave + i) = (INT32)((g_base + R_DETAIL_WTEXT_NULL) - (cave + i + 4));
    i += 4;
    cave[i++] = 0x49; cave[i++] = 0x89; cave[i++] = 0xC6;
    cave[i++] = 0xE9;
    *(INT32 *)(cave + i) = (INT32)((g_base + R_DETAIL_WTEXT_CONT) - (cave + i + 4));
    i += 4;

    DWORD old;
    if (!VirtualProtect(site, 5, PAGE_EXECUTE_READWRITE, &old)) {
        lg("[detail] TypeText site VirtualProtect 失败");
        return 0;
    }
    site[0] = 0xE9;
    *(INT32 *)(site + 1) = (INT32)(cave - (site + 5));
    VirtualProtect(site, 5, old, &old);
    FlushInstructionCache(GetCurrentProcess(), site, 5);
    FlushInstructionCache(GetCurrentProcess(), cave, i);
    lg("[detail] WeaponTab TypeText 判空兼容 ok site=%X cave=%p", R_DETAIL_WTEXT_SITE, (void *)cave);
    return 1;
}

/* ================= G2：旧角色页二级详情 SkillTab 锁图标解锁 =================
 * AvatarDetailPageContext.SetupMeiHairFade（0x4A77CE0，SetupView 末尾调用）：
 *   0x4A77D09 mov ecx,2 / call UnlockByTutorial(0x6A7F0E0)        ; UnlockUIData id=2
 *   0x4A77D17 mov ecx,2 / call [mission/tutorial unlock check]     ; 同上 id=2
 *   ...
 *   0x4A77D21 mov bl,1 ; 两处校验通过则 bl=1，否则 bl=readonly(+0xFE)
 *   0x4A77D31 ... 后续把 bl 写入 SkillTabBtn 状态，并把 TabBtns/SkillTabBtn/Lock active = !bl
 * 本机服务端任务进度未把 unlockByMission=10001 置为完成，两处校验失败 -> 所有角色技能页签显示锁定。
 * 补丁：0x4A77D09 起 7 字节改为 B3 01 (mov bl,1) + E9 rel32 -> 0x4A77D31，强制按已解锁处理。
 */
#define R_DETAIL_SKILLLOCK_SITE 0x4A77D09u
#define R_DETAIL_SKILLLOCK_UNLOCK 0x4A77D31u
#define R_DETAIL_SKILLLOCK_CALL 0x6A7F0E0u

static int patch_detail_skill_lock(void)
{
    if (!g_cfg_detail_skill_unlock) {
        lg("[detail] skill_lock_unlock=0，跳过");
        return 0;
    }
    static const BYTE orig[6] = { 0xB9, 0x02, 0x00, 0x00, 0x00, 0xE8 };
    BYTE *site = g_base + R_DETAIL_SKILLLOCK_SITE;
    if (memcmp(site, orig, sizeof(orig)) != 0) {
        lg("[detail] SkillLock 站点字节不符: %02X %02X %02X %02X %02X %02X，跳过",
           site[0], site[1], site[2], site[3], site[4], site[5]);
        return 0;
    }
    BYTE *calltgt = site + 10 + *(INT32 *)(site + 6);
    if (calltgt != g_base + R_DETAIL_SKILLLOCK_CALL) {
        lg("[detail] SkillLock 调用目标不符: RVA %llX，跳过", (u64)(calltgt - g_base));
        return 0;
    }
    DWORD old;
    if (!VirtualProtect(site, 7, PAGE_EXECUTE_READWRITE, &old)) {
        lg("[detail] SkillLock VirtualProtect 失败");
        return 0;
    }
    site[0] = 0xB3; site[1] = 0x01;                   /* mov bl, 1 */
    site[2] = 0xE9;                                   /* jmp 0x4A77D31 */
    *(INT32 *)(site + 3) = (INT32)((g_base + R_DETAIL_SKILLLOCK_UNLOCK) - (site + 7));
    VirtualProtect(site, 7, old, &old);
    FlushInstructionCache(GetCurrentProcess(), site, 7);
    lg("[detail] SkillTab 锁图标解锁 ok site=%X", R_DETAIL_SKILLLOCK_SITE);
    return 1;
}

/* ================= G3：旧角色页（AvatarOverviewPage）技能入口解锁 =================
 * AvatarOverviewPageContext.SetupClassName（0x90652C0）负责刷新角色页右侧
 * "Info/Unlock/Right/Skill" 区域（Skill / Skill/Lock / SkillPoint 文案）：
 *   UnlockByTutorial(1) / CloudEmitter_.cctor(1) 判定 UnlockUIData id=1
 *   0x90654F6  or dil, bl     ; v2 = v4 | v2（技能入口是否已解锁）
 *   之后 v2 被写入 Info/Unlock/Right/Skill 与 Info/Unlock/Right/Skill/Lock（!v2）
 * 本机服务端任务进度未完成 -> v2=0 -> 角色页技能入口显示未解锁。
 * 补丁：0x90654F6 起 3 字节 40 08 DF(or dil,bl) 改为 40 B7 01(mov dil,1)，强制已解锁。
 */
#define R_OV_SKILLLOCK_SITE 0x90654F6u

static int patch_overview_skill_lock(void)
{
    if (!g_cfg_overview_skill_unlock) {
        lg("[detail] overview_skill_unlock=0，跳过");
        return 0;
    }
    static const BYTE orig[3] = { 0x40, 0x08, 0xDF };
    BYTE *site = g_base + R_OV_SKILLLOCK_SITE;
    if (memcmp(site, orig, sizeof(orig)) != 0) {
        lg("[detail] OverviewSkillLock 站点字节不符: %02X %02X %02X，跳过",
           site[0], site[1], site[2]);
        return 0;
    }
    DWORD old;
    if (!VirtualProtect(site, 3, PAGE_EXECUTE_READWRITE, &old)) {
        lg("[detail] OverviewSkillLock VirtualProtect 失败");
        return 0;
    }
    site[0] = 0x40; site[1] = 0xB7; site[2] = 0x01;   /* mov dil, 1 */
    VirtualProtect(site, 3, old, &old);
    FlushInstructionCache(GetCurrentProcess(), site, 3);
    lg("[detail] OverviewPage 技能入口解锁 ok site=%X", R_OV_SKILLLOCK_SITE);
    return 1;
}

/* ================= G5：补给页抽卡入口强制显示 =================
 * SupplyEntrancePageContext.SetupGachaPopUpView（VA 0x1875A6D70，RVA 0x75A6D70）：
 *   v9 = UnlockByTutorial(6) && CloudEmitter_.cctor(6)    ; UnlockUIData id=6
 *   之后 qword_181E2A090(节点(qword_18207FD48), v9) 控制抽卡入口节点显隐；
 *   v9!=0 时还会写 [this+0xA8]=1、++[this+0xAC]（GetViewStyle 布局判断用）。
 * 本机服务端即使把 unlockByMission=10009 回成 FINISH，CloudEmitter_.cctor(6)
 * 客户端侧仍返回 0，抽卡入口不显示。
 * 补丁：RVA 0x75A6D93 起 30 字节（两段判定 + 赋值）整段替换为：
 *   BF 01 00 00 00  mov edi, 1
 *   E9 14 00 00 00  jmp 0x75A6DB1
 *   90 × 20         nop
 * 原字节：B9 06 00 00 00 E8 43 83 4D FF 84 C0 74 0E
 *         B9 06 00 00 00 E8 85 85 4D FF 89 C7 EB 02 31 FF
 * 跳到 0x75A6DB1 后后续节点显隐、SetupLayout/GetPopupType/SetupFreeGachaTicketView/
 * SetupDiscountView 全部按原逻辑执行（edi 恒为 1）。
 */
#define R_GACHA_ENTRY_SITE 0x75A6D93u
#define R_GACHA_ENTRY_CONT 0x75A6DB1u

static int patch_gacha_entry(void)
{
    if (!g_cfg_gacha_entry_unlock) {
        lg("[detail] gacha_entry_unlock=0，跳过");
        return 0;
    }
    static const BYTE orig[30] = {
        0xB9, 0x06, 0x00, 0x00, 0x00, 0xE8, 0x43, 0x83, 0x4D, 0xFF,
        0x84, 0xC0, 0x74, 0x0E, 0xB9, 0x06, 0x00, 0x00, 0x00, 0xE8,
        0x85, 0x85, 0x4D, 0xFF, 0x89, 0xC7, 0xEB, 0x02, 0x31, 0xFF
    };
    BYTE *site = g_base + R_GACHA_ENTRY_SITE;
    if (memcmp(site, orig, sizeof(orig)) != 0) {
        lg("[detail] GachaEntry 站点字节不符: %02X %02X %02X %02X %02X，跳过",
           site[0], site[1], site[2], site[3], site[4]);
        return 0;
    }
    DWORD old;
    if (!VirtualProtect(site, sizeof(orig), PAGE_EXECUTE_READWRITE, &old)) {
        lg("[detail] GachaEntry VirtualProtect 失败");
        return 0;
    }
    site[0] = 0xBF; site[1] = 0x01; site[2] = 0x00; site[3] = 0x00; site[4] = 0x00; /* mov edi, 1 */
    site[5] = 0xE9;                                                                   /* jmp 0x75A6DB1 */
    *(INT32 *)(site + 6) = (INT32)((g_base + R_GACHA_ENTRY_CONT) - (site + 10));
    for (int i = 10; i < (int)sizeof(orig); ++i) site[i] = 0x90;
    VirtualProtect(site, sizeof(orig), old, &old);
    FlushInstructionCache(GetCurrentProcess(), site, sizeof(orig));
    lg("[detail] 补给页抽卡入口强制显示 ok site=%X", R_GACHA_ENTRY_SITE);
    return 1;
}

/* ================= G6：材料数量满上限提示跳过 =================
 * 客户端 StorageModule.IsMaterialInWhiteListForMaxLimitFull（VA 0x1875978D0）
 *   判断材料是否在「数量上限白名单」且已满。客户端共 9 处调用都汇流到这里：
 *   GetReachFirstMaxLimitMatrial / IsMaterialInWhiteListForMaxLimit /
 *   GetMaterialInWhiteListFullHintDesc / IsItemStorageFull / 邮件附件领取等，
 *   命中后弹出「#1数量已达上限,请及时处理」（文本 hash 370672266）。
 * 但 IsItemStorageFull 在白名单判断为 0 后，还会继续对每件材料调用
 *   自身的 IsReachMaxLimit（vtable+400），秘银(4)/星石(5) 等货币数量超限时
 *   仍会逐项命中并弹「#1数量达到上限」。
 * 补丁两处：
 *   ① R_STORAGE_WL_FULL：入口 56 57 48（push rsi; push rdi; sub rsp）→ 31 C0 C3，
 *      恒返回 0=不在白名单/未满；
 *   ② R_STORAGE_FULL：StorageModule.IsItemStorageFull（VA 0x187597590）入口
 *      55 41 56（push rbp; push r14; push rsi）→ 31 C0 C3，恒返回 0=未满，
 *      所有「数量已达上限」类提示（含秘银/星石等货币）一并跳过。
 */
#define R_STORAGE_WL_FULL 0x75978D0u
#define R_STORAGE_FULL    0x7597590u

static int patch_storage_max_tip(void)
{
    if (!g_cfg_max_num_tip_skip) {
        lg("[detail] max_num_tip_skip=0，跳过");
        return 0;
    }
    static const BYTE orig1[3] = { 0x56, 0x57, 0x48 };
    static const BYTE orig2[3] = { 0x55, 0x41, 0x56 };
    BYTE *site1 = g_base + R_STORAGE_WL_FULL;
    BYTE *site2 = g_base + R_STORAGE_FULL;
    if (memcmp(site1, orig1, sizeof(orig1)) != 0) {
        lg("[detail] MaxNumTip 站点1字节不符: %02X %02X %02X，跳过",
           site1[0], site1[1], site1[2]);
        return 0;
    }
    if (memcmp(site2, orig2, sizeof(orig2)) != 0) {
        lg("[detail] MaxNumTip 站点2字节不符: %02X %02X %02X，跳过",
           site2[0], site2[1], site2[2]);
        return 0;
    }
    DWORD old;
    if (!VirtualProtect(site1, sizeof(orig1), PAGE_EXECUTE_READWRITE, &old)) {
        lg("[detail] MaxNumTip VirtualProtect(1) 失败");
        return 0;
    }
    site1[0] = 0x31; site1[1] = 0xC0; site1[2] = 0xC3;   /* xor eax,eax; ret */
    VirtualProtect(site1, sizeof(orig1), old, &old);
    FlushInstructionCache(GetCurrentProcess(), site1, sizeof(orig1));
    lg("[detail] 白名单材料满上限提示跳过 ok site=%X", R_STORAGE_WL_FULL);

    if (!VirtualProtect(site2, sizeof(orig2), PAGE_EXECUTE_READWRITE, &old)) {
        lg("[detail] MaxNumTip VirtualProtect(2) 失败");
        return 1;
    }
    site2[0] = 0x31; site2[1] = 0xC0; site2[2] = 0xC3;   /* xor eax,eax; ret */
    VirtualProtect(site2, sizeof(orig2), old, &old);
    FlushInstructionCache(GetCurrentProcess(), site2, sizeof(orig2));
    lg("[detail] 存储满判定跳过（含秘银/星石上限提示）ok site=%X", R_STORAGE_FULL);
    return 1;
}

/* ================= G4：量子奇点 20 场盘 ChangeHardLevel 越界 Lua 补丁 =================
 * 8.5 客户端 Lua QuantumEndlessCommon.lua:552（ChangeHardLevel）索引
 * Layerhardlevel[MonsterGroupIndex+15]，该表只有 1..20 项；20 场盘（如 400061）第 6 场起
 * MonsterGroupIndex>=6 → 索引 21+ → nil → LuaScriptException 打死刷怪协程
 * （与 7.0 同源同报错，参考 7.0 qt_watch.py PATCH_HL）。
 * 做法：hook UserAssembly 的 LuaDLL.lua_gettop 包装（RVA 0x996C0F0，IDA 名 lua_type）抓 lua_State*，
 * 每进一场都是新 lua_State；发现新 state 后用 ulua.dll 的 luaL_loadstring + lua_pcall 注入：
 * 把全局 ChangeHardLevel 包一层，调用方 source 含 QuantumEndless 时把 >20 的索引 -15（21→6 … 35→20）。
 */
/* 架构对齐 7.0 inject_pkg/bh3bypass.c [qtpatch]：
 *   1) hook ulua.dll 导出的 lua_gettop（只把 rcx=lua_State* 记到 g_lua_state，不写 lua）；
 *   2) 等待线程发现新 L 或每 30s 调 lua_sethook(L, qt_hook, LUA_MASKCOUNT, 5000)；
 *   3) 指令计数回调在游戏主线程 VM 循环里触发，节流 1.2s 后用 luaL_loadstring+lua_pcall
 *      注入 ChangeHardLevel 包装，settop 恢复栈。回调里注入天然在主线程，不跨线程写 lua_State。
 */
#define QTP_HOOK_COUNT 5000
#define QTP_REARM_MS   30000
#define QTP_GAP_MS     1200
#define LUA_MASKCOUNT  1

typedef void (*lua_sethook_t)(void *L, void *f, int mask, int count);
typedef int  (*lua_loadstr_t)(void *L, const char *s);
typedef int  (*lua_pcall_t)(void *L, int nargs, int nres, int ef);
typedef int  (*lua_gettop_t)(void *L);
typedef void (*lua_settop_t)(void *L, int idx);
typedef const char *(*lua_tolstring_t)(void *L, int idx, void *len);

static lua_sethook_t  p_lua_sethook = NULL;
static lua_loadstr_t  p_lua_loadstr = NULL;
static lua_pcall_t    p_lua_pcall = NULL;
static lua_gettop_t   p_lua_gettop = NULL;
static lua_settop_t   p_lua_settop = NULL;
static lua_tolstring_t p_lua_tolstring = NULL;
static void *g_lua_gettop_tramp = NULL;

static volatile LONG64 g_lua_state = 0;
static volatile LONG64 g_qt_cur_L = 0;
static volatile LONG64 g_qt_seen_L = 0;
static volatile LONG   g_qt_busy = 0;
static volatile DWORD  g_qt_last = 0;
static volatile LONG   g_qt_first_hook = 0;
static volatile LONG   g_qt_tries = 0;
static volatile LONG64 g_qt_nordy_L = 0;
static volatile LONG   g_lua_hook_installed = 0;
static volatile LONG   g_lua_resolved = 0;

static const char *LUA_QTFIX_CHUNK =
    "local orig = ChangeHardLevel\n"
    "local function src_ok(level)\n"
    "  local ok, i = pcall(debug.getinfo, level, 'S')\n"
    "  if not ok or type(i) ~= 'table' then return true end\n"
    "  local s = i.source or ''\n"
    "  if s == '' or s == '=[C]' then return true end\n"
    "  return string.find(s, 'QuantumEndless', 1, true) ~= nil\n"
    "    or string.find(s, 'NewOpenWorldEndless', 1, true) ~= nil\n"
    "    or string.find(s, 'OWEndless', 1, true) ~= nil\n"
    "end\n"
    "_G.__bh3qt_src_ok = src_ok\n"
    "if type(orig) == 'function' and _G.__bh3qt_fn ~= orig then\n"
    "  local w = function(index)\n"
    "    if not src_ok(3) then return orig(index) end\n"
    "    local i = tonumber(index)\n"
    "    if i and i > 20 then i = i - 15 end\n"
    "    if i and i > 20 then i = 20 end\n"
    "    if not i or i < 1 then i = 1 end\n"
    "    return orig(i)\n"
    "  end\n"
    "  _G.ChangeHardLevel = w\n"
    "  _G.__bh3qt_fn = w\n"
    "end\n"
    "local ld = _G.LevelDesign\n"
    "if type(ld) == 'table' then\n"
    "  if ld.StartAutoChangeLevelScoreByTime ~= nil then ld.StartAutoChangeLevelScoreByTime = function() end end\n"
    "  if ld.SetOWEndlessLevelScoreMode ~= nil then ld.SetOWEndlessLevelScoreMode = function() end end\n"
    "elseif type(ld) == 'userdata' then\n"
    "  local meta = getmetatable(ld)\n"
    "  if type(meta) ~= 'table' and debug and debug.getmetatable then meta = debug.getmetatable(ld) end\n"
    "  if type(meta) == 'table' then\n"
    "    local origix = rawget(meta, '__bh3qt_orig_ix')\n"
    "    if origix == nil then\n"
    "      origix = rawget(meta, '__index')\n"
    "      if origix ~= nil then rawset(meta, '__bh3qt_orig_ix', origix) end\n"
    "    end\n"
    "    _G.__bh3qt_boss_raw = function(key)\n"
    "      if type(origix) == 'function' then return origix(ld, key) end\n"
    "      if type(origix) == 'table' then return origix[key] end\n"
    "      return nil\n"
    "    end\n"
    "    rawset(meta, '__index', function(tbl, key)\n"
    "      if tbl ~= ld then\n"
    "        if type(origix) == 'function' then return origix(tbl, key) end\n"
    "        if type(origix) == 'table' then return origix[key] end\n"
    "        return nil\n"
    "      end\n"
    "      if key == 'StartAutoChangeLevelScoreByTime' then return function(self, ...)\n"
    "        local fn = _G.__bh3qt_boss_raw and _G.__bh3qt_boss_raw(key)\n"
    "        if fn == nil then return end\n"
    "        if not _G.__bh3qt_src_ok(3) then return fn(self, ...) end\n"
    "        local ok = pcall(fn, self, ...)\n"
    "        if not ok then pcall(fn, self, 1000, 300, 0) end\n"
    "        if _G.__bh3qt_extra then pcall(_G.__bh3qt_extra, self) end\n"
    "      end end\n"
    "      if key == 'SetOWEndlessLevelScoreMode' then return function(self, ...)\n"
    "        local fn = _G.__bh3qt_boss_raw and _G.__bh3qt_boss_raw(key)\n"
    "        if fn == nil then return end\n"
    "        if not _G.__bh3qt_src_ok(3) then return fn(self, ...) end\n"
    "        local ok = pcall(fn, self, ...)\n"
    "        if not ok then pcall(fn, self, true, false, 'OWEndless_ExtraScoreText', true) end\n"
    "      end end\n"
    "      if key == 'QTEndlessUpdateBattle' and _G.__bh3qt_upd ~= nil then\n"
    "        if not _G.__bh3qt_src_ok or _G.__bh3qt_src_ok(3) then return _G.__bh3qt_upd end\n"
    "      end\n"
    "      if type(origix) == 'function' then return origix(tbl, key) end\n"
    "      if type(origix) == 'table' then return origix[key] end\n"
    "    end)\n"
    "  end\n"
    "end\n"
    "_G.__bh3qt_extra = function(self)\n"
    "  local raw = _G.__bh3qt_boss_raw\n"
    "  if not raw then return end\n"
    "  local setmode = raw('SetOWEndlessLevelScoreMode')\n"
    "  if setmode ~= nil then pcall(setmode, self, true, false, 'OWEndless_ExtraScoreText', true) end\n"
    "  local startxt = raw('StartAutoChangeLevelExtraScoreByTime')\n"
    "  if startxt ~= nil then pcall(startxt, self, 1000, 0, 300) end\n"
    "  _G.__bh3qt_t0 = os.time()\n"
    "end\n"
    "_G.__bh3qt_fixscore = function(self, v)\n"
    "  local raw = _G.__bh3qt_boss_raw\n"
    "  if not raw then return -1 end\n"
    "  local g = raw('GetLevelScore')\n"
    "  local s = raw('SetLevelScore')\n"
    "  if g == nil or s == nil then return -1 end\n"
    "  local ok, cur = pcall(g, self)\n"
    "  cur = ok and tonumber(cur) or 0\n"
    "  if cur > 0 then return cur end\n"
    "  cur = tonumber(v) or 0\n"
    "  if cur > 0 then pcall(s, self, cur) end\n"
    "  return cur\n"
    "end\n"
    "_G.__bh3qt_upd = function(self, bi, prog, ex, bl, rs, wt)\n"
    "  local e = tonumber(ex) or 0\n"
    "  local raw = _G.__bh3qt_boss_raw\n"
    "  if e <= 0 and _G.__bh3qt_t0 ~= nil then\n"
    "    local g = raw and raw('GetLevelExtraScore')\n"
    "    if g ~= nil then\n"
    "      local ok, v = pcall(g, self)\n"
    "      v = ok and tonumber(v) or 0\n"
    "      if v > 0 then e = v end\n"
    "    end\n"
    "  end\n"
    "  if e <= 0 and _G.__bh3qt_t0 ~= nil then\n"
    "    local el = os.time() - _G.__bh3qt_t0\n"
    "    local v = math.floor(1000 * (1 - el / 300))\n"
    "    if v > 0 then e = v end\n"
    "  end\n"
    "  local fn = raw and raw('QTEndlessUpdateBattle')\n"
    "  if fn ~= nil then\n"
    "    local r = fn(self, bi, prog, e, bl, rs, wt)\n"
    "    if _G.__bh3qt_fixscore then pcall(_G.__bh3qt_fixscore, self, e) end\n"
    "    return r\n"
    "  end\n"
    "end\n"
    "if _G.__bh3qt_rst == nil then\n"
    "  _G.__bh3qt_rst = 1\n"
    "  local raw = _G.__bh3qt_boss_raw\n"
    "  if raw then\n"
    "    local sx = raw('SetLevelExtraScore')\n"
    "    if sx ~= nil then pcall(sx, ld, 0) end\n"
    "    local sg = raw('SetLevelScore')\n"
    "    if sg ~= nil then pcall(sg, ld, 0) end\n"
    "  end\n"
    "end\n"
    "return 'ok'\n";

static int lua_qtfix_resolve(HMODULE u)
{
    p_lua_sethook = (lua_sethook_t)(void *)GetProcAddress(u, "lua_sethook");
    p_lua_loadstr = (lua_loadstr_t)(void *)GetProcAddress(u, "luaL_loadstring");
    p_lua_pcall = (lua_pcall_t)(void *)GetProcAddress(u, "lua_pcall");
    p_lua_gettop = (lua_gettop_t)(void *)GetProcAddress(u, "lua_gettop");
    p_lua_settop = (lua_settop_t)(void *)GetProcAddress(u, "lua_settop");
    p_lua_tolstring = (lua_tolstring_t)(void *)GetProcAddress(u, "lua_tolstring");
    if (!p_lua_sethook || !p_lua_loadstr || !p_lua_pcall || !p_lua_gettop ||
        !p_lua_settop || !p_lua_tolstring) {
        lg("[luaqt] ulua 导出缺失 sethook=%p loadstring=%p pcall=%p gettop=%p settop=%p tolstring=%p",
           p_lua_sethook, p_lua_loadstr, p_lua_pcall, p_lua_gettop, p_lua_settop, p_lua_tolstring);
        return 0;
    }
    return 1;
}

static int lua_gettop_hook(void *L)
{
    LONG64 cur = (LONG64)(ULONG_PTR)L;
    if (g_lua_state != cur) g_lua_state = cur;
    if (g_lua_gettop_tramp)
        return ((int (*)(void *))g_lua_gettop_tramp)(L);
    return 0;
}

/* 主线程 VM 指令计数回调：在这里跑 lua，避免跨线程写 lua_State */
static void qt_vm_hook(void *L, void *ar)
{
    (void)ar;
    if (!g_cfg_lua_qtfix || !L) return;
    if (!g_qt_first_hook) {
        g_qt_first_hook = 1;
        lg("[luaqt] 主线程回调已触发 L=%p count=%d", L, QTP_HOOK_COUNT);
    }
    DWORD now = GetTickCount();
    if ((DWORD)(now - g_qt_last) < QTP_GAP_MS) return;
    g_qt_last = now;
    if (InterlockedCompareExchange(&g_qt_busy, 1, 0) != 0) return;

    int top = p_lua_gettop(L);
    int rc = p_lua_loadstr(L, LUA_QTFIX_CHUNK);
    const char *res = NULL;
    if (rc == 0) {
        rc = p_lua_pcall(L, 0, 1, 0);
        if (rc == 0) {
            res = p_lua_tolstring(L, -1, NULL);
            if (res && (strcmp(res, "ok") == 0 || strcmp(res, "already") == 0)) {
                g_qt_cur_L = (LONG64)(ULONG_PTR)L;
                LONG n = InterlockedIncrement(&g_qt_tries);
                if (n == 1 || (n % 20) == 0)
                    lg("[luaqt] ChangeHardLevel/LevelDesign 包装 %s state=%p (第 %ld 次)", res, L, n);
            } else if (res && strcmp(res, "nordy") == 0) {
                if (g_qt_nordy_L != (LONG64)(ULONG_PTR)L) {
                    g_qt_nordy_L = (LONG64)(ULONG_PTR)L;
                    lg("[luaqt] state=%p 非量子场景(QuantumEndlessPlugin=nil)，暂不劫持", L);
                }
            }
        } else {
            const char *err = p_lua_tolstring(L, -1, NULL);
            lg("[luaqt] 注入失败 state=%p rc=%d err=%s", L, rc, err ? err : "?");
        }
    } else {
        const char *err = p_lua_tolstring(L, -1, NULL);
        lg("[luaqt] loadstring 失败 state=%p rc=%d err=%s", L, rc, err ? err : "?");
    }
    p_lua_settop(L, top);
    InterlockedExchange(&g_qt_busy, 0);
}

static DWORD WINAPI lua_qtfix_watch(LPVOID param)
{
    (void)param;
    DWORD armed = 0, armed_at = 0;
    LONG64 armed_L = 0;
    int warned = 0;
    for (;;) {
        Sleep(200);
        if (!g_cfg_lua_qtfix) continue;
        HMODULE u = GetModuleHandleA("ulua.dll");
        if (!u) continue;
        if (!g_lua_resolved) {
            if (!lua_qtfix_resolve(u)) continue;
            g_lua_resolved = 1;
            lg("[luaqt] ulua=%p 导出就绪 sethook=%p loadstring=%p pcall=%p", u,
               (void *)p_lua_sethook, (void *)p_lua_loadstr, (void *)p_lua_pcall);
        }
        if (g_lua_hook_installed == 0) {
            static const BYTE prolog[13] = {
                0x48, 0x8b, 0x41, 0x10, 0x48, 0x2b, 0x41, 0x18, 0x48, 0xc1, 0xf8, 0x04, 0xc3
            };
            BYTE *site = (BYTE *)GetProcAddress(u, "lua_gettop");
            if (direct_hook_site(site, prolog, 13, (void *)lua_gettop_hook,
                                 &g_lua_gettop_tramp, "[luaqt]"))
                g_lua_hook_installed = 1;
            else
                g_lua_hook_installed = -1;
        }
        if (g_lua_hook_installed != 1) continue;
        LONG64 L = g_lua_state;
        if (!L) continue;
        if (L != g_qt_seen_L) {
            g_qt_seen_L = L;
            g_qt_cur_L = L;
            g_qt_tries = 0;
            g_qt_last = 0;
            armed = 0;
            warned = 0;
            lg("[luaqt] 新 L=%p，挂主线程 hook", (void *)(ULONG_PTR)L);
        }
        DWORD now = GetTickCount();
        if (armed == 0 || (DWORD)(now - armed) >= QTP_REARM_MS) {
            armed = now;
            armed_L = L;
            armed_at = now;
            p_lua_sethook((void *)(ULONG_PTR)L, (void *)qt_vm_hook, LUA_MASKCOUNT, QTP_HOOK_COUNT);
        }
        if (!warned && armed_L == L && g_qt_tries == 0 && (DWORD)(now - armed_at) >= 6000) {
            warned = 1;
            lg("[luaqt] 警告 L=%p 挂 hook 已 6 秒仍无回调", (void *)(ULONG_PTR)L);
        }
    }
    return 0;
}

static int patch_lua_qtfix(void)
{
    if (!g_cfg_lua_qtfix) {
        lg("[luaqt] lua_qtfix=0，跳过");
        return 0;
    }
    HANDLE th = CreateThread(NULL, 0, lua_qtfix_watch, NULL, 0, NULL);
    if (th) CloseHandle(th);
    lg("[luaqt] 已启动 ulua hook 等待线程");
    return 1;
}

/* ================= H 组：圣痕元数据查不到时的回退（登录装备列表不再中断） =================
 * 客户端 StorageModule 处理 GetEquipmentDataRsp 时按 stigmataList 逐条构造 StigmataDataItem：
 *     meta = AGHPKBEKEJN(id)   // RVA 0xD4741B0，查客户端自己的 StigmataData
 *     Create(uid, meta)        // meta==0 时直接 NRE；异常被整个循环外层的 try/catch 吞掉
 * -> 只要列表里出现一条客户端表里没有的圣痕 ID，循环就中断，后面所有圣痕都不进仓库
 *    （8.5 服务端 Resources/ExcelOutput 用的是 9.2 的表，9.2 存档里混有 8.5 客户端不认识的 ID，
 *      被截断在后面的就包括新角色已装备的专属圣痕）。
 * 补丁：AGHPKBEKEJN 尾部 0xD474250 是 `jmp 0xD473D50`（尾调用真正查表函数）。
 *   改成跳 cave：先照原样查一次；rax==0 时用 fallback_id 再查一次再返回。
 *   未知 ID 按 fallback 圣痕构造（图标/名字会显示成那条），循环继续，已知 ID 行为完全不变。
 */
#define R_STIGMA_META_TAIL 0xD474250u
#define R_STIGMA_META_FN   0xD473D50u

static int patch_stigma_meta_fallback(void)
{
    if (!g_cfg_stigma_fallback) {
        lg("[stigma] meta_fallback=0，跳过");
        return 0;
    }
    static const BYTE orig[5] = { 0xE9, 0xFB, 0xFA, 0xFF, 0xFF };
    BYTE *site = g_base + R_STIGMA_META_TAIL;
    if (memcmp(site, orig, sizeof(orig)) != 0) {
        lg("[stigma] 站点字节不符: %02X %02X %02X %02X %02X，跳过",
           site[0], site[1], site[2], site[3], site[4]);
        return 0;
    }
    BYTE *tgt = site + 5 + *(INT32 *)(site + 1);
    if (tgt != g_base + R_STIGMA_META_FN) {
        lg("[stigma] 尾调用目标不符: RVA %llX，跳过", (u64)(tgt - g_base));
        return 0;
    }
    BYTE *cave = (BYTE *)alloc_near(site, 64);
    if (!cave) { lg("[stigma] cave alloc 失败"); return 0; }
    /* cave:
     *   48 83 EC 08        sub  rsp, 8          ; 此处 rsp≡8(mod16)，call 前对齐到 0
     *   E8 rel32           call 0xD473D50       ; 原查表
     *   48 85 C0           test rax, rax
     *   75 0A              jnz  -> +8 (add rsp,8; ret)
     *   B9 imm32           mov  ecx, fallback_id
     *   E8 rel32           call 0xD473D50       ; 回退查表
     *   48 83 C4 08        add  rsp, 8
     *   C3                 ret
     */
    int i = 0;
    cave[i++] = 0x48; cave[i++] = 0x83; cave[i++] = 0xEC; cave[i++] = 0x08;
    cave[i++] = 0xE8;
    *(INT32 *)(cave + i) = (INT32)((g_base + R_STIGMA_META_FN) - (cave + i + 4));
    i += 4;
    cave[i++] = 0x48; cave[i++] = 0x85; cave[i++] = 0xC0;
    cave[i++] = 0x75; cave[i++] = 0x0A;
    cave[i++] = 0xB9;
    *(u32 *)(cave + i) = g_cfg_stigma_fallback_id;
    i += 4;
    cave[i++] = 0xE8;
    *(INT32 *)(cave + i) = (INT32)((g_base + R_STIGMA_META_FN) - (cave + i + 4));
    i += 4;
    cave[i++] = 0x48; cave[i++] = 0x83; cave[i++] = 0xC4; cave[i++] = 0x08;
    cave[i++] = 0xC3;
    (void)i;

    DWORD old;
    if (!VirtualProtect(site, 5, PAGE_EXECUTE_READWRITE, &old)) {
        lg("[stigma] VirtualProtect 失败");
        return 0;
    }
    site[0] = 0xE9;
    *(INT32 *)(site + 1) = (INT32)(cave - (site + 5));
    VirtualProtect(site, 5, old, &old);
    FlushInstructionCache(GetCurrentProcess(), site, 5);
    FlushInstructionCache(GetCurrentProcess(), cave, i);
    lg("[stigma] 圣痕元数据回退 ok site=%X fallback_id=%u cave=%p",
       R_STIGMA_META_TAIL, g_cfg_stigma_fallback_id, (void *)cave);
    return 1;
}

/* ================= I 组：登录阶段主界面 UI 的 NRE 判空兜底 =================
 * 三个登录阶段必现的 NRE（V2->V1 主界面缺组件导致，均为"查节点/组件返回 0 后解引用"）：
 *   1) MainPageContext.ShowMainPageChatBoard(isShow,isInit)  RVA 0x8E44050
 *      内 0x8E44284 jz -> 抛 NRE 桩 0x8E4448A（聊天板节点查不到）。
 *      该函数内所有判空抛桩(61 个 call 0x333450)统一改道到 cave -> 函数统一收尾 0x8E4503A。
 *   2) MainPageContext.<RedDotCoroutine>d__131.MoveNext  RVA 0x8E64650
 *      内 0x8E6476A jz -> 抛 NRE 桩 0x8E64F78（组件创建返回 0）。
 *      该函数内所有判空抛桩(25 个)统一改道到 cave -> xor eax,eax + 收尾 0x8E64E90（协程正常结束）。
 *   3) FOIILEGBDJJ.OnGetWeeklyReportRsp  RVA 0x3B88950
 *      内 0x3B88A29 / 0x3B88A55 jz -> 抛 NRE 桩 0x3B88A72 / 0x3B88A77（模块/弹窗对象为空）。
 *      这两个桩改道到 cave：add rsp,28h; pop rdi; pop rsi; ret（直接返回）。
 * 共同点：函数都是 void/协程，直接跳到原收尾返回等价于"跳过做不了的部分"，不再抛异常。
 */
#define R_THROW_STUB 0x333450u
#define R_CHAT_BEGIN 0x8E44050u
#define R_CHAT_END   0x8E45212u
#define R_CHAT_EXIT  0x8E4503Au
#define R_REDDOT_BEGIN 0x8E64650u
#define R_REDDOT_END   0x8E64FD8u
#define R_REDDOT_EXIT  0x8E64E90u
#define R_WEEKLY_BEGIN 0x3B88950u
#define R_WEEKLY_END   0x3B88A7Du

static int nre_patch_stub(DWORD rva, BYTE *cave)
{
    BYTE *p = g_base + rva;
    if (p[0] != 0xE8) return 0;
    if (p + 5 + *(INT32 *)(p + 1) != g_base + R_THROW_STUB) return 0;
    DWORD old;
    if (!VirtualProtect(p, 5, PAGE_EXECUTE_READWRITE, &old)) return 0;
    p[0] = 0xE9;
    *(INT32 *)(p + 1) = (INT32)(cave - (p + 5));
    VirtualProtect(p, 5, old, &old);
    FlushInstructionCache(GetCurrentProcess(), p, 5);
    return 1;
}

static int nre_patch_range(DWORD begin, DWORD end, BYTE *cave)
{
    int n = 0;
    BYTE *p = g_base + begin, *e = g_base + end;
    while (p + 5 <= e) {
        if (p[0] == 0xE8 && p + 5 + *(INT32 *)(p + 1) == g_base + R_THROW_STUB) {
            if (nre_patch_stub((DWORD)(p - g_base), cave)) { n++; p += 5; continue; }
        }
        p++;
    }
    return n;
}

static int patch_nre_login_ui(void)
{
    if (!g_cfg_nre_login_ui) {
        lg("[nre] login_ui=0，跳过");
        return 0;
    }
    int ok = 0;

    /* 1) ShowMainPageChatBoard：所有判空桩 -> cave: jmp 统一收尾 */
    {
        static const BYTE pro_chat[10] = { 0x41,0x57,0x41,0x56,0x41,0x55,0x41,0x54,0x56,0x57 };
        BYTE *site = g_base + R_CHAT_BEGIN;
        if (memcmp(site, pro_chat, sizeof(pro_chat)) != 0) {
            lg("[nre] chat 序言不符，跳过");
        } else {
            BYTE *cave = (BYTE *)alloc_near(g_base + R_CHAT_END, 32);
            if (!cave) { lg("[nre] chat cave alloc 失败"); }
            else {
                int i = 0;
                cave[i++] = 0xE9;
                *(INT32 *)(cave + i) = (INT32)((g_base + R_CHAT_EXIT) - (cave + i + 4));
                i += 4;
                FlushInstructionCache(GetCurrentProcess(), cave, i);
                int n = nre_patch_range(R_CHAT_BEGIN, R_CHAT_END, cave);
                lg("[nre] ShowMainPageChatBoard 判空桩改道 %d 个 -> 收尾 %X", n, R_CHAT_EXIT);
                ok += (n > 0);
            }
        }
    }

    /* 2) RedDotCoroutine：所有判空桩 -> cave: xor eax,eax; jmp 收尾(返回 false) */
    {
        static const BYTE pro_reddot[10] = { 0x56,0x57,0x53,0x48,0x83,0xEC,0x30,0x48,0x89,0xCF };
        BYTE *site = g_base + R_REDDOT_BEGIN;
        if (memcmp(site, pro_reddot, sizeof(pro_reddot)) != 0) {
            lg("[nre] reddot 序言不符，跳过");
        } else {
            BYTE *cave = (BYTE *)alloc_near(g_base + R_REDDOT_END, 32);
            if (!cave) { lg("[nre] reddot cave alloc 失败"); }
            else {
                int i = 0;
                cave[i++] = 0x31; cave[i++] = 0xC0;               /* xor eax, eax */
                cave[i++] = 0xE9;                                   /* jmp 0x8E64E90 */
                *(INT32 *)(cave + i) = (INT32)((g_base + R_REDDOT_EXIT) - (cave + i + 4));
                i += 4;
                FlushInstructionCache(GetCurrentProcess(), cave, i);
                int n = nre_patch_range(R_REDDOT_BEGIN, R_REDDOT_END, cave);
                lg("[nre] RedDotCoroutine 判空桩改道 %d 个 -> 收尾 %X", n, R_REDDOT_EXIT);
                ok += (n > 0);
            }
        }
    }

    /* 3) OnGetWeeklyReportRsp：函数内全部判空桩 -> cave: add rsp,28h; pop rdi; pop rsi; ret */
    {
        BYTE *site = g_base + R_WEEKLY_BEGIN;
        static const BYTE pro_weekly[8] = { 0x56,0x57,0x48,0x83,0xEC,0x28,0x48,0x89 };
        if (memcmp(site, pro_weekly, sizeof(pro_weekly)) != 0) {
            lg("[nre] weekly 序言不符，跳过");
        } else {
            BYTE *cave = (BYTE *)alloc_near(site, 32);
            if (!cave) { lg("[nre] weekly cave alloc 失败"); }
            else {
                int i = 0;
                cave[i++] = 0x48; cave[i++] = 0x83; cave[i++] = 0xC4; cave[i++] = 0x28;
                cave[i++] = 0x5F; cave[i++] = 0x5E; cave[i++] = 0xC3;
                FlushInstructionCache(GetCurrentProcess(), cave, i);
                int n = nre_patch_range(R_WEEKLY_BEGIN, R_WEEKLY_END, cave);
                lg("[nre] OnGetWeeklyReportRsp 判空桩改道 %d 个 -> 直接返回", n);
                ok += (n > 0);
            }
        }
    }
    return ok;
}

/* ================= J 组：卡片图片重载（参考 7.0 [cover]/[titleimg]） =================
 * 8.5 的卡片（MonoWorldMapEntryContainerBase 及其子类）所有设图都汇到：
 *   MonoWorldMapEntryContainerBase.SetImageAsync(container, image, pathString)  RVA 0x8B0B9D0
 * 7.0 是挂“按列取字符串的 getter”（FNBHMJNJAOC / 0xA52620），8.5 没有这种独立 getter
 * （统一走 OKCGDKMAMFO(rowCache, col, tag)），所以改挂 SetImageAsync：
 *   - 入口判 [container+0x18] == entry_id（和 [card] 补丁同一判据），
 *     且 image 参数 == [container+image_off]（ini 指定槽位，0 表示不限制）时，
 *     把 path 换成自建 Il2CppString（klass/monitor 拷自原串，正文换成 ini 的 path）。
 *   - [cardimg] log=1 会把每次调用（eid / image 指针 / 命中的 container 字段偏移 / 原路径）写进日志，
 *     用于确定封面、标题图各是哪个 image_off。
 */
#define R_SETIMAGE 0x8B0B9D0u
static const BYTE PRO_SETIMAGE[18] = {
    0x41,0x56,0x56,0x57,0x53,0x48,0x83,0xEC,0x28,
    0x4C,0x89,0xC6,0x48,0x89,0xD3,0x48,0x89,0xCF
};
static void *g_tramp_setimage;

static void *cardimg_make_str_hdr(BYTE *buf, const WCHAR *w, int n)
{
    if (!g_str_hdr[0] || n <= 0) return NULL;
    *(u64 *)buf = g_str_hdr[0];
    *(u64 *)(buf + 8) = g_str_hdr[1];
    *(int *)(buf + 16) = n;
    memcpy(buf + 20, w, (size_t)n * 2);
    *(WCHAR *)(buf + 20 + n * 2) = 0;
    return buf;
}

static void *cardimg_make_str(BYTE *buf, void *orig, const WCHAR *w, int n)
{
    if (!orig || n <= 0) return orig;
    *(u64 *)buf = *(u64 *)orig;                       /* klass */
    *(u64 *)(buf + 8) = *(u64 *)((char *)orig + 8);   /* monitor */
    *(int *)(buf + 16) = n;
    memcpy(buf + 20, w, (size_t)n * 2);
    *(WCHAR *)(buf + 20 + n * 2) = 0;
    return buf;
}

static void __fastcall h_setimage(void *self, void *img, void *path)
{
    void *newpath = path;
    int eid = self ? *(int *)((char *)self + 0x18) : -1;
    if (!g_str_hdr[0] && path) { g_str_hdr[0] = *(u64 *)path; g_str_hdr[1] = *(u64 *)((char *)path + 8); }
    if (g_cfg_cardimg_log && path && g_cardimg_log_count < 300) {
        int len = *(int *)((char *)path + 0x10);
        char sbuf[128];
        if (len < 0) len = 0;
        if (len > 100) len = 100;
        for (int i = 0; i < len; i++) {
            unsigned short c = *(unsigned short *)((char *)path + 0x14 + i * 2);
            sbuf[i] = (c > 0 && c < 128) ? (char)c : '?';
        }
        sbuf[len] = 0;
        int off = -1;
        if (self && img) {
            for (int o = 0; o < 0x200; o += 8) {
                if (*(void **)((char *)self + o) == img) { off = o; break; }
            }
        }
        g_cardimg_log_count++;
        lg("[cardimg] eid=%d img=%p off=%X len=%d path=%s", eid, img, off, len, sbuf);
    }
    if (self && path) {
        if (g_cfg_cover_en && eid == g_cfg_cover_eid &&
            (g_cfg_cover_off == 0 || img == *(void **)((char *)self + g_cfg_cover_off))) {
            newpath = cardimg_make_str(g_cover_buf, path, g_cover_w, g_cover_wlen);
            if (g_cover_hits++ < 5) lg("[cover] 命中替换 eid=%d img=%p", eid, img);
        } else if (g_cfg_timg_en && eid == g_cfg_timg_eid &&
                   (g_cfg_timg_off == 0 || img == *(void **)((char *)self + g_cfg_timg_off))) {
            newpath = cardimg_make_str(g_timg_buf, path, g_timg_w, g_timg_wlen);
            if (g_timg_hits++ < 5) lg("[titleimg] 命中替换 eid=%d img=%p", eid, img);
        }
    }
    ((void (__fastcall *)(void *, void *, void *))g_tramp_setimage)(self, img, newpath);
}

/* ---- 标题图注入：GetEntryDesc（0x8B0B6C0，取第 3 列 -> 设 [self+0x48]）----
 * 目标卡 EntryTitleImgPath 为空时原函数直接 return、不会调 SetImageAsync，
 * 所以只在 SetImageAsync 处换路径不够；这里在 GetEntryDesc 入口直接
 * 用自建字符串调原 SetImageAsync 把标题图设上，然后跳过原函数。
 */
#define R_GETDESC 0x8B0B6C0u
static const BYTE PRO_GETDESC[10] = { 0x56,0x57,0x53,0x48,0x83,0xEC,0x20,0x48,0x89,0xCE };
static void *g_tramp_getdesc;

static void __fastcall h_getdesc(void *self)
{
    patch_card_image();
    if (self && g_cfg_timg_en) {
        int eid = *(int *)((char *)self + 0x18);
        if (eid == g_cfg_timg_eid) {
            int off = g_cfg_timg_off ? g_cfg_timg_off : 0x48;
            void *img = *(void **)((char *)self + off);
            void *s = cardimg_make_str_hdr(g_timg_buf, g_timg_w, g_timg_wlen);
            if (img && s && g_tramp_setimage) {
                ((void (__fastcall *)(void *, void *, void *))g_tramp_setimage)(self, img, s);
                if (g_timg_hits++ < 5) lg("[titleimg] 命中替换(注入) eid=%d img=%p off=%X", eid, img, off);
                return;
            }
            if (g_timg_hits < 5) {
                g_timg_hits++;
                lg("[titleimg] 目标卡未能注入: img=%p strhdr=%p tramp=%p", img, (void *)g_str_hdr[0], g_tramp_setimage);
            }
        }
    }
    if (g_tramp_getdesc) ((void (__fastcall *)(void *))g_tramp_getdesc)(self);
}

static int patch_card_image(void)
{
    if (g_cardimg_installed) return 1;
    BYTE *site = g_base + R_SETIMAGE;
    if (site[0] == 0xFF && site[1] == 0x25) { g_cardimg_installed = 1; return 1; }
    if (memcmp(site, PRO_SETIMAGE, sizeof(PRO_SETIMAGE)) != 0) {
        lg("[cardimg] SetImageAsync 序言不符，跳过");
        return 0;
    }
    if (!direct_hook(R_SETIMAGE, PRO_SETIMAGE, sizeof(PRO_SETIMAGE),
                     (void *)h_setimage, &g_tramp_setimage, "SetImageAsync"))
        return 0;
    if (memcmp(g_base + R_GETDESC, PRO_GETDESC, sizeof(PRO_GETDESC)) == 0)
        direct_hook(R_GETDESC, PRO_GETDESC, sizeof(PRO_GETDESC),
                    (void *)h_getdesc, &g_tramp_getdesc, "GetEntryDesc");
    else
        lg("[cardimg] GetEntryDesc 序言不符，标题图注入不可用");
    g_cardimg_installed = 1;
    lg("[cardimg] SetImageAsync hook ok（打开地图页懒安装）log=%d cover[en=%d eid=%d off=%X] titleimg[en=%d eid=%d off=%X]",
       g_cfg_cardimg_log, g_cfg_cover_en, g_cfg_cover_eid, g_cfg_cover_off,
       g_cfg_timg_en, g_cfg_timg_eid, g_cfg_timg_off);
    return 1;
}

/* ================= K 组：新版通用按钮音 -> 旧版 UI_Click =================
 * 新版 UI 控件点击时经 AkSoundEngine.PostEvent(string eventName, ...)（PostEvent_246，
 * RVA 0x105CDB70，5 参）投递 "PJMS_UI_Button_Click"；旧版通用按钮音是 "UI_Click"。
 * hook 入口：若事件名为 PJMS_UI_Button_Click，则换成自建 Il2CppString "UI_Click" 再转原函数。
 * 配置：[sound] btn_old=1
 */
#define R_POSTEVENT_STR 0x105CDB70u
static const BYTE PRO_POSTEVENT_STR[14] = {
    0x41,0x57,0x41,0x56,0x56,0x57,0x53,0x48,0x83,0xEC,0x60,0x4C,0x89,0xCB
};
static void *g_tramp_postevent;
static __attribute__((aligned(8))) BYTE g_btnold_str[64];
static int g_btnold_hdr_ok = 0;
static int g_btnold_hits = 0;

static int il2str_is(void *s, const char *ascii)
{
    if (!s) return 0;
    int len = *(int *)((char *)s + 0x10);
    int n = lstrlenA(ascii);
    if (len != n) return 0;
    const unsigned short *w = (const unsigned short *)((char *)s + 0x14);
    for (int i = 0; i < n; ++i)
        if (w[i] != (unsigned char)ascii[i]) return 0;
    return 1;
}

static void *btnold_make_ui_click(void *orig)
{
    static const char *nm = "UI_Click";
    int n = 8;
    if (!orig) return NULL;
    if (!g_btnold_hdr_ok) {
        *(u64 *)g_btnold_str = *(u64 *)orig;                       /* klass */
        *(u64 *)(g_btnold_str + 8) = *(u64 *)((char *)orig + 8);   /* monitor */
        g_btnold_hdr_ok = 1;
    }
    *(int *)(g_btnold_str + 16) = n;
    unsigned short *w = (unsigned short *)(g_btnold_str + 20);
    for (int i = 0; i < n; ++i) w[i] = (unsigned char)nm[i];
    w[n] = 0;
    return g_btnold_str;
}

static int __fastcall h_postevent(void *name, void *go, u32 flags, void *cb, void *cookie)
{
    void *newname = name;
    if (g_cfg_btn_old && name && il2str_is(name, "PJMS_UI_Button_Click")) {
        void *s = btnold_make_ui_click(name);
        if (s) newname = s;
        if (g_btnold_hits++ < 5)
            lg("[btnsound] PostEvent 事件名替换 PJMS_UI_Button_Click -> UI_Click");
    }
    return ((int (__fastcall *)(void *, void *, u32, void *, void *))g_tramp_postevent)
        (newname, go, flags, cb, cookie);
}

static int patch_btn_sound(void)
{
    if (!g_cfg_btn_old) { lg("[btnsound] btn_old=0，跳过"); return 0; }
    return direct_hook(R_POSTEVENT_STR, PRO_POSTEVENT_STR, sizeof(PRO_POSTEVENT_STR),
                       (void *)h_postevent, &g_tramp_postevent, "PostEvent(string)");
}

/* ================= L 组：旧角色页选中时加载角色 MainMenu 语音 bank =================
 * 旧页点击角色卡会正确 PostEvent(UISelectVoice)，但该事件所在 bank
 * （BK_<角色>_MainMenu，AvatarData 字段 (3,149)）从未被加载（LoadAvatarOverViewUISoundBank
 * 被删成 1 字节 ret），只有常驻 BK_MAINMENU 里的初始角色事件有声。
 * 这里 hook AvatarOverviewPageContext.OnSelectedAvatarIDChange(0x90532F0)：
 *   拿到 avatarID -> AvatarMetaData ByID(0xD7A40D0) -> (3,149) 字符串 ->
 *   调 AkSoundEngine.LoadBank(string, out uint)（0x105CF0E0，SWIG CSharp_LoadBank__SWIG_0）。
 * 配置：[sound] bank_load=1
 */
#define R_SELCHG       0x90532F0u
#define R_AVATARMETA   0x0D7A40D0u
#define R_METAINIT     0x0D8D6670u
#define R_METAFIELD    0x0D667C30u
#define R_AK_LOADBANK  0x105CF0E0u
static const BYTE PRO_SELCHG[14] = {
    0x41,0x57,0x41,0x56,0x41,0x54,0x56,0x57,0x55,0x53,0x48,0x83,0xEC,0x30
};
static void *g_tramp_selchg;
static int g_bank_log_n = 0;

static void bank_load_for_avatar(u32 avatarID)
{
    void *meta = ((void *(__fastcall *)(u32))(g_base + R_AVATARMETA))(avatarID);
    if (!meta) {
        if (g_bank_log_n++ < 10) lg("[bank] avatar=%u meta=null", avatarID);
        return;
    }
    ((void (__fastcall *)(void *))(g_base + R_METAINIT))(meta);
    void *row = *(void **)((char *)meta + 16);
    if (!row) {
        if (g_bank_log_n++ < 10) lg("[bank] avatar=%u row=null", avatarID);
        return;
    }
    void *s = ((void *(__fastcall *)(void *, u32, u32))(g_base + R_METAFIELD))(row, 3, 149);
    if (!s) {
        if (g_bank_log_n++ < 10) lg("[bank] avatar=%u field=null", avatarID);
        return;
    }
    int len = *(int *)((char *)s + 16);
    if (len <= 0 || len > 64) {
        if (g_bank_log_n++ < 10) lg("[bank] avatar=%u bank empty len=%d", avatarID, len);
        return;
    }
    char nb[80];
    for (int i = 0; i < len; ++i) {
        unsigned short c = *(unsigned short *)((char *)s + 20 + i * 2);
        nb[i] = (c > 0 && c < 128) ? (char)c : '?';
    }
    nb[len] = 0;
    u32 bankId = 0;
    int ret = ((int (__fastcall *)(void *, u32 *))(g_base + R_AK_LOADBANK))(s, &bankId);
    if (g_bank_log_n++ < 20)
        lg("[bank] avatar=%u bank=%s len=%d ret=%d id=%u", avatarID, nb, len, ret, bankId);
}

static u64 __fastcall h_selchg(void *self, u32 avatarID)
{
    if (avatarID) {
        if (g_cfg_av_remember) av_remember_set((int)avatarID);
        if (g_cfg_bank_load) bank_load_for_avatar(avatarID);
    }
    return ((u64 (__fastcall *)(void *, u32))g_tramp_selchg)(self, avatarID);
}

static int patch_bank_load(void)
{
    if (!g_cfg_bank_load && !g_cfg_av_remember) {
        lg("[bank] bank_load=0 且 remember_last=0，跳过");
        return 0;
    }
    return direct_hook(R_SELCHG, PRO_SELCHG, sizeof(PRO_SELCHG),
                       (void *)h_selchg, &g_tramp_selchg, "OnSelectedAvatarIDChange");
}

/* ================= 安装 ================= */

/* ================= M 组：神之键技能行解锁（属性技能 / 意识同步） =================
 * 8.5 的 GrandKeyBuffMetaData 新增了武器同调相关列（get_HomologyLevelList / get_is_auto_unlock），
 * 神之键详情页技能行是否「已解锁」由 UpdateRowData（0x4A42990，参数 (model, row)）计算：
 *   1) model+84 标志
 *   2) model+68 >= row.col2（同调等级要求，col2=11/8）
 *   3) model+80 >= row.col1（超限档位，col1=7/4）
 *   4) 遍历 row.col12（get_is_auto_unlock：武器主ID + 同调等级列表），要求仓库里有对应
 *      主武器的同调等级达标，否则返回 0（锁定）
 * 本机账号仓库里没有神之键武器/同调数据，model+68=0，导致 206 的「意识同步」技能行被判未解锁。
 * 补丁：入口改 mov eax,1 ; ret（B8 01 00 00 00 C3），所有技能行按已解锁返回。
 * 仅影响 UI 锁定遮罩；技能实际生效仍以服务端 GetGrandKeyRsp 的 skill/endTime 为准。
 */
#define R_GK_ROW_UNLOCK 0x4A42990u

static int patch_grandkey_skill_unlock(void)
{
    if (!g_cfg_gk_skill_unlock) {
        lg("[grandkey] skill_unlock=0，跳过");
        return 0;
    }
    static const BYTE orig[16] = {
        0x41,0x57,0x41,0x56,0x41,0x55,0x41,0x54,0x56,0x57,0x55,0x53,0x48,0x83,0xEC,0x28
    };
    BYTE *site = g_base + R_GK_ROW_UNLOCK;
    if (memcmp(site, orig, sizeof(orig)) != 0) {
        lg("[grandkey] UpdateRowData 站点字节不符: %02X %02X %02X %02X，跳过",
           site[0], site[1], site[2], site[3]);
        return 0;
    }
    DWORD old;
    if (!VirtualProtect(site, 6, PAGE_EXECUTE_READWRITE, &old)) {
        lg("[grandkey] VirtualProtect 失败");
        return 0;
    }
    site[0] = 0xB8; site[1] = 0x01; site[2] = 0x00; site[3] = 0x00; site[4] = 0x00; site[5] = 0xC3;
    VirtualProtect(site, 6, old, &old);
    FlushInstructionCache(GetCurrentProcess(), site, 6);
    lg("[grandkey] 技能行解锁 ok site=%X", R_GK_ROW_UNLOCK);
    return 1;
}

/* ================= HUD1：迪拉克/量子深渊流血等级图标挂点路径兼容 =================
 * 8.5 关卡内 HUD prefab 新增 Root 层：
 *   实际 LocalAvatarStatus/Root/HP/EndlessBleedingBar（另有兄弟节点 QTEndlessBleedingBar）
 * 旧代码 ShowEndlessBlendingView(0x66E7950) 仍用旧字面量 LocalAvatarStatus/HP/EndlessBleedingBar
 * 找父节点 -> ABHOEFOPGHJ 查找落空返回 0 -> SetParent(null) 不报错，控件挂到空父节点脱离
 * InLevelCanvas 不渲染（流血逻辑本身在跑：MonoInLevelEndlessBlending +0x30=等级 +0x34=ratio）。
 * 做法：只改 ShowEndlessBlendingView 内两处 7 字节 RIP 相对加载
 *   0x66E7A7E 48 8B 15 B3 48 99 FB  (mov rdx, cs:qword_18207C338)
 *   0x66E7BFD 48 8B 15 34 47 99 FB
 * 替换为 E8 rel32 90 90（call cave; nop; nop），cave 调 hud_eb_new_path 返回自建
 * Il2CppString "LocalAvatarStatus/Root/HP/EndlessBleedingBar" 并 mov rdx,rax 回原流程；
 * 其它函数、字面量槽、prefab 均不动；hud_eb_new_path 取不到 String klass 时回退原指针（退化现状）。
 */
#define R_HUD_EB_SITE1     0x66E7A7Eu
#define R_HUD_EB_SITE2     0x66E7BFDu
#define R_HUD_EB_PATH_SLOT 0x207C338u   /* 旧字面量 LocalAvatarStatus/HP/EndlessBleedingBar 槽 */
#define R_HUD_STR_TALK     0x203E708u   /* fallback: "Talk/Talk2Line" 字面量槽 */
#define R_HUD_STR_TEAM     0x202C850u   /* fallback: "TeamBriefPanel" 字面量槽 */

static unsigned char g_hud_eb_path_buf[160] __attribute__((aligned(8)));
static volatile LONG g_hud_eb_path_ready;
static const char HUD_EB_NEW_PATH[] = "LocalAvatarStatus/Root/HP/EndlessBleedingBar";

static void *hud_eb_new_path(void)
{
    void *klass = NULL, *orig, *lit;
    if (g_hud_eb_path_ready) return (void *)g_hud_eb_path_buf;
    orig = *(void **)(g_base + R_HUD_EB_PATH_SLOT);
    if (orig && (u64)(ULONG_PTR)orig > 0x10000ULL) klass = *(void **)orig;
    if (!klass) {
        lit = *(void **)(g_base + R_HUD_STR_TALK);
        if (lit && (u64)(ULONG_PTR)lit > 0x10000ULL) klass = *(void **)lit;
    }
    if (!klass) {
        lit = *(void **)(g_base + R_HUD_STR_TEAM);
        if (lit && (u64)(ULONG_PTR)lit > 0x10000ULL) klass = *(void **)lit;
    }
    if (!klass) return orig;   /* 取不到 System.String klass：保持旧路径，不改变现状 */
    int n = lstrlenA(HUD_EB_NEW_PATH);
    if (n <= 0 || 0x18 + (n + 1) * 2 > (int)sizeof(g_hud_eb_path_buf)) return orig;
    memset(g_hud_eb_path_buf, 0, sizeof(g_hud_eb_path_buf));
    *(void **)g_hud_eb_path_buf = klass;
    *(int *)(g_hud_eb_path_buf + 0x10) = n;
    unsigned short *w = (unsigned short *)(g_hud_eb_path_buf + 0x14);
    for (int i = 0; i < n; ++i) w[i] = (unsigned char)HUD_EB_NEW_PATH[i];
    w[n] = 0;
    InterlockedExchange(&g_hud_eb_path_ready, 1);
    lg("[hud] 流血路径字符串就绪: %s (%d 字符)", HUD_EB_NEW_PATH, n);
    return (void *)g_hud_eb_path_buf;
}

static int hud_eb_patch_site(DWORD rva, const BYTE *expect, const char *tag)
{
    BYTE *site = g_base + rva;
    if (memcmp(site, expect, 7) != 0) {
        lg("[hud] %s 字节不匹配，跳过 rva=%X", tag, rva);
        return 0;
    }
    BYTE *blk = (BYTE *)alloc_near(site, 64);
    if (!blk) { lg("[hud] %s alloc 失败", tag); return 0; }
    /* cave: sub rsp,8; call qword ptr [rip+8]; add rsp,8; mov rdx,rax; ret; dq hud_eb_new_path
     * sub rsp,8 保证 helper 入口 RSP 16 字节对齐（site 处 RSP 已对齐，call cave 后为 8 mod16） */
    static const BYTE hdr[10] = { 0x48,0x83,0xEC,0x08, 0xFF,0x15,0x08,0x00,0x00,0x00 };
    memcpy(blk, hdr, 10);
    BYTE *p = blk + 10;
    *p++ = 0x48; *p++ = 0x83; *p++ = 0xC4; *p++ = 0x08;   /* add rsp,8 */
    *p++ = 0x48; *p++ = 0x89; *p++ = 0xC2;                  /* mov rdx,rax */
    *p++ = 0xC3;                                            /* ret */
    *(void **)p = (void *)hud_eb_new_path;                  /* blk+18，call [rip+8] 指向此处 */
    BYTE patch[7];
    patch[0] = 0xE8;
    *(INT32 *)(patch + 1) = (INT32)(blk - (site + 5));
    patch[5] = 0x90; patch[6] = 0x90;
    DWORD old;
    if (!VirtualProtect(site, 7, PAGE_EXECUTE_READWRITE, &old)) {
        lg("[hud] %s VirtualProtect 失败", tag);
        return 0;
    }
    memcpy(site, patch, 7);
    VirtualProtect(site, 7, old, &old);
    FlushInstructionCache(GetCurrentProcess(), site, 7);
    lg("[hud] %s ok site=%p cave=%p helper=%p", tag, site, blk, (void *)hud_eb_new_path);
    return 1;
}

static int patch_hud_bleeding_path(void)
{
    static const BYTE S1[7] = { 0x48,0x8B,0x15,0xB3,0x48,0x99,0xFB };
    static const BYTE S2[7] = { 0x48,0x8B,0x15,0x34,0x47,0x99,0xFB };
    int ok = 0;
    if (!g_base) return 0;
    ok += hud_eb_patch_site(R_HUD_EB_SITE1, S1, "EndlessBleeding.parent1");
    ok += hud_eb_patch_site(R_HUD_EB_SITE2, S2, "EndlessBleeding.parent2");
    return ok;
}

static void install(void)
{
    HMODULE h = NULL;
    for (int i = 0; i < 600; ++i) {
        h = GetModuleHandleA("UserAssembly.dll");
        if (h) break;
        Sleep(100);
    }
    if (!h) { lg("UserAssembly.dll not found"); return; }
    g_base = (BYTE *)h;
    lg("UserAssembly=%p  (bh3patch 综合补丁)", (void *)h);
    load_cfg();

    /* --- A 组：V2 -> V1 --- */
    int a_ok = 0;
    if (g_cfg_v2v1) {
        a_ok += hook_a0();
        a_ok += page_hook(0x2EAA350u, P_A1, 7, 0, "A1");
        a_ok += page_hook(0x2E5D410u, P_A2, 7, 1, "A2");
        a_ok += page_hook(0x8E3FCC0u, P_A3, 7, 2, "A3");
        a_ok += page_hook(0x783C330u, P_A4, 6, 3, "A4");
        a_ok += page_hook(0x5445130u, P_A5, 5, 4, "A5");
        a_ok += page_hook(0x87A0300u, P_A6, 6, 5, "A6");
        a_ok += page_hook(0x5916FD0u, P_A7, 6, 6, "A7");
        lg("A 组：A0~A7 hook %d/8 成功", a_ok);
    } else {
        lg("A 组：v2_to_v1=0，跳过");
    }
    int b_ok = 0;
    if (g_cfg_v2btn) b_ok = patch_buttons();
    else lg("B 组：v2_buttons=0，跳过");
    int c_ok = patch_anim();

    /* --- B 组：旧版页面重建 --- */
    int map_ok = 0, av_ok = 0;
    if (g_cfg_mapbtn)
        map_ok = direct_hook(R_MAPBTN, P_MAPBTN, LEN_MAPBTN, (void *)h_mapbtn,
                             &g_tramp_map, "MapBtn");
    else lg("MapBtn: mapbtn=0，跳过");
    if (g_cfg_avbtn)
        av_ok = direct_hook(R_AVATBTN, P_AVATBTN, LEN_AVATBTN, (void *)h_avatarbtn,
                            &g_tramp_avbtn, "AvatarBtn");
    else lg("AvatarBtn: avatarbtn=0，跳过");

    /* --- C 组：卡片 + 旧深渊入口（迪拉克 / 量子共用） --- */
    int rf_ok = 0, dc_ok = 0, tr_ok = 0;
    if (g_cfg_card) {
        rf_ok = direct_hook(R_REFRESH, P_REFRESH, LEN_REFRESH, (void *)h_refresh,
                            &g_tramp_refresh, "RefreshContainerData");
        dc_ok = direct_hook(R_DOCLICK, P_DOCLICK, LEN_DOCLICK, (void *)h_doclick,
                            &g_tramp_doclick, "DoClickAction");
    } else {
        lg("card: enabled=0，跳过 RefreshContainerData/DoClickAction");
    }
    if (g_cfg_entry_en && g_cfg_entry_mode != 2) {
        tr_ok = direct_hook(R_TWO_REFRESH, P_TWO_REFRESH, LEN_TWO_REFRESH,
                            (void *)h_two_refresh, &g_tramp_two_refresh, "TwoEndless.Refresh");
    } else {
        lg("entry: mode=auto 或 disabled，不强制 TwoEndless.Refresh（跟随服务端 3433 cur_status）");
    }

    /* --- D 组：刻晴可见 --- */
    int kq_ok = 0, kq_ex_ok = 0;
    if (g_cfg_kq_visible) {
        kq_ok += patch_kq_item(RVA_KQ_ITEM,   ORIG_KQ_ITEM,   "IsAvatartDoNotShow");
        kq_ok += patch_kq_item(RVA_KQ_COLLAB, ORIG_KQ_COLLAB, "IsCollaborationAvatarDoNotShow");
    } else {
        lg("[keqing] 未启用（ini [keqing] visible=0）");
    }
    if (g_cfg_kq_visible && g_cfg_kq_visible_int) {
        kq_ex_ok = patch_kq_ex();
    } else {
        lg("[keqing] int 版跳过（visible=%d visible_int=%d）", g_cfg_kq_visible, g_cfg_kq_visible_int);
    }

    /* --- E 组：量子准备页「选定队伍」-> 旧角色页(type=2) --- */
    int team_ok = 0;
    if (g_cfg_team_en)
        team_ok = direct_hook(R_TEAM_ONCLICK, P_TEAM_ONCLICK, LEN_TEAM_ONCLICK,
                              (void *)h_team_onclick, &g_tramp_team, "TeamMember.OnClick");
    else
        lg("[team] enabled=0，跳过 OnClick hook");

    /* --- F 组：主界面左上角个人信息手动加载（阶段 0）；F2：聊天条占位文字/红包隐藏 --- */
    int pinfo_ok = 0, pinfo_vok = 0, pinfo_sa = 0;
    if (g_cfg_pinfo || g_cfg_chatbar_hide || g_cfg_mainui || g_cfg_kq_patch || g_cfg_hide_avatar_entry) {   /* mainui/keqing/aventry 复用 DoSetupView 主线程 hook 起定时器 */
        pinfo_ok = direct_hook(R_MAIN_DOSETUP, P_MAIN_DOSETUP, sizeof(P_MAIN_DOSETUP),
                               (void *)h_main_dosetup, &g_tramp_main_dosetup, "PInfo.MainSetupView");
        if (g_cfg_pinfo) {
            pinfo_vok = direct_hook(R_PINFO_SETUPVIEW, P_PINFO_SETUPVIEW, sizeof(P_PINFO_SETUPVIEW),
                                    (void *)h_pinfo_setupview, &g_tramp_pinfo_setupview, "PInfo.SetupView");
            pinfo_sa = direct_hook(R_MAIN_SETACTIVE, P_MAIN_SETACTIVE, sizeof(P_MAIN_SETACTIVE),
                                   (void *)h_main_setactive, &g_tramp_main_setactive, "PInfo.MainSetActive");
        }
        lg("[pinfo] install hooks setup=%d pinfoView=%d mainSetActive=%d chatbar_hide=%d aventry_hide=%d",
           pinfo_ok, pinfo_vok, pinfo_sa, g_cfg_chatbar_hide, g_cfg_hide_avatar_entry);
    } else {
        lg("[pinfo] enabled=0 且 chatbar hide=0，跳过 DoSetupView/SetupView hook");
    }

    /* --- G 组：旧角色页二级详情 WeaponTab TypeText 判空兼容 --- */
    int detail_ok = patch_detail_weapon_typetext();
    int skilllock_ok = patch_detail_skill_lock();
    int ovskill_ok = patch_overview_skill_lock();
    int gachaentry_ok = patch_gacha_entry();
    int maxnumtip_ok = patch_storage_max_tip();
    int luaqt_ok = patch_lua_qtfix();
    int stigma_ok = patch_stigma_meta_fallback();
    int nre_ok = patch_nre_login_ui();
    int btnold_ok = patch_btn_sound();
    int bankload_ok = patch_bank_load();
    int gkskill_ok = patch_grandkey_skill_unlock();
    int cardimg_ok = 0;   /* J 组改为懒安装：打开地图页/卡片刷新时由 patch_card_image() 安装 */
    int hudfix_ok = 0;    /* HUD1：流血等级图标父节点路径兼容 */
    if (g_cfg_hud_bleedfix) hudfix_ok = patch_hud_bleeding_path();
    else lg("[hud] bleeding_path_fix=0，跳过");
    lg("[hud] bleed path fix sites=%d/2", hudfix_ok);
    lg("安装结束 A=%d/8 B=%d/21 C=%d map=%d avbtn=%d refresh=%d doclick=%d tworef=%d kq=%d/2 kqex=%d team=%d pinfo=%d/%d detail=%d skilllock=%d ovskill=%d gachaentry=%d maxnumtip=%d luaqt=%d stigma=%d nre=%d btnold=%d bankload=%d gkskill=%d cardimg=%d hudfix=%d entry_mode=%d(%s)",
       a_ok, b_ok, c_ok, map_ok, av_ok, rf_ok, dc_ok, tr_ok, kq_ok, kq_ex_ok, team_ok,
       pinfo_ok, pinfo_vok, detail_ok, skilllock_ok, ovskill_ok, gachaentry_ok, maxnumtip_ok, luaqt_ok, stigma_ok, nre_ok, btnold_ok, bankload_ok, gkskill_ok, cardimg_ok, hudfix_ok, g_cfg_entry_mode, g_cfg_entry_mode == 1 ? "quantum" : (g_cfg_entry_mode == 0 ? "dirac" : "auto"));
}

static DWORD WINAPI boot(LPVOID p)
{
    (void)p;
    install();
    return 0;
}

BOOL WINAPI DllMain(HINSTANCE inst, DWORD reason, LPVOID reserved)
{
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH) {
        GetModuleFileNameA(inst, g_dir, MAX_PATH);
        char *s = g_dir;
        for (char *p = g_dir; *p; ++p) if (*p == '\\') s = p;
        g_dir[s - g_dir + 1] = 0;
        DisableThreadLibraryCalls(inst);
        CreateThread(NULL, 0, boot, NULL, 0, NULL);
    }
    return TRUE;
}
