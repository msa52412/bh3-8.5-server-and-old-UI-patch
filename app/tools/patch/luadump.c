/* luadump.dll —— 临时调试：hook ulua.dll!luaL_loadbuffer，把 OWEndless 相关 lua 源码落盘 */
#include <windows.h>
#include <stdio.h>
#include <string.h>

static char g_dir[MAX_PATH];
static BYTE *g_site;
static BYTE g_stub_buf[64];
static BYTE *g_stub;
static BYTE g_orig[16];
static CRITICAL_SECTION g_cs;

typedef int (__fastcall *FN_LOADBUF)(void *L, const char *buff, size_t sz, const char *name);

static void lg(const char *fmt, ...)
{
    char buf[512], path[MAX_PATH];
    if (!g_dir[0]) return;
    lstrcpynA(path, g_dir, MAX_PATH);
    lstrcatA(path, "luadump.log");
    va_list ap;
    va_start(ap, fmt);
    int n = _vsnprintf(buf, sizeof(buf) - 2, fmt, ap);
    va_end(ap);
    if (n < 0) return;
    if (n > (int)sizeof(buf) - 2) n = (int)sizeof(buf) - 2;
    buf[n++] = '\r'; buf[n++] = '\n';
    HANDLE f = CreateFileA(path, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, NULL,
                           OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (f != INVALID_HANDLE_VALUE) {
        SetFilePointer(f, 0, NULL, FILE_END);
        DWORD w = 0; WriteFile(f, buf, (DWORD)n, &w, NULL); CloseHandle(f);
    }
}

static int contains(const char *buf, size_t sz, const char *needle)
{
    size_t n = strlen(needle);
    if (sz < n) return 0;
    for (size_t i = 0; i + n <= sz; ++i)
        if (memcmp(buf + i, needle, n) == 0) return 1;
    return 0;
}

static void dump(const char *name, const char *buff, size_t sz)
{
    const char *base = name ? name : "noname";
    if (*base == '@') ++base;
    char safe[128]; int k = 0;
    for (const char *p = base; *p && k < 120; ++p) {
        char c = *p;
        if ((c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') ||
            c == '_' || c == '.')
            safe[k++] = c;
    }
    safe[k] = 0;
    if (!k) strcpy(safe, "chunk");
    char path[MAX_PATH];
    lstrcpynA(path, g_dir, MAX_PATH);
    lstrcatA(path, "luadump_");
    lstrcatA(path, safe);
    HANDLE f = CreateFileA(path, GENERIC_WRITE, FILE_SHARE_READ, NULL,
                           CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (f != INVALID_HANDLE_VALUE) {
        DWORD w = 0;
        WriteFile(f, buff, (DWORD)sz, &w, NULL);
        CloseHandle(f);
        lg("dumped %s size=%u", name ? name : "?", (unsigned)sz);
    }
}

static __attribute__((noinline)) int __fastcall h_loadbuf(void *L, const char *buff, size_t sz, const char *name)
{
    int hit = 0;
    if (name && (strstr(name, "NewOpenWorldEndlessLevelDesign") || strstr(name, "OWEndless_Test")))
        hit = 1;
    else if (buff && sz > 0 && sz < 3000000 && contains(buff, sz, "load_OWEndlessData"))
        hit = 1;
    if (hit) dump(name, buff, sz);

    EnterCriticalSection(&g_cs);
    DWORD old;
    VirtualProtect(g_site, 16, PAGE_EXECUTE_READWRITE, &old);
    memcpy(g_site, g_orig, 16);
    VirtualProtect(g_site, 16, old, &old);
    FlushInstructionCache(GetCurrentProcess(), g_site, 16);

    int r = ((FN_LOADBUF)g_site)(L, buff, sz, name);

    VirtualProtect(g_site, 16, PAGE_EXECUTE_READWRITE, &old);
    g_site[0] = 0xE9;
    *(INT32 *)(g_site + 1) = (INT32)(g_stub - (g_site + 5));
    for (int i = 5; i < 16; ++i) g_site[i] = 0x90;
    VirtualProtect(g_site, 16, old, &old);
    FlushInstructionCache(GetCurrentProcess(), g_site, 16);
    LeaveCriticalSection(&g_cs);
    return r;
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

static void install(void)
{
    HMODULE hu = NULL;
    for (int i = 0; i < 600; ++i) {
        hu = GetModuleHandleA("ulua.dll");
        if (hu) break;
        Sleep(100);
    }
    if (!hu) { lg("ulua.dll not found"); return; }
    FARPROC fp = GetProcAddress(hu, "luaL_loadbuffer");
    if (!fp) { lg("luaL_loadbuffer not found"); return; }
    g_site = (BYTE *)fp;
    memcpy(g_orig, g_site, 16);
    g_stub = (BYTE *)alloc_near(g_site, 64);
    if (!g_stub) { lg("alloc_near failed"); return; }
    g_stub[0] = 0xFF; g_stub[1] = 0x25;
    *(INT32 *)(g_stub + 2) = 0;
    *(void **)(g_stub + 6) = (void *)h_loadbuf;
    DWORD old;
    VirtualProtect(g_site, 16, PAGE_EXECUTE_READWRITE, &old);
    g_site[0] = 0xE9;
    *(INT32 *)(g_site + 1) = (INT32)(g_stub - (g_site + 5));
    for (int i = 5; i < 16; ++i) g_site[i] = 0x90;
    VirtualProtect(g_site, 16, old, &old);
    FlushInstructionCache(GetCurrentProcess(), g_site, 16);
    lg("hooked luaL_loadbuffer at %p (ulua=%p)", (void *)fp, (void *)hu);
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
        InitializeCriticalSection(&g_cs);
        CreateThread(NULL, 0, boot, NULL, 0, NULL);
    }
    return TRUE;
}
