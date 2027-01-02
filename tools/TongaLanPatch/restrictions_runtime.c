/* BFV build 3635338. Keep server validation and the stored loadout intact.
 * Normalize forbidden unlocks only for vehicle deployment removal checks.
 * Publish the native rule-lock output after the complete native dispatch,
 * including the soldier-kit path which inlines its output setters.
 */
typedef unsigned char *Object;
typedef unsigned short Wide;
typedef unsigned long long Address;
typedef unsigned int Word;
typedef int SignedWord;
typedef void (*Callback)(void);

#define REF(p, n) (*(Object *)((p) + (n)))
#define U32(p, n) (*(Word *)((p) + (n)))
#define U64(p, n) (*(Address *)((p) + (n)))

extern void register_hook(Address target, Callback callback);
extern Callback resolve_original(Callback callback, void *unused);
extern Object root;

__declspec(dllimport) Word GetEnvironmentVariableW(const Wide *, Wide *, Word);
__declspec(dllimport) void *_wfopen(const Wide *, const Wide *);
__declspec(dllimport) int fclose(void *);

typedef int (*Restriction)(Object);
typedef Address (*InfantryLoadout)(Object, Object, Object, Object, unsigned char, unsigned char);
typedef Address (*VehicleLoadout)(Object, Object, Object, Object, Object, unsigned char, unsigned char);
typedef void (*RosterStatus)(Object);
typedef void (*GameInfo)(Object, Object);

static int tonga_session_active(void) {
    Object runtime;
    __asm__ volatile("movq root(%%rip), %0" : "=r"(runtime));
    if (!runtime || !REF(runtime, 0x58)) return 0;
    /* Use the verified close-session handler's lower bound and exclude its
     * terminal state and all unknown higher values. This is a presentation
     * condition, never an authentication or administrator permission check.
     */
    unsigned state = *(volatile Word *)(runtime + 0x90);
    return state >= 4 && state < 17;
}

static int is_call(Address caller, Address target) {
    Object code = (Object)(caller - 5);
    return code[0] == 0xe8 && caller + *(SignedWord *)(code + 1) == target;
}

static int is_type(Object object, Address type) {
    if (!object || !REF(object, 8)) return 0;
    unsigned id = *(unsigned short *)(REF(object, 8) + 0x48);
    unsigned first = *(unsigned short *)(type + 0x48);
    unsigned last = *(unsigned short *)(type + 0x4a);
    return last >= first && id - first <= last - first;
}

static Object lookup(Object guid) {
    Object registry = *(Object volatile *)0x144765048ULL;
    if (!registry || !REF(registry, 0) || !guid ||
        !(U64(guid, 0) | U64(guid, 8))) return 0;
    typedef Object (*Lookup)(Object, Object);
    return ((Lookup)REF(REF(registry, 0), 0x48))(registry, guid);
}

static int equal_text(const char *a, const char *b) {
    if (!a || !b) return 0;
    for (unsigned i = 0; i < 128; ++i) {
        unsigned char x = (unsigned char)a[i], y = (unsigned char)b[i];
        if (x >= 'A' && x <= 'Z') x += 'a' - 'A';
        if (y >= 'A' && y <= 'Z') y += 'a' - 'A';
        if (x != y) return 0;
        if (!x) return 1;
    }
    return 0;
}

/* The launcher records an active launcher-managed MOD build before starting
 * the game. This file is the only runtime input used to distinguish that
 * session from a stock launch; no mod name or asset GUID is needed. */
__attribute__((section(".tpstate"))) volatile Word restriction_mods_checked;
__attribute__((section(".tpstate"))) volatile Word restriction_mods_active;

static int mods_loaded(void) {
    if (restriction_mods_checked) return restriction_mods_active != 0;
    static const Wide suffix[] = L"\\TongaPilot\\profiles\\active-mod-build.json";
    Wide path[512];
    Word n = GetEnvironmentVariableW(L"LOCALAPPDATA", path, 512);
    Word length = sizeof(suffix) / sizeof(suffix[0]);
    int active = 0;
    if (n >= 3 && n <= 512 - length && path[1] == ':' && path[2] == '\\') {
        for (Word i = 0; i < length; ++i) path[n + i] = suffix[i];
        void *file = _wfopen(path, L"rb");
        if (file) {
            fclose(file);
            active = 1;
        }
    }
    restriction_mods_active = active ? 1u : 0u;
    restriction_mods_checked = 1;
    return active;
}

static int kit_disabled(const char *kit, Object settings) {
    if (!settings) return 0;
    if (equal_text(kit, "assault")) return !settings[0x110];
    if (equal_text(kit, "medic")) return !settings[0x111];
    if (equal_text(kit, "support")) return !settings[0x112];
    if (equal_text(kit, "scout")) return !settings[0x113];
    if (equal_text(kit, "tanker")) return !settings[0x114];
    if (equal_text(kit, "pilot")) return !settings[0x115];
    return 0;
}

/* Return whether an unlock asset is covered by the native restriction
 * database. The database is the game's own category-to-GUID table; walking
 * it through the game registry keeps the answer independent of mod names,
 * weapon classes and GUIDs. 1 means listed by at least one rule, 0 means the
 * complete table lists no such asset, and -1 means the table is missing or
 * incomplete so the native result must be preserved. */
static int rule_covers_asset(Object asset) {
    if (!asset) return -1;
    Object registry = *(Object volatile *)0x144669308ULL;
    if (!registry || !REF(registry, 0x20)) return -1;
    Object rules = REF(REF(registry, 0x20), 0x20);
    if (!rules) return -1;
    unsigned count = U32(rules, -4);
    if (count == 0 || count > 64) return -1;
    unsigned visited = 0;
    for (unsigned i = 0; i < count; ++i) {
        Object rule = REF(rules, i * 8);
        if (!rule) return -1;
        Object guids = REF(rule, 0x28);
        if (!guids) continue;
        unsigned length = U32(guids, -4);
        if (length > 4096 || visited + length > 8192) return -1;
        visited += length;
        for (unsigned j = 0; j < length; ++j) {
            Object member = lookup(guids + j * 16);
            if (!member) return -1;
            if (member == asset) return 1;
        }
    }
    return 0;
}

/* Unknown categories retain the native result. The boat/transport switches
 * remain on BFV's own GameSettings vehicle-spawn paths.
 */
static int vehicle_disabled(Object asset, Object settings) {
    if (!settings) return 0;
    if (U32(asset, 0x30) == 0) return !settings[0xe6];
    if (U32(asset, 0x30) == 1) return !settings[0xe7];
    return 0;
}

/* A class row has a class GUID at +0x28 and no unlock GUID at +0x38.
 * Resolve its concrete unlocks through BFV's own restriction database. A mixed
 * class stays available if any matching unlock is allowed. Never read a weapon
 * object's larger layout from a bare BFUIWeaponClassObject.
 */
static int weapon_class_disabled(Object item) {
    Object weapon_class = lookup(item + 0x28);
    Object registry = *(Object volatile *)0x144669308ULL;
    if (!weapon_class || !registry || !REF(registry, 0x20)) return 0;
    Object rules = REF(REF(registry, 0x20), 0x20);
    if (!rules) return 0;
    unsigned count = U32(rules, -4);
    if (count > 64) return 0;
    unsigned found = 0, visited = 0;
    for (unsigned i = 0; i < count; ++i) {
        Object rule = REF(rules, i * 8);
        if (!rule) return 0;
        if (!REF(rule, 0x28)) continue;
        Object guids = REF(rule, 0x28);
        unsigned length = U32(guids, -4);
        if (length > 4096 || visited + length > 8192) return 0;
        visited += length;
        for (unsigned j = 0; j < length; ++j) {
            Object asset = lookup(guids + j * 16);
            if (!asset) return 0;
            if (!is_type(asset, 0x144f41fc0ULL) || REF(asset, 0xe0) != weapon_class) continue;
            found = 1;
            if (((Restriction)0x1409e71c0ULL)(asset) == 0) return 0;
        }
    }
    return found;
}

static int roster_disabled(Object item) {
    Object asset;
    Object settings = *(Object volatile *)0x14464c1f0ULL;
    if (!item) return 0;
    if (is_type(item, 0x144d77620ULL)) { /* BFUIWeaponObject and instances */
        asset = lookup(item + 0x38);
        if (!is_type(asset, 0x144e86660ULL)) return 0; /* UnlockAssetBase, IDs 432..450 */
        return ((Restriction)0x1409e71c0ULL)(asset) != 0;
    }
    if (is_type(item, 0x144d776a0ULL)) return weapon_class_disabled(item);
    if (is_type(item, 0x144d77ca0ULL)) { /* BFUISoldierKitObject and instances */
        asset = lookup(item + 0x38);
        if (!is_type(asset, 0x144d54b60ULL)) return 0;
        return kit_disabled((const char *)REF(asset, 0x78), settings);
    }
    if (is_type(item, 0x144d77120ULL)) { /* BFUIVehicleKitObject and instances */
        asset = lookup(item + 0x28);
        if (!is_type(asset, 0x144d549e0ULL)) return 0;
        return vehicle_disabled(asset, settings);
    }
    return 0;
}

/* Values 1 and 2 are both forbidden. The original builders only remove 2.
 * The promotion applies at exactly three builder checks. All server and
 * unrelated callers continue to receive the unchanged native result.
 */
int restriction_hook(Object asset) {
    Restriction next = (Restriction)resolve_original((Callback)restriction_hook, 0);
    Address caller = (Address)__builtin_return_address(0);
    if (!next || next == restriction_hook) return 1;
    int result = next(asset);
    /* Modded unlock assets are not members of the game's restriction table.
     * The native predicate can treat such an asset as forbidden by default,
     * which then becomes a rule lock even though no room setting covers it.
     * Only a complete table that lists no rule for a normal unlock asset may
     * exempt it; all covered items retain their native result unchanged.
     * The type range is BFV's UnlockAssetBase hierarchy (ClassId 432..450),
     * so weapons, gadgets and other normal unlock assets share this path. */
    if (result != 0 && asset && is_type(asset, 0x144e86660ULL) &&
        rule_covers_asset(asset) == 0) return 0;
    if (result == 1 && (caller == 0x140aa4debULL || caller == 0x140aa4e70ULL ||
                        caller == 0x140aa50d4ULL)) return 2;
    return result;
}

Address infantry_loadout_hook(Object provider, Object key, Object output, Object customization,
                              unsigned char include, unsigned char remove_disabled) {
    InfantryLoadout next = (InfantryLoadout)resolve_original((Callback)infantry_loadout_hook, 0);
    Address caller = (Address)__builtin_return_address(0);
    if (!next || next == infantry_loadout_hook) return 0;
    /* An infantry request must retain forbidden items for native rejection.
     * Removing them silently permitted deployment with an empty melee slot.
     * The nested vehicle/passenger fallback uses a different caller and keeps
     * its removal flag, isolating vehicle deployment from infantry bans.
     */
    if (caller == 0x140b81a85ULL || caller == 0x140b87f4cULL ||
        caller == 0x140bd381dULL || caller == 0x1409b9ad0ULL) remove_disabled = 0;
    return next(provider, key, output, customization, include, remove_disabled);
}

Address vehicle_loadout_hook(Object provider, Object soldier, Object vehicle, Object output,
                             Object customization, unsigned char include,
                             unsigned char remove_disabled) {
    VehicleLoadout next = (VehicleLoadout)resolve_original((Callback)vehicle_loadout_hook, 0);
    Address caller = (Address)__builtin_return_address(0);
    if (!next || next == vehicle_loadout_hook) return 0;
    if (caller == 0x140b81e99ULL) remove_disabled = 1;
    /* BFV passes this flag through to the infantry fallback for passengers. */
    return next(provider, soldier, vehicle, output, customization, include, remove_disabled);
}

void roster_status_hook(Object entity) {
    RosterStatus next = (RosterStatus)resolve_original((Callback)roster_status_hook, 0);
    if (!next || next == roster_status_hook) return;
    next(entity);
    if (!entity || !roster_disabled(REF(entity, 0x90))) return;
    unsigned char locked = 1, selectable = 0;
    typedef void (*SetBool)(Object, const unsigned char *, unsigned char);
    /* Native constructor 0x140ca6970 registers property 0xeae28789
     * (LockedByRules) at D8. The native status publisher 0x140cb2e30 writes
     * rule locks there and makes B0 false without changing A8 or B8.
     * Clearing A8 hides entries in the roster instead of expressing a lock.
     * Preserve all native availability, equipped and other lock outputs.
     */
    if (REF(entity, 0xd8)) ((SetBool)0x14056e430ULL)(entity + 0xd8, &locked, 1);
    if (REF(entity, 0xb0)) ((SetBool)0x14056e430ULL)(entity + 0xb0, &selectable, 1);
}

void game_info_hook(Object provider, Object info) {
    GameInfo next = (GameInfo)resolve_original((Callback)game_info_hook, 0);
    Address caller = (Address)__builtin_return_address(0);
    if (!next || next == game_info_hook) return;
    next(provider, info);
    if (!info || caller != 0x140b2f18fULL || !tonga_session_active()) return;
    /* Only ClientGameInfoEntity's native update receives this local copy.
     * It publishes info[0] as 0x27952d4a at entity+38. In the native
     * provider it depends on the EA presence playgroundId, which TONGA does
     * not publish. Custom_Game_Prefab forwards it to client-channel property
     * 0x116cf9f9. Custom_Game_Lock_Logic uses that gate for list, slot and
     * deployment locks, including its separate land/air vehicle branches.
    * Change the input before native publication to avoid emitting false and
    * true on every update. IsAdmin (info+10 / entity+50, 0xa4b9a850), the EA
     * presence object and every server validation result remain untouched.
     * The native lock logic has a fixed vanilla class whitelist; in a
     * launcher-managed MOD session its gate would falsely reject new MOD
     * classes even when the 49 room rules are unrestricted. The roster hook
     * and native server validation still enforce the room rules there, so the
     * UI gate alone is disabled for those sessions.
     */
    info[0] = mods_loaded() ? 0 : 1;
}

/* Preserve V9's first equipment registration. Refuse this stage on a BFV
 * code layout mismatch. The existing runtime performs final hook enabling.
 */
void register_restriction_hooks(Address target, Callback callback) {
    register_hook(target, callback);
    if (*(volatile Address *)0x1409e71c0ULL != 0x8348574154415740ULL ||
        *(volatile Address *)0x140aa4cf0ULL != 0x4154415756535540ULL ||
        *(volatile Address *)0x140aa4f60ULL != 0x41575320244c894cULL ||
        *(volatile Address *)0x140cae740ULL != 0x4856415756535540ULL ||
        *(volatile Address *)0x140b2f140ULL != 0x48ec8b4857565540ULL ||
        *(volatile Address *)0x140ad3230ULL != 0x41575618245c8948ULL ||
        *(volatile Word *)0x140ca6b2eULL != 0xeae28789U ||
        *(volatile Word *)0x140ca6b49ULL != 0xd8U ||
        *(volatile Word *)0x140b29453ULL != 0x27952d4aU ||
        *(volatile unsigned char *)0x140b29477ULL != 0x38U ||
        *(volatile unsigned short *)0x140b2f18cULL != 0x50ffU ||
        *(volatile unsigned char *)0x140b2f18eULL != 0x70U ||
        !is_call(0x140aa4debULL, 0x1409e71c0ULL) ||
        !is_call(0x140aa4e70ULL, 0x1409e71c0ULL) ||
        !is_call(0x140aa50d4ULL, 0x1409e71c0ULL) ||
        !is_call(0x140b81a85ULL, 0x140aa4cf0ULL) ||
        !is_call(0x140b87f4cULL, 0x140aa4cf0ULL) ||
        !is_call(0x140bd381dULL, 0x140aa4cf0ULL) ||
        !is_call(0x1409b9ad0ULL, 0x140aa4cf0ULL) ||
        !is_call(0x140b81e99ULL, 0x140aa4f60ULL)) return;
    register_hook(0x1409e71c0ULL, (Callback)restriction_hook);
    register_hook(0x140aa4cf0ULL, (Callback)infantry_loadout_hook);
    register_hook(0x140aa4f60ULL, (Callback)vehicle_loadout_hook);
    register_hook(0x140cae740ULL, (Callback)roster_status_hook);
    register_hook(0x140ad3230ULL, (Callback)game_info_hook);
}
