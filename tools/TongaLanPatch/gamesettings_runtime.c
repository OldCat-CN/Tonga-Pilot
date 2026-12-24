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
 * read every official setting back from the GameSettings tree. The getter's
 * serializer call at 0x180277382 is redirected to settings_readback_hook,
 * which adds settings/official/{classes,gadgets,other,rules,vehicles,weapons}
 * before calling the original serializer at 0x180012AE0. TONGA's JSON object
 * operator[] helper is at 0x18000A660. JSON booleans use tag 4 and JSON
 * numbers use tag 7 at offset +0; both store their value at +8 (numbers are
 * doubles).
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

static Object find_game_setting(Address tree, const char *name) {
    char full_name[96];
    unsigned long i = 0;
    const char *p = "GameSettings.";

    while (*p && i < sizeof(full_name) - 1) full_name[i++] = *p++;
    while (*name && i < sizeof(full_name) - 1) full_name[i++] = *name++;
    full_name[i] = 0;
    return find_value(tree, full_name);
}

static int read_bool_setting(const char *name) {
    Object location = find_game_setting(0x1446690e0ULL, name);
    return location ? (*(unsigned char *)location != 0) : 0;
}

static int read_float_setting(const char *name, double *value) {
    Object location = find_game_setting(0x1446690a8ULL, name);
    if (!location) return 0;
    *value = (double)*(float *)location;
    return 1;
}

static void add_bool(Object category, const char *node) {
    Object item;
    if (!category) return;
    item = (Object)json_at(category, node);
    if (!item) return;
    *(unsigned char *)item = 4; /* TONGA JSON bool tag */
    *(unsigned long long *)(item + 8) = read_bool_setting(node) ? 1ULL : 0ULL;
}

static void add_bool_and(Object category, const char *field, const char *node1, const char *node2) {
    Object item;
    int value;
    if (!category) return;
    item = (Object)json_at(category, field);
    if (!item) return;
    value = read_bool_setting(node1) && read_bool_setting(node2);
    *(unsigned char *)item = 4;
    *(unsigned long long *)(item + 8) = value ? 1ULL : 0ULL;
}

static void add_number(Object category, const char *node) {
    Object item;
    double value;
    if (!category) return;
    if (!read_float_setting(node, &value)) return;
    item = (Object)json_at(category, node);
    if (!item) return;
    *(unsigned char *)item = 7; /* TONGA JSON number tag; value is a double */
    *(double *)(item + 8) = value;
}

void settings_readback_hook(void *destination, void *root) {
    Object settings;
    Object official;
    Object category;

    settings = (Object)json_at(root, "settings");
    official = settings ? (Object)json_at(settings, "official") : 0;

    /* Add each category and fill it before resolving the next category.
       json_at mutates the parent object; keeping pointers to several sibling
       values across later insertions can invalidate an earlier pointer. */
    category = official ? (Object)json_at(official, "classes") : 0;
    add_bool(category, "Generic_EnableAssaultKit");
    add_bool(category, "Generic_EnableMedicKit");
    add_bool(category, "Generic_EnableScoutKit");
    add_bool(category, "Generic_EnableSupportKit");

    category = official ? (Object)json_at(official, "gadgets") : 0;
    add_bool(category, "Generic_EnableAmmoSupplyGadgets");
    add_bool(category, "Generic_EnableAntiInfantryLaunchers");
    add_bool(category, "Generic_EnableAntiVehicleLaunchers");
    add_bool(category, "Generic_EnableBuildTools");
    add_bool(category, "Generic_EnableHandGranades");
    add_bool(category, "Generic_EnableReinforcementGadget");
    add_bool(category, "Generic_EnableHealingSupplyGadget");
    add_bool(category, "Generic_EnableSelfHealGadgets");

    category = official ? (Object)json_at(official, "other") : 0;
    add_bool(category, "Generic_EnableKillCam");
    add_bool(category, "Generic_EnableAimAssistSlowdown");
    add_bool(category, "Generic_EnableAimAssistRotation");
    add_bool(category, "EnableNametags");
    add_bool(category, "EnableHUD");
    add_bool(category, "EnableMinimap");
    add_bool(category, "EnableFriendlyFire");
    add_bool(category, "Generic_Enable3pVehicleCamera");
    add_bool(category, "Generic_EnableForceReloadWholeMags");
    add_bool(category, "Squad_EnableOnlySquadLeaderSpawn");
    add_bool(category, "EnableCompass");
    add_bool(category, "Generic_EnableRegenerateHealth");

    category = official ? (Object)json_at(official, "rules") : 0;
    add_number(category, "Generic_TicketCountScale");
    add_number(category, "Generic_RoundTimeLimit");
    add_number(category, "Generic_SetVehicleRespawnTimeScale");
    add_number(category, "Generic_SetSoldierRespawnTimeScale");
    add_number(category, "Generic_SetBulletDamageScale");

    category = official ? (Object)json_at(official, "vehicles") : 0;
    add_bool(category, "Vehicle_AllowCombatLand");
    add_bool(category, "Vehicle_AllowCombatAir");
    add_bool(category, "Vehicle_AllowCombatSea");
    add_bool_and(category, "Vehicle_AllowTransport",
                 "Vehicle_AllowTransportLand", "Vehicle_AllowTransportSea");

    category = official ? (Object)json_at(official, "weapons") : 0;
    add_bool(category, "Generic_EnableSemiAutoRifles");
    add_bool(category, "Generic_EnableSubmachineGuns");
    add_bool(category, "Generic_EnableAntiMaterielRifles");
    add_bool(category, "Generic_EnableHandguns");
    add_bool(category, "Generic_EnableMeleeWeapons");
    add_bool(category, "Generic_EnableLightMachineGuns");
    add_bool(category, "Generic_EnableHandGranades");
    add_bool(category, "Generic_EnablePistolCarbines");
    add_bool(category, "Generic_EnableSingleActionRifles");
    add_bool(category, "Generic_EnableBoltActionCarbines");
    add_bool(category, "Generic_EnableAssaultRifles");
    add_bool(category, "Generic_EnableShotguns");
    add_bool(category, "Generic_EnableMediumMachineGuns");
    add_bool(category, "Generic_EnableSelfLoadingRifles");

    original_json_serialize(destination, root);
}
