#include <stdio.h>
#include <string.h>

typedef unsigned char *Object;
typedef unsigned long long Address;

typedef struct Node {
    struct Node *left;
    struct Node *right;
    unsigned char padding[16];
    const char *key;
    unsigned char value[8];
} Node;

typedef struct Map {
    unsigned char padding[0x18];
    Node *root;
    unsigned char tail[0x18];
} Map;

extern int gamesettings_apply(const char *name, const char *value,
                              Address bool_map, Address int_map, Address float_map);
extern int gamesettings_hook(void *root, const char *name, const char *value, Address flags);

static int fallback_calls;

int original_room_settings(void *root, const char *name, const char *value, Address flags) {
    (void)root;
    (void)name;
    (void)value;
    (void)flags;
    fallback_calls++;
    return 7;
}

void *json_at(void *root, const char *key) {
    (void)root;
    (void)key;
    return 0;
}

void original_json_serialize(void *destination, void *root) {
    (void)destination;
    (void)root;
}

static int check(int condition, const char *label) {
    if (!condition) {
        printf("FAIL: %s\n", label);
        return 1;
    }
    return 0;
}

int main(void) {
    int failures = 0;
    Map bool_map;
    Map int_map;
    Map float_map;
    Node compass;
    Node hud;
    Node number;
    Node scale;

    memset(&bool_map, 0, sizeof(bool_map));
    memset(&int_map, 0, sizeof(int_map));
    memset(&float_map, 0, sizeof(float_map));
    memset(&hud, 0, sizeof(hud));
    memset(&compass, 0, sizeof(compass));
    memset(&number, 0, sizeof(number));
    memset(&scale, 0, sizeof(scale));

    compass.key = "GameSettings.EnableCompass";
    compass.value[0] = 1;
    hud.key = "GameSettings.EnableHUD";
    hud.right = &compass;
    bool_map.root = &hud;
    number.key = "GameSettings.TestInt";
    *(int *)number.value = 12;
    int_map.root = &number;
    scale.key = "GameSettings.Generic_RoundTimeLimit";
    *(float *)scale.value = 100.0f;
    float_map.root = &scale;

    failures += check(gamesettings_apply("GameSettings.EnableCompass", "0",
                                         (Address)&bool_map, (Address)&int_map,
                                         (Address)&float_map) == 1, "bool key applied");
    failures += check(compass.value[0] == 0, "bool 0 written");
    failures += check(gamesettings_apply("GameSettings.EnableCompass", "true",
                                         (Address)&bool_map, (Address)&int_map,
                                         (Address)&float_map) == 1, "bool true applied");
    failures += check(compass.value[0] == 1, "bool true written");
    failures += check(gamesettings_apply("GameSettings.TestInt", "42",
                                         (Address)&bool_map, (Address)&int_map,
                                         (Address)&float_map) == 1, "int key applied");
    failures += check(*(int *)number.value == 42, "int written");
    failures += check(gamesettings_apply("GameSettings.Generic_RoundTimeLimit", "1.5",
                                         (Address)&bool_map, (Address)&int_map,
                                         (Address)&float_map) == 1, "float key applied");
    failures += check(*(float *)scale.value > 1.49f && *(float *)scale.value < 1.51f,
                      "float written");
    failures += check(gamesettings_apply("GameSettings.Missing", "1",
                                         (Address)&bool_map, (Address)&int_map,
                                         (Address)&float_map) == 0, "missing key rejected");
    failures += check(gamesettings_hook(NULL, "SyncedBFSettings.EnableMinimap", "0", 0) == 7,
                      "non-GameSettings falls back");
    failures += check(fallback_calls == 1, "fallback called once");

    if (!failures) printf("runtime GameSetting hook tests passed\n");
    return failures ? 1 : 0;
}
