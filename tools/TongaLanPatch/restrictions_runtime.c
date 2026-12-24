/* BFV build 3635338. Keep server validation and the stored loadout intact.
 * Normalize forbidden unlocks only at the native loadout-removal checks.
 * Recompute roster validity and selection after the complete native dispatch,
 * including the soldier-kit path which inlines its output setters.
 */
typedef unsigned char *Object;
typedef unsigned long long Address;
typedef unsigned int Word;
typedef int SignedWord;
typedef void (*Callback)(void);

#define REF(p, n) (*(Object *)((p) + (n)))
#define U32(p, n) (*(Word *)((p) + (n)))
#define U64(p, n) (*(Address *)((p) + (n)))

extern void register_hook(Address target, Callback callback);
extern Callback resolve_original(Callback callback, void *unused);

typedef int (*Restriction)(Object);
typedef Address (*InfantryLoadout)(Object, Object, Object, Object, unsigned char, unsigned char);
typedef Address (*VehicleLoadout)(Object, Object, Object, Object, Object, unsigned char, unsigned char);
typedef void (*RosterStatus)(Object);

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
    if (result == 1 && (caller == 0x140aa4debULL || caller == 0x140aa4e70ULL ||
                        caller == 0x140aa50d4ULL)) return 2;
    return result;
}

Address infantry_loadout_hook(Object provider, Object key, Object output, Object customization,
                              unsigned char include, unsigned char remove_disabled) {
    InfantryLoadout next = (InfantryLoadout)resolve_original((Callback)infantry_loadout_hook, 0);
    Address caller = (Address)__builtin_return_address(0);
    if (!next || next == infantry_loadout_hook) return 0;
    if (caller == 0x140b81a85ULL || caller == 0x140b87f4cULL ||
        caller == 0x140bd381dULL || caller == 0x1409b9ad0ULL) remove_disabled = 1;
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
    unsigned char allowed = 0;
    typedef void (*SetBool)(Object, const unsigned char *, unsigned char);
    /* B0 alone is already false for an equipped item. A8 must also reflect
     * restrictions so bindings which use validity receive the prohibition.
     * Ownership, equipped state and the persistent loadout remain untouched.
     */
    if (REF(entity, 0xa8)) ((SetBool)0x14056e430ULL)(entity + 0xa8, &allowed, 1);
    if (REF(entity, 0xb0)) ((SetBool)0x14056e430ULL)(entity + 0xb0, &allowed, 1);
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
}
