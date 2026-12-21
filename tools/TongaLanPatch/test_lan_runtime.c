#include <windows.h>
#include <stdio.h>
#include <string.h>
#include <stdlib.h>

typedef unsigned char u8;
typedef unsigned int u32;
typedef unsigned long long u64;

extern unsigned int __stdcall lan_client_worker(void *context);
extern unsigned int __stdcall lan_host_worker(void *context);

void *root;
static int original_client_calls;
static int original_host_calls;

static void copy_string(u8 *object, u32 data_offset, u32 length_offset, u32 capacity_offset,
                        const char *value, int sso) {
    size_t length = strlen(value);
    if (sso) {
        memcpy(object + data_offset, value, length + 1);
        *(size_t *)(object + length_offset) = length;
        *(size_t *)(object + capacity_offset) = 15;
    } else {
        *(const char **)(object + data_offset) = value;
        *(size_t *)(object + length_offset) = length;
        *(size_t *)(object + capacity_offset) = 31;
    }
}

unsigned int __stdcall original_client_worker(void *context) {
    (void)context;
    original_client_calls++;
    return 123;
}

unsigned int __stdcall original_host_worker(void *context) {
    (void)context;
    original_host_calls++;
    return 124;
}

typedef struct {
    u32 magic;
    u32 version;
    u64 expiry;
    u8 key[16];
    u8 iv[16];
    u32 flags;
    u32 serverId;
    char target[256];
} TestConfig;

static TestConfig make_config(const char *target, u32 flags, const u8 key[16], const u8 iv[16], int expired) {
    TestConfig config;
    memset(&config, 0, sizeof(config));
    config.magic = 0x314E414Cu;
    config.version = 1;
    GetSystemTimeAsFileTime((FILETIME *)&config.expiry);
    if (expired)
        config.expiry -= 36000000000ULL * 48; /* two days in the past */
    else
        config.expiry += 36000000000ULL; /* one hour in the future */
    memcpy(config.key, key, 16);
    memcpy(config.iv, iv, 16);
    config.flags = flags;
    config.serverId = 424242;
    strncpy(config.target, target, sizeof(config.target) - 1);
    config.target[sizeof(config.target) - 1] = 0;
    return config;
}

static int write_config(const wchar_t *path, const TestConfig *config) {
    FILE *file = _wfopen(path, L"wb");
    if (!file)
        return 0;
    int ok = fwrite(config, 1, sizeof(*config), file) == sizeof(*config);
    fclose(file);
    return ok;
}

int main(void) {
    wchar_t appdata[MAX_PATH];
    if (!GetEnvironmentVariableW(L"APPDATA", appdata, MAX_PATH)) {
        printf("APPDATA unavailable\n");
        return 2;
    }
    wchar_t tonga[MAX_PATH];
    wchar_t config_path[MAX_PATH];
    _snwprintf(tonga, MAX_PATH, L"%ls\\TONGA", appdata);
    CreateDirectoryW(tonga, NULL);
    _snwprintf(config_path, MAX_PATH, L"%ls\\lan-mode.bin", tonga);

    u8 *object = (u8 *)calloc(1, 0x300);
    u8 *session = (u8 *)calloc(1, 0x200);
    if (!object || !session)
        return 2;
    root = object;
    *(u8 **)(object + 0x58) = session;
    copy_string(object, 0xb0, 0xc0, 0xc8, "LAN Test Server", 0);
    copy_string(object, 0x250, 0x260, 0x268, "192.168.1.111:25200", 0);

    const u8 key[16] = {0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15};
    const u8 iv[16] = {15,14,13,12,11,10,9,8,7,6,5,4,3,2,1,0};
    TestConfig host = make_config("LAN Test Server", 1, key, iv, 0);
    TestConfig client = make_config("192.168.1.111:25200", 2, key, iv, 0);

    if (!write_config(config_path, &host)) {
        printf("could not write host config\n");
        return 2;
    }
    unsigned int result = lan_host_worker((void *)0x1234);
    if (result != 0 || original_host_calls != 0) {
        printf("host did not use LAN mode\n");
        return 1;
    }
    for (int i = 0; i < 16; i++) {
        if (session[0x150 + i] != key[i] || session[0x161 + i] != iv[i]) {
            printf("host key/iv mismatch at %d\n", i);
            return 1;
        }
    }
    if (*(u32 *)(session + 0x174) != 424242) {
        printf("host server id mismatch\n");
        return 1;
    }

    /* SSO server name path. */
    memset(session, 0, 0x200);
    copy_string(object, 0xb0, 0xc0, 0xc8, "Short", 1);
    host = make_config("Short", 1, key, iv, 0);
    if (!write_config(config_path, &host)) {
        printf("could not write sso config\n");
        return 2;
    }
    result = lan_host_worker((void *)0x1234);
    if (result != 0 || original_host_calls != 0 || session[0x150] != key[0]) {
        printf("host SSO target matching failed\n");
        return 1;
    }

    /* Client target. */
    memset(session, 0, 0x200);
    if (!write_config(config_path, &client) || lan_client_worker((void *)0x1234) != 0 || original_client_calls != 0) {
        printf("client did not use LAN mode\n");
        return 1;
    }
    if (session[0x150] != key[0] || session[0x161] != iv[0] || *(u32 *)(session + 0x174) != 424242) {
        printf("client key/iv/server id mismatch\n");
        return 1;
    }

    /* Wrong target falls back to the original worker. */
    memset(session, 0, 0x200);
    client = make_config("192.168.1.222:25200", 2, key, iv, 0);
    write_config(config_path, &client);
    if (lan_client_worker((void *)0x1234) != 123 || original_client_calls != 1) {
        printf("target mismatch did not fall back\n");
        return 1;
    }
    if (session[0x150] != 0) {
        printf("target mismatch wrote a key\n");
        return 1;
    }

    /* Expired config falls back. */
    TestConfig expired = make_config("LAN Test Server", 1, key, iv, 1);
    write_config(config_path, &expired);
    if (lan_host_worker((void *)0x1234) != 124 || original_host_calls != 1) {
        printf("expired config did not fall back\n");
        return 1;
    }

    DeleteFileW(config_path);
    if (lan_host_worker((void *)0x1234) != 124 || original_host_calls != 2) {
        printf("missing config did not fall back\n");
        return 1;
    }

    printf("runtime LAN stub tests passed\n");
    return 0;
}
