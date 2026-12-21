/*
 * Tonga runtime LAN mode support.
 *
 * This file is compiled into a new code section and installed into a verified
 * Tonga.dll by build_lan_runtime.py. It must stay free of CRT headers because
 * the target does not link this module with a normal runtime.
 */
typedef unsigned char u8;
typedef unsigned short u16;
typedef unsigned int u32;
typedef unsigned long long u64;

#define LAN_MAGIC 0x314E414Cu /* "LAN1", little-endian */
#define LAN_VERSION 1u
#define LAN_FLAG_HOST 0x1u
#define LAN_FLAG_CLIENT 0x2u
#define LAN_TARGET_SIZE 256u

/* The main runtime object pointer. Access it with a direct RIP-relative load
 * instead of the MinGW-generated absolute refptr, so the injected code stays
 * position-independent when Tonga.dll gets its randomized load address. */
extern void *root;
static void *runtime_root(void) {
    void *value;
    __asm__ volatile("movq root(%%rip), %0" : "=r"(value));
    return value;
}
extern u32 __stdcall original_client_worker(void *);
extern u32 __stdcall original_host_worker(void *);

extern __declspec(dllimport) u32 __cdecl GetEnvironmentVariableW(const u16 *, u16 *, u32);
extern __declspec(dllimport) void __cdecl GetSystemTimeAsFileTime(u64 *);
extern __declspec(dllimport) void * __cdecl _wfopen(const u16 *, const u16 *);
extern __declspec(dllimport) u64 __cdecl fread(void *, u64, u64, void *);
extern __declspec(dllimport) int __cdecl fclose(void *);

typedef struct {
    u32 magic;
    u32 version;
    u64 expiry;
    u8 key[16];
    u8 iv[16];
    u32 flags;
    u32 serverId;
    char target[LAN_TARGET_SIZE];
} LanConfig;

_Static_assert(sizeof(LanConfig) == 312, "Unexpected LanConfig layout");

/* Marker checked by the launcher to detect a runtime with LAN support. */
__attribute__((used)) const char lan_runtime_marker[] = "TongaPilot-LAN-runtime-v1";

static int build_config_path(u16 *path, u32 capacity) {
    u32 length = GetEnvironmentVariableW(L"APPDATA", path, capacity);
    if (length == 0 || length >= capacity)
        return 0;
    const u16 *suffix = L"\\TONGA\\lan-mode.bin";
    while (*suffix) {
        if (length + 1 >= capacity)
            return 0;
        path[length++] = *suffix++;
    }
    path[length] = 0;
    return 1;
}

static int load_config(LanConfig *config) {
    u16 path[600];
    if (!build_config_path(path, (u32)(sizeof(path) / sizeof(path[0]))))
        return 0;
    void *file = _wfopen(path, L"rb");
    if (!file)
        return 0;
    u64 got = fread(config, 1, (u64)sizeof(*config), file);
    fclose(file);
    if (got != (u64)sizeof(*config))
        return 0;
    if (config->magic != LAN_MAGIC || config->version != LAN_VERSION)
        return 0;
    if (!(config->flags & (LAN_FLAG_HOST | LAN_FLAG_CLIENT)))
        return 0;
    u64 now = 0;
    GetSystemTimeAsFileTime(&now);
    if (config->expiry < now)
        return 0;
    u32 target_length = 0;
    while (target_length < LAN_TARGET_SIZE && config->target[target_length])
        target_length++;
    if (target_length == 0 || target_length == LAN_TARGET_SIZE)
        return 0;
    return 1;
}

/* Match a NUL-terminated config target with a libstdc++/MSVC std::string
 * member of the runtime root object. The target is an IP:port for clients
 * and the current server name for hosts. */
static int target_matches(const char *target, u32 data_offset, u32 length_offset, u32 capacity_offset) {
    u8 *object = (u8 *)runtime_root();
    if (!object)
        return 0;
    u64 length = *(const u64 *)(object + length_offset);
    u64 capacity = *(const u64 *)(object + capacity_offset);
    if (length > LAN_TARGET_SIZE - 1)
        return 0;
    const char *value;
    if (capacity >= 16)
        value = *(const char *const *)(object + data_offset);
    else
        value = (const char *)(object + data_offset);
    if (!value)
        return 0;
    for (u64 i = 0; i < length; i++) {
        if ((u8)value[i] != (u8)target[i])
            return 0;
    }
    return target[length] == 0;
}

static void apply_config(const LanConfig *config) {
    u8 *object = (u8 *)runtime_root();
    if (!object)
        return;
    u8 *session = *(u8 **)(object + 0x58);
    if (!session)
        return;
    for (u32 i = 0; i < 16; i++) {
        session[0x150 + i] = config->key[i];
        session[0x161 + i] = config->iv[i];
    }
    for (u32 i = 0; i < 4; i++)
        session[0x174 + i] = ((const u8 *)&config->serverId)[i];
}

u32 __stdcall lan_client_worker(void *context) {
    LanConfig config;
    if (load_config(&config) &&
        (config.flags & LAN_FLAG_CLIENT) &&
        target_matches(config.target, 0x250, 0x260, 0x268)) {
        apply_config(&config);
        return 0;
    }
    return original_client_worker(context);
}

u32 __stdcall lan_host_worker(void *context) {
    LanConfig config;
    if (load_config(&config) &&
        (config.flags & LAN_FLAG_HOST) &&
        target_matches(config.target, 0xb0, 0xc0, 0xc8)) {
        apply_config(&config);
        return 0;
    }
    return original_host_worker(context);
}
