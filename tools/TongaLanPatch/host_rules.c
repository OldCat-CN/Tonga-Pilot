/* BFV 3635338. Stage only the typed portion of a local host request.
 * No console lines, room credentials or game-owned pointers cross threads.
 */
typedef unsigned char *Object;
typedef unsigned long long Address;
typedef void (*Callback)(void);
typedef void (*Bind)(Object);
typedef void (*Receive)(Object, Object);
typedef void (*Serialize)(Object, Object, Object);
extern void previous_registration(Address target, Callback callback);
extern void register_hook(Address target, Callback callback);
extern Callback resolve_original(Callback callback, void *unused);
extern Object json_copy(Object destination, Object source);
extern Object json_at(Object object, const char *key);
#include "gamesettings_lookup.h"

enum Kind { FLAG, FACTOR, PERCENT, TRANSPORT };
typedef struct { char key[56], group[10]; unsigned char kind; } Field;
#define FIELD(name, group, kind) { "GameSettings." name, group, kind }
static const Field fields[] = {
    FIELD("Generic_EnableAssaultKit", "classes", FLAG),
    FIELD("Generic_EnableMedicKit", "classes", FLAG),
    FIELD("Generic_EnableScoutKit", "classes", FLAG),
    FIELD("Generic_EnableSupportKit", "classes", FLAG),
    FIELD("Generic_EnableAmmoSupplyGadgets", "gadgets", FLAG),
    FIELD("Generic_EnableAntiInfantryLaunchers", "gadgets", FLAG),
    FIELD("Generic_EnableAntiVehicleLaunchers", "gadgets", FLAG),
    FIELD("Generic_EnableBuildTools", "gadgets", FLAG),
    FIELD("Generic_EnableHandGranades", "gadgets", FLAG),
    FIELD("Generic_EnableReinforcementGadget", "gadgets", FLAG),
    FIELD("Generic_EnableHealingSupplyGadget", "gadgets", FLAG),
    FIELD("Generic_EnableSelfHealGadgets", "gadgets", FLAG),
    FIELD("Generic_EnableKillCam", "other", FLAG),
    FIELD("Generic_EnableAimAssistSlowdown", "other", FLAG),
    FIELD("Generic_EnableAimAssistRotation", "other", FLAG),
    FIELD("EnableNametags", "other", FLAG),
    FIELD("EnableHUD", "other", FLAG),
    FIELD("EnableMinimap", "other", FLAG),
    FIELD("EnableFriendlyFire", "other", FLAG),
    FIELD("Generic_Enable3pVehicleCamera", "other", FLAG),
    FIELD("Generic_EnableForceReloadWholeMags", "other", FLAG),
    FIELD("Squad_EnableOnlySquadLeaderSpawn", "other", FLAG),
    FIELD("EnableCompass", "other", FLAG),
    FIELD("Generic_EnableRegenerateHealth", "other", FLAG),
    FIELD("Generic_TicketCountScale", "rules", FACTOR),
    FIELD("Generic_RoundTimeLimit", "rules", PERCENT),
    FIELD("Generic_SetVehicleRespawnTimeScale", "rules", FACTOR),
    FIELD("Generic_SetSoldierRespawnTimeScale", "rules", FACTOR),
    FIELD("Generic_SetBulletDamageScale", "rules", FACTOR),
    FIELD("Vehicle_AllowCombatLand", "vehicles", FLAG),
    FIELD("Vehicle_AllowCombatAir", "vehicles", FLAG),
    FIELD("Vehicle_AllowCombatSea", "vehicles", FLAG),
    FIELD("Generic_EnableSemiAutoRifles", "weapons", FLAG),
    FIELD("Generic_EnableSubmachineGuns", "weapons", FLAG),
    FIELD("Generic_EnableAntiMaterielRifles", "weapons", FLAG),
    FIELD("Generic_EnableHandguns", "weapons", FLAG),
    FIELD("Generic_EnableMeleeWeapons", "weapons", FLAG),
    FIELD("Generic_EnableLightMachineGuns", "weapons", FLAG),
    FIELD("Generic_EnablePistolCarbines", "weapons", FLAG),
    FIELD("Generic_EnableSingleActionRifles", "weapons", FLAG),
    FIELD("Generic_EnableBoltActionCarbines", "weapons", FLAG),
    FIELD("Generic_EnableAssaultRifles", "weapons", FLAG),
    FIELD("Generic_EnableShotguns", "weapons", FLAG),
    FIELD("Generic_EnableMediumMachineGuns", "weapons", FLAG),
    FIELD("Generic_EnableSelfLoadingRifles", "weapons", FLAG),
    FIELD("Vehicle_AllowTransportLand", "vehicles", TRANSPORT),
    FIELD("Vehicle_AllowTransportSea", "vehicles", TRANSPORT),
    FIELD("Gadgets_EnableGadgets", "", FLAG),
    FIELD("Gadgets_EnableExplosives", "", FLAG),
};
#define COUNT (sizeof(fields) / sizeof(fields[0]))
_Static_assert(COUNT == 49, "Update the host protocol with the catalog");

typedef struct { unsigned short value[COUNT]; } Snapshot;
enum Stage {
    INITIAL = 1, RECEIVED = 2, REFRESH = 4, HOST = 8,
    INITIAL_EXPORT = 16, REFRESH_EXPORT = 32
};
typedef struct { unsigned busy, ready; Snapshot rules; } Pending;
static Pending pending __attribute__((section(".tpstate")));
_Static_assert(sizeof(Pending) <= 128, "Reserved host snapshot space exceeded");

static int number(const Field *field) {
    return field->kind == FACTOR || field->kind == PERCENT;
}

/* Acquire the lock only for a bounded copy. Never call game or JSON code
 * inside it. Each server stage consumes its own bit at most once. */
static void acquire(void) {
    while (__atomic_exchange_n(&pending.busy, 1, __ATOMIC_ACQUIRE))
        __builtin_ia32_pause();
}

static void publish(const Snapshot *snapshot, int update) {
    acquire();
    if (!snapshot || (update && !(pending.ready & HOST))) {
        pending.ready = 0;
    } else {
        unsigned startup = INITIAL | INITIAL_EXPORT;
        unsigned initial = update ? pending.ready & startup : startup;
        pending.ready = HOST | initial | RECEIVED | REFRESH | REFRESH_EXPORT;
        for (unsigned i = 0; i < COUNT; i++) pending.rules.value[i] = snapshot->value[i];
    }
    __atomic_store_n(&pending.busy, 0, __ATOMIC_RELEASE);
}

static int take(Snapshot *snapshot, unsigned stage) {
    acquire();
    unsigned ready = pending.ready & stage;
    pending.ready &= ~stage;
    if (ready)
        for (unsigned i = 0; i < COUNT; i++) snapshot->value[i] = pending.rules.value[i];
    __atomic_store_n(&pending.busy, 0, __ATOMIC_RELEASE);
    return ready != 0;
}

/* MSVC's string owns either an inline buffer or a heap buffer. Keep the
 * JSON boundary compatible with TONGA's existing string-scalar requests. */
static const char *request_text(Object value, Address *length) {
    if (!value || *value != 3) return 0;
    Object text = *(Object *)(value + 8);
    if (!text) return 0;
    *length = *(Address *)(text + 16);
    return *(Address *)(text + 24) < 16 ? (const char *)text : *(const char **)text;
}

static int request_integer(Object item, unsigned limit, unsigned short *value) {
    Address length = 0;
    const char *text = request_text(item, &length);
    if (!text || length < 1 || length > 3) return 0;
    unsigned number = 0;
    for (Address i = 0; i < length; i++) {
        if (text[i] < '0' || text[i] > '9') return 0;
        number = number * 10 + (unsigned)(text[i] - '0');
    }
    if (number > limit) return 0;
    *value = (unsigned short)number;
    return 1;
}

static int read_request(Object root, Snapshot *snapshot, int update) {
    if (!root || *root != 1) return 0;
    Object command = json_at(root, "command");
    Address length = 0;
    const char *text = request_text(command, &length);
    if (!text || length != (update ? 14 : 6) ||
        compare_key(text, update ? "serversettings" : "server")) return 0;
    Object rules = json_at(root, "m_TPRulesV1");
    if (!rules || *rules != 1) return 0;
    for (unsigned i = 0; i < COUNT; i++) {
        const Field *field = fields + i;
        Object item = json_at(rules, field->key);
        if (!item) return 0;
        if (*item == 3) {
            unsigned limit = number(field) ? (field->kind == PERCENT ? 500u : 300u) : 1u;
            if (!request_integer(item, limit, &snapshot->value[i])) return 0;
            continue;
        }
        /* Accept older typed drafts when the native parser accepts them.
         * The launcher always emits strings, never JSON false. */
        if (number(field)) {
            unsigned limit = field->kind == PERCENT ? 500u : 300u;
            if (*item == 7) {
                double percent = *(double *)(item + 8);
                if (!(percent >= 0 && percent <= limit) || (unsigned)percent != percent) return 0;
                snapshot->value[i] = (unsigned short)percent;
            } else {
                if (*item != 5 && *item != 6) return 0;
                Address percent = *(Address *)(item + 8);
                if (percent > limit) return 0;
                snapshot->value[i] = (unsigned short)percent;
            }
        } else {
            if (*item != 4 || item[8] > 1) return 0;
            snapshot->value[i] = item[8];
        }
    }
    return 1;
}

/* The two local server/client dispatch branches both copy a JSON object.
 * An older launcher, a client join or an invalid snapshot clears any draft. */
Object capture_room(Object destination, Object source) {
    Object result = json_copy(destination, source);
    Snapshot snapshot;
    publish(read_request(destination, &snapshot, 0) ? &snapshot : 0, 0);
    return result;
}

Object capture_update(Object destination, Object source) {
    Object result = json_copy(destination, source);
    Snapshot snapshot;
    publish(read_request(destination, &snapshot, 1) ? &snapshot : 0, 1);
    return result;
}

/* Non-owning arguments to BFV's synchronous per-setting override. The
 * callee copies the source label, reads the name and consumes a typed
 * absolute value. Its database defaults and allocation lifetime stay native. */
typedef struct { const char *begin, *end, *limit; Address allocator; } Text;
typedef struct { Address kind; Text label; } Source;
typedef struct {
    Text name, context;
    Address type;
    union { float scale; unsigned enabled; } value;
    unsigned operation;
    unsigned char reserved[0x48];
} Override;
_Static_assert(sizeof(Override) == 0x98, "Unexpected native setting size");
typedef void (*SetRule)(Object, const Source *, const Override *);

static Text view(const char *name) {
    const char *end = name;
    while (*end) ++end;
    return (Text){name, end, end + 1, 0};
}

static Object location(const Field *field) {
    return find_value(number(field) ? 0x1446690a8ULL : 0x1446690e0ULL, field->key);
}

static void apply_snapshot(Object container, const Snapshot *snapshot) {
    Source source = {0, view("Tonga-Pilot")};
    Override rule = {0};
    rule.context = view("");
    for (unsigned i = 0; i < COUNT; i++) {
        const Field *field = fields + i;
        if (!location(field)) continue;
        rule.name = view(field->key + sizeof("GameSettings.") - 1);
        if (number(field)) {
            rule.type = 2;
            rule.value.scale = (float)snapshot->value[i];
            if (field->kind == FACTOR) rule.value.scale /= 100.0f;
        } else {
            rule.type = 0;
            rule.value.enabled = snapshot->value[i];
        }
        ((SetRule)0x1409de9c0ULL)(container, &source, &rule);
    }
}

static void apply_pending(Object container, unsigned stage) {
    Snapshot snapshot;
    if (take(&snapshot, stage) && container &&
        container == *(Object volatile *)0x144669000ULL && *(Address *)container == 0x143652890ULL)
        apply_snapshot(container, &snapshot);
}

/* BFV can receive defaults after initial binding. Run the override after
 * the original server import and before the native settings-received event.
 * The client uses the same importer with a different call site. */
void receive_host_rules(Object container, Object batch) {
    Receive next = (Receive)resolve_original((Callback)receive_host_rules, 0);
    if (!next || next == receive_host_rules) return;
    Address caller = (Address)__builtin_return_address(0);
    next(container, batch);
    if (caller == 0x140dcfd82ULL) apply_pending(container, RECEIVED);
}

void bind_host_rules(Object binder) {
    Bind next = (Bind)resolve_original((Callback)bind_host_rules, 0);
    if (!next || next == bind_host_rules) return;
    Address caller = (Address)__builtin_return_address(0);
    if (caller == 0x140e319eeULL || caller == 0x140e3e432ULL)
        apply_pending(*(Object volatile *)0x144669000ULL, caller == 0x140e319eeULL ? INITIAL : REFRESH);
    next(binder);
}

/* The server caches a full native batch before the initial binder runs.
 * Refresh builds another full batch, then uses it to derive the delta.
 * Leave the client-side serializer and BFV's send/lifecycle gates alone. */
void export_host_rules(Object layout, Object allocator, Object output) {
    Serialize next = (Serialize)resolve_original((Callback)export_host_rules, 0);
    if (!next || next == export_host_rules) return;
    Address caller = (Address)__builtin_return_address(0);
    if (caller == 0x140e31c1eULL || caller == 0x140e3df58ULL)
        apply_pending(*(Object volatile *)0x144669000ULL,
                      caller == 0x140e31c1eULL ? INITIAL_EXPORT : REFRESH_EXPORT);
    next(layout, allocator, output);
}

static int calls(Address after, Address target) {
    return *(unsigned char *)(after - 5) == 0xe8 && after + *(int *)(after - 4) == target;
}

void register_host_rules(Address target, Callback callback) {
    previous_registration(target, callback);
    if (*(Address *)0x1409e3ba0ULL != 0x83485708245c8948ULL ||
        *(Address *)0x1409de9c0ULL != 0x5756551024548948ULL ||
        *(Address *)0x1409d9da0ULL != 0x5441575655c48b48ULL ||
        !calls(0x140dcfd82ULL, 0x1409d9da0ULL) ||
        !calls(0x140e319eeULL, 0x1409e3ba0ULL) ||
        !calls(0x140e3e432ULL, 0x1409e3ba0ULL) ||
        !calls(0x1409e3bb2ULL, 0x1409e3ca0ULL) ||
        !calls(0x140dd15deULL, 0x1409de9c0ULL)) return;
    register_hook(0x1409e3ba0ULL, (Callback)bind_host_rules);
    register_hook(0x1409d9da0ULL, (Callback)receive_host_rules);
    if (*(Address *)0x1409e3850ULL != 0x5741564157c48b48ULL ||
        !calls(0x140e31c1eULL, 0x1409e3850ULL) ||
        !calls(0x140e3df58ULL, 0x1409e3850ULL)) return;
    register_hook(0x1409e3850ULL, (Callback)export_host_rules);
}

static void emit_flag(Object category, const char *key, unsigned char value) {
    Object item = json_at(category, key);
    if (!item) return;
    *item = 4;
    *(Address *)(item + 8) = value != 0;
}

/* Build each category before looking up a sibling. A missing bool is not
 * false. A single transport switch represents two independent game nodes. */
Object read_host_rules(Object destination, Object root) {
    Object settings = json_at(root, "settings");
    Object official = settings ? json_at(settings, "official") : 0;
    int transport = -1;
    for (unsigned i = 0; official && i < COUNT; i++) {
        const Field *field = fields + i;
        if (!field->group[0]) continue;
        Object value = location(field);
        if (!value) continue;
        Object category = json_at(official, field->group);
        if (!category) continue;
        const char *name = field->key + sizeof("GameSettings.") - 1;
        if (number(field)) {
            Object item = json_at(category, name);
            if (!item) continue;
            *item = 7;
            *(double *)(item + 8) = (double)*(float *)value;
        } else if (field->kind == TRANSPORT) {
            if (transport == (*value != 0)) emit_flag(category, "Vehicle_AllowTransport", *value);
            transport = *value != 0;
        } else {
            emit_flag(category, name, *value);
            if (!compare_key(name, "Generic_EnableHandGranades")) {
                category = json_at(official, "weapons");
                if (category) emit_flag(category, name, *value);
            }
        }
    }
    return json_copy(destination, root);
}
