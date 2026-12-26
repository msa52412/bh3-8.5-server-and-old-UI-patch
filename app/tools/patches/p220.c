/* p218.dll —— 把「每帧绘制背景 RT」这半句补回去
 *
 * 依据
 * ----
 *   7.0（符号表 + 调用图实测）：
 *     MainMenuStage::Update()
 *        ├─ DrawBackgroundToRenderTexture()   -> bool
 *        └─ SetBackgroundQuad()
 *     两者**每帧**由 Update 调用 —— 背景板始终有新鲜画面，任何页面都能复用。
 *
 *   8.5：
 *     UpdateAtmosphere(0x88BFD70) 里仍然有 SetBackgroundQuad，
 *     但 DrawBackgroundToRenderTexture(0x88BF550) 只被 OnDisable 引用，p216 实测 0 次调用。
 *     → 背景板贴的是「从没画过的 RT」，进角色页后就成了别的东西。
 *
 *   另外 p218 第一版实测发现：进角色页后 UpdateAtmosphere 根本不再被调用
 *   （日志里有 [AVATAR] 但没有一次 DRAW-CALL），所以补调点改到
 *   角色页自己的每帧入口 AvatarBrowseModelSession.Update(0x7C55E60)。
 *
 * 做法
 * ----
 *   hook UpdateAtmosphere  → 只用来记住 MainMenuStage 实例（g_stage）
 *   hook GetCamPrefabByAvatarID → 标记已进角色页
 *   hook BrowseSession.Update → 若已进角色页，先补一次 Draw(g_stage)，再走原函数
 *
 * 安全性
 * ------
 *   Draw 开头是 `if (*(this+0x70)==0) return;`，RT 相机不存在时空转，不会崩。
 */
#include <windows.h>
#include <stdio.h>

#define LOGNAME "p220.log"

#define R_UPDATE    0x88BFD70u   /* UpdateAtmosphere                plen 8  */
#define R_CAMPREFAB 0x8535CA0u   /* GetCamPrefabByAvatarID          plen 5  */
#define R_BUPDATE   0x7C55E60u   /* AvatarBrowseModelSession.Update plen 10 */
#define R_DRAW      0x88BF550u   /* DrawBackgroundToRenderTexture           */
#define R_SETSQUARE 0x88C0620u   /* SetBackgroundQuad                       */

static const BYTE P_UPDATE[8]    = { 0x55,0x56,0x57,0x53,0x48,0x83,0xEC,0x48 };
static const BYTE P_CAMPREFAB[5] = { 0x41,0x56,0x56,0x57,0x53 };
static const BYTE P_BUPDATE[10]  = { 0x41,0x57,0x41,0x56,0x56,0x57,0x53,0x48,0x83,0xEC };

static char             g_dir[MAX_PATH];
static CRITICAL_SECTION g_lock;
static BYTE            *g_base;
static DWORD            g_t0;
static volatile LONG    g_avatar;
static volatile LONG    g_drawn;
static volatile LONG    g_stageSet;
static void            *g_stage;
static void            *g_t_update;
static void            *g_t_camprefab;
static void            *g_t_bupdate;

typedef void (__fastcall *FN1)(void *);
typedef void (__fastcall *FN4)(void *, void *, void *, void *);

static void lg(const char *fmt, ...)
{
    if (!g_dir[0]) return;
    char path[MAX_PATH], buf[512];
    lstrcpynA(path, g_dir, MAX_PATH);
    lstrcatA(path, LOGNAME);

    va_list ap;
    va_start(ap, fmt);
    int n = wvsprintfA(buf, fmt, ap);
    va_end(ap);
    if (n < 0) return;
    buf[n++] = '\r';
    buf[n++] = '\n';
    buf[n] = 0;

    EnterCriticalSection(&g_lock);
    HANDLE f = CreateFileA(path, FILE_APPEND_DATA,
                           FILE_SHARE_READ | FILE_SHARE_WRITE, NULL,
                           OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (f != INVALID_HANDLE_VALUE) {
        SetFilePointer(f, 0, NULL, FILE_END);
        DWORD w = 0;
        WriteFile(f, buf, (DWORD)n, &w, NULL);
        CloseHandle(f);
    }
    LeaveCriticalSection(&g_lock);
}

static __attribute__((noinline)) void __fastcall h_update(void *a, void *b, void *c, void *d)
{
    if (!g_stageSet) {
        g_stage = a;
        InterlockedExchange(&g_stageSet, 1);
        lg("[STAGE] MainMenuStage this=%p", a);
    }
    ((FN4)g_t_update)(a, b, c, d);
}

static __attribute__((noinline)) void __fastcall h_camprefab(void *a, void *b, void *c, void *d)
{
    if (!g_avatar) {
        InterlockedExchange(&g_avatar, 1);
        if (g_stage) {
            ((FN1)(g_base + R_DRAW))(g_stage);      /* 此刻还在主界面视角，画进 RT */
            ((FN1)(g_base + R_SETSQUARE))(g_stage); /* 立刻贴到 Background quad */
            lg("[FREEZE] 进角色页前冻结一帧背景 +%lums stage=%p",
               (unsigned long)(GetTickCount() - g_t0), g_stage);
        } else {
            lg("[FREEZE] 跳过：还没抓到 MainMenuStage 实例");
        }
    }
    ((FN4)g_t_camprefab)(a, b, c, d);
}

static __attribute__((noinline)) void __fastcall h_bupdate(void *a, void *b, void *c, void *d)
{
    if (g_avatar && g_stage) {
        ((FN1)(g_base + R_DRAW))(g_stage);
        LONG n = InterlockedIncrement(&g_drawn);
        if (n <= 5 || (n % 1800) == 0)
            lg("[DRAW-CALL %ld] +%lums stage=%p", n,
               (unsigned long)(GetTickCount() - g_t0), g_stage);
    }
    ((FN4)g_t_bupdate)(a, b, c, d);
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

static int hook_one(DWORD rva, const BYTE *prolog, int plen, void *fn,
                    void **tramp_out, const char *tag)
{
    BYTE *site = g_base + rva;
    if (memcmp(site, prolog, plen) != 0) {
        lg("%s 序言不匹配", tag);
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
    lg("%s HOOK ok rva=%X plen=%d", tag, rva, plen);
    return 1;
}

static void install(void)
{
    HMODULE h = NULL;
    for (int i = 0; i < 600; ++i) {
        h = GetModuleHandleA("UserAssembly.dll");
        if (h) break;
        Sleep(100);
    }
    if (!h) { lg("找不到 UserAssembly.dll"); return; }
    g_base = (BYTE *)h;
    g_t0 = GetTickCount();
    lg("UserAssembly=%p", (void *)h);

    int n = 0;
    n += hook_one(R_UPDATE, P_UPDATE, 8, (void *)h_update, &g_t_update, "UpdateAtmos");
    n += hook_one(R_CAMPREFAB, P_CAMPREFAB, 5, (void *)h_camprefab, &g_t_camprefab, "CamPrefab");
    n += hook_one(R_BUPDATE, P_BUPDATE, 10, (void *)h_bupdate, &g_t_bupdate, "BrowseUpdate");
    lg("安装结束 %d/3", n);
}

static DWORD WINAPI boot(LPVOID p)
{
    (void)p;
    InitializeCriticalSection(&g_lock);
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
