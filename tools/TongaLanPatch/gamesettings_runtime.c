/*
 * BFV Community Games stores its official Configuration Settings in three
 * runtime trees under the GameSettings singleton:
 *
 *   0x144669070  integer values
 *   0x1446690A8  float values
 *   0x1446690E0  bool values
 *
 * The tree root is at +0x18. A node stores its key name at +0x20 and its value
 * at +0x28. The keys used here have the exact GameSettings.<SettingName>
 * spelling from BFV's GameRemixerDatabase, for example
 * GameSettings.EnableCompass and GameSettings.Vehicle_AllowCombatSea.
 *
 * TONGA's serversettings/consolecmd handlers pass every Key Value line through
 * the room-settings wrapper at 0x18090C000. The patched callers enter this
 * hook first. Known GameSettings keys are written directly into the runtime
 * tree; every other line calls the original wrapper unchanged.
 *
 * The same stage also extends TONGA's mainsettings JSON so the launcher can
 * read Compass, Transport and Water back from the GameSettings tree. The
 * getter's serializer call at 0x180277382 is redirected to
 * settings_readback_hook, which adds misc/compass and vehicles/transport/water
 * to the JSON object before calling the original serializer at 0x180012AE0.
 * TONGA's JSON object operator[] helper is at 0x18000A660. Existing JSON
 * booleans use tag 4 at offset +0 and the value at +8.
 */
typedef unsigned char *Object;
typedef unsigned long long Address;
typedef int (*RoomSettingsFn)(void *, const char *, const char *, Address);
extern int original_room_settings(void *, const char *, const char *, Address);
extern void *json_at(void *root, const char *key);
extern void original_json_serialize(void *destination, void *root);

static int compare_key(const char *a, const char *b) {
    for (;;) {
        unsigned char ca = (unsigned char)*a++;
        unsigned char cb = (unsigned char)*b++;
        if (ca != cb) return ca < cb ? -1 : 1;
        if (!ca) return 0;
    }
}

/* Avoid a string literal so the injected payload needs no .rdata paragraph. */
static int is_gamesettings(const char *name) {
    return name &&
        name[0] == 'G' && name[1] == 'a' && name[2] == 'm' &&
        name[3] == 'e' && name[4] == 'S' && name[5] == 'e' &&
        name[6] == 't' && name[7] == 't' && name[8] == 'i' &&
        name[9] == 'n' && name[10] == 'g' && name[11] == 's' &&
        name[12] == '.';
}

static Object find_value(Address map_address, const char *key) {
    Object map = (Object)map_address;
    Object node = *(Object volatile *)(map + 0x18);
    unsigned guard = 0;

    while (node && guard++ < 4096) {
        Object node_key = *(Object volatile *)(node + 0x20);
        const char *text = (const char *)node_key;
        int cmp;
        if (!text) return (Object)0;
        cmp = compare_key(key, text);
        if (!cmp) return (Object)(node + 0x28);
        /* BFV's GameSettings maps use a descending string order. */
        node = *(Object volatile *)(node + (cmp < 0 ? 8 : 0));
    }
    return (Object)0;
}

static int parse_bool(const char *value) {
    if (!value || !*value) return 0;
    if (*value == '0' || *value == 'f' || *value == 'F') return 0;
    if (*value == '1' || *value == 't' || *value == 'T') return 1;
    return 0;
}

static int parse_int(const char *value) {
    int sign = 1;
    int result = 0;
    if (!value) return 0;
    if (*value == '-') {
        sign = -1;
        value++;
    } else if (*value == '+') {
        value++;
    }
    while (*value >= '0' && *value <= '9') {
        result = result * 10 + (*value - '0');
        value++;
    }
    return result * sign;
}

static float parse_float(const char *value) {
    float result = 0.0f;
    float fraction = 0.0f;
    float scale = 0.1f;
    int sign = 1;
    int exponent = 0;

    if (!value) return 0.0f;
    if (*value == '-') {
        sign = -1;
        value++;
    } else if (*value == '+') {
        value++;
    }
    while (*value >= '0' && *value <= '9') {
        result = result * 10.0f + (float)(*value - '0');
        value++;
    }
    if (*value == '.') {
        value++;
        while (*value >= '0' && *value <= '9') {
            fraction += (float)(*value - '0') * scale;
            scale *= 0.1f;
            value++;
        }
    }
    result += fraction;
    if (*value == 'e' || *value == 'E') {
        int exponent_sign = 1;
        value++;
        if (*value == '-') {
            exponent_sign = -1;
            value++;
        } else if (*value == '+') {
            value++;
        }
        while (*value >= '0' && *value <= '9') {
            exponent = exponent * 10 + (*value - '0');
            value++;
        }
        exponent *= exponent_sign;
        while (exponent > 0) {
            result *= 10.0f;
            exponent--;
        }
        while (exponent < 0) {
            result *= 0.1f;
            exponent++;
        }
    }
    return result * (float)sign;
}

int gamesettings_apply(const char *name, const char *value,
                       Address bool_map, Address int_map, Address float_map) {
    Object location;

    location = find_value(bool_map, name);
    if (location) {
        *(unsigned char *)location = (unsigned char)parse_bool(value);
        return 1;
    }
    location = find_value(int_map, name);
    if (location) {
        *(int *)location = parse_int(value);
        return 1;
    }
    location = find_value(float_map, name);
    if (location) {
        *(float *)location = parse_float(value);
        return 1;
    }
    return 0;
}

int gamesettings_hook(void *root, const char *name, const char *value, Address flags) {
    if (!is_gamesettings(name))
        return original_room_settings(root, name, value, flags);
    return gamesettings_apply(name, value, 0x1446690e0ULL, 0x144669070ULL, 0x1446690a8ULL);
}

static int read_bool_setting(const char *name) {
    Object location = find_value(0x1446690e0ULL, name);
    return location ? (*(unsigned char *)location != 0) : 0;
}

static void set_json_bool(Object root, const char *group, const char *field, int value) {
    Object settings;
    Object parent;
    Object item;

    /* mainsettings object: {"settings":{"misc":{...},"vehicles":{...}},...} */
    settings = (Object)json_at(root, "settings");
    if (!settings) return;
    parent = (Object)json_at(settings, group);
    if (!parent) return;
    item = (Object)json_at(parent, field);
    if (!item) return;

    *(unsigned char *)item = 4; /* TONGA JSON bool tag */
    *(unsigned long long *)(item + 8) = value ? 1ULL : 0ULL;
}

void settings_readback_hook(void *destination, void *root) {
    set_json_bool(root, "misc", "compass",
                  read_bool_setting("GameSettings.EnableCompass"));
    set_json_bool(root, "vehicles", "transport",
                  read_bool_setting("GameSettings.Vehicle_AllowTransportLand") &&
                  read_bool_setting("GameSettings.Vehicle_AllowTransportSea"));
    set_json_bool(root, "vehicles", "water",
                  read_bool_setting("GameSettings.Vehicle_AllowCombatSea"));
    original_json_serialize(destination, root);
}
