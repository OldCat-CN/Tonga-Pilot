/* Server-only PlayerManager extension for the three Dakar playlists.
 * The server simulation thread owns the level, player manager and roster.
 * Never cache an entity or player across calls. No Lua-provided pointers.
 */
typedef unsigned char *Object;
typedef unsigned long long Address;
typedef void (*Action)(Object);
typedef void (*PlayerAction)(Object, Object);
typedef struct { const char *name; int (*call)(Object); } Method;
typedef struct { Object player; unsigned char data[32]; } Created;
typedef struct {
    int status, players, bots, target, flags;
    int skip, threshold, seconds, remaining;
} Result;
#define AT(type, p, offset) (*(type *)((Object)(p) + (offset)))
#define PTR(p, offset) AT(Object, p, offset)
#define ACTIVE 0x01
#define READY 0x02
#define STARTED 0x08
#define TIMING 0x04
#define SKIPPED 0x40
#define LISTENING 0x10
#define WARMUP 0x20
#define PLAYER_MESSAGES 0xf3c93dd3u
#define ROOM_LIMIT 60

extern void register_methods(Object, const char *, const Method *);
extern void server_only(Object, const char *);
extern int check_integer(Object, int);
extern void push_integer(Object, int);
extern Created *created_begin, *created_end;
extern Object created_manager;

#ifndef FIRESTORM_TEST
#define SERVER PTR(0x144769960ULL, 0)
#define LISTENER_TABLE ((Object)0x143612fa8ULL)
#define ENTITY_TABLE ((Object)0x143612e60ULL)
#define ENTER ((Action)0x1405bcc50ULL)
#define LEAVE ((Action)0x1405be4a0ULL)
#define PRUNE ((Action)0x140877a70ULL)
#define ENROLL ((PlayerAction)0x14086fab0ULL)
#define WITHDRAW ((PlayerAction)0x140871720ULL)
#define EVALUATE ((Action)0x140871040ULL)
#define TIMER ((void (*)(Object, int))0x1408788c0ULL)
/* Read the same bound properties as the native Dakar roster evaluation. */
static Object property(Object entity, int offset) {
    Object type = (Object)(offset == 0xf8 ? 0x144bd9c00ULL : 0x144bd9ab0ULL);
    return ((Object (*)(Object, Object))0x140569f30ULL)(entity + offset, type);
}
static int supported(void) {
    return PTR(LISTENER_TABLE, 0) == (Object)0x140876a20ULL &&
        PTR(ENTITY_TABLE, 0) == (Object)0x140873290ULL &&
        AT(Address, ENROLL, 0) == 0x8348574156415740ULL &&
        AT(Address, WITHDRAW, 0) == 0xc74830ec83485740ULL &&
        AT(Address, PRUNE, 0) == 0xc74830ec83485641ULL &&
        AT(Address, EVALUATE, 0) == 0x83485708245c8948ULL &&
        AT(Address, TIMER, 0) == 0x83485708245c8948ULL &&
        AT(unsigned, 0x140569f68ULL, 0) == 0x08418b48u;
}
static int disabled(void) {
    Object root = PTR(0x1443d90f8ULL, 0);
    if (!root) return 0;
    Object settings = ((Object (*)(Object, Object))0x14058db10ULL)(root, (Object)0x144e651d0ULL);
    return settings && settings[0x116]; /* Game.DisablePreRound */
}
#endif

static int equal(const char *a, const char *b) {
    if (!a) return 0;
    while (*a && *a == *b) { ++a; ++b; }
    return *a == *b;
}

/* Same server level attributes as Game:GetGameMode(). */
static int dakar(Object level) {
    Object pairs = PTR(level, 0x30);
    if (!pairs) return 0;
    unsigned n = AT(unsigned, pairs, -4);
    if (n > 1024) return 0;
    for (unsigned i = 0; i < n; ++i, pairs += 16) {
        if (!equal((const char *)PTR(pairs, 0), "GameMode")) continue;
        const char *name = (const char *)PTR(pairs, 8);
        return equal(name, "DakarSolo0") || equal(name, "DakarDuo0") || equal(name, "DakarSquad0");
    }
    return 0;
}

/* Dakar is a logic entity. Tonga's spatial EntityIterator does not cover
 * its constructor. Look up its live subscription under the dispatcher's
 * own registry lock. Skip pending removals and inactive instances. */
typedef struct { Object warmup, area, flight; unsigned budget; } Listeners;
#define AREA_TABLE ((Object)0x143655358ULL)
#define FLIGHT_TABLE ((Object)0x143612970ULL)
static void find_listener(Object node, unsigned depth, Listeners *out) {
    if (!node || !depth || !out->budget) return;
    --out->budget;
    Object listener = PTR(node, 0x20);
    if (!(AT(unsigned, node, 0x2c) & 0x80000000u) &&
        AT(unsigned, node, 0x28) == PLAYER_MESSAGES && listener) {
        Object table = PTR(listener, 0);
        if (table == LISTENER_TABLE && !out->warmup) {
            Object entity = listener - 0x58;
            if (PTR(entity, 0) == ENTITY_TABLE &&
                (entity[0xd8] & (ACTIVE | LISTENING | WARMUP)) == (ACTIVE | LISTENING | WARMUP))
                out->warmup = entity;
        } else if (table == (Object)0x143655518ULL && PTR(listener, -0x1b8) == AREA_TABLE) {
            out->area = listener - 0x1b8;
        } else if (table == (Object)0x143612b18ULL && PTR(listener, -0x148) == FLIGHT_TABLE) {
            out->flight = listener - 0x148;
        }
    }
    find_listener(PTR(node, 8), depth - 1, out);
    find_listener(PTR(node, 0), depth - 1, out);
}

static Listeners listeners(Object dispatcher) {
    Listeners result = {0, 0, 0, 1024};
    ENTER(dispatcher + 0x40);
    Object node = PTR(dispatcher, 0x98);
    for (int i = 0; node && i < 48; ++i) {
        int key = AT(int, node, 0x20);
        if (key == (int)PLAYER_MESSAGES) {
            find_listener(PTR(node, 0x40), 32, &result);
            break;
        }
        node = PTR(node, key < (int)PLAYER_MESSAGES ? 0 : 8);
    }
    LEAVE(dispatcher + 0x40);
    return result;
}

/* Each BFV weak reference points at the player's base subobject (+8). */
static int count(Object entity, Object player) {
    Object *first = AT(Object *, entity, 0xa0), *last = AT(Object *, entity, 0xa8);
    Address bytes = (Address)last - (Address)first;
    if (bytes > 256 * sizeof(Object) || bytes % sizeof(Object) || (bytes && !first)) return -1;
    if (!player) return (int)(bytes / sizeof(Object));
    for (; first != last; ++first)
        if (*first && PTR(*first, 0) == player + 8) return 1;
    return 0;
}

static Result sync_round(int requested) {
    Result out = {0};
    if (!supported()) { out.status = -1; return out; }
    Object server = SERVER;
    if (!server || !PTR(server, 0x30) || !dakar(PTR(server, 0x30))) return out;
    Object manager = PTR(server, 0x60), dispatcher = PTR(server, 0x10);
    if (!manager || !dispatcher) return out;
    Object entity = listeners(dispatcher).warmup;
    if (!entity || count(entity, 0) < 0) return out;
    int allow = requested == 1 && disabled();
    out.status = allow ? 1 : (requested == 1 ? -2 : 2);
    Object *first = AT(Object *, manager, 0x2b0), *last = AT(Object *, manager, 0x2b8);
    Address length = (Address)last - (Address)first;
    if (!first || length > 256 * sizeof(Object) || length % sizeof(Object)) return (Result){0};
    int target = AT(int, entity, 0xc0);
    if (target < 0 || target > 256) return (Result){0};
    /* Only the current manager's own CreatePlayer records are eligible.
     * A pending DeletePlayer must not help a room reach the threshold. */
    Address span = (Address)created_end - (Address)created_begin;
    if (manager == created_manager && created_begin &&
        span <= 256 * sizeof(Created) && !(span % sizeof(Created))) {
        PRUNE(entity);
        for (Created *it = created_begin; it != created_end; ++it) {
            Object player = it->player;
            if (!player) continue;
            Object *slot = first;
            while (slot != last && *slot != player) ++slot;
            if (slot == last) continue;
            int included = count(entity, player);
            if (included < 0) return (Result){0};
            if (!allow || ((Object)it)[0x24] || player[0x1c3a]) {
                if (included) WITHDRAW(entity, player);
                continue;
            }
            if (!included) ENROLL(entity, player);
            if (count(entity, player) == 1) ++out.bots;
        }
    }
    out.players = count(entity, 0);
    if (out.players < 0) return (Result){0};
    /* BFV may supply a 64-player map default for a 60-seat Tonga room.
     * Keep smaller map targets and only apply the capacity correction after
     * the effective roster fills the room. */
    if (allow && out.bots && target > ROOM_LIMIT && out.players >= ROOM_LIMIT)
        AT(int, entity, 0xc0) = target = ROOM_LIMIT;
    out.target = target;
    Object enabled = property(entity, 0xf8);
    Object threshold = property(entity, 0x108), seconds = property(entity, 0x118);
    out.skip = enabled && *enabled;
    out.threshold = threshold ? AT(int, threshold, 0) : -1;
    out.seconds = seconds ? AT(int, seconds, 0) : -1;
    /* A full Bot roster is a valid warmup roster by itself. The game does
     * not need a real online player as an anchor once the room policy and
     * player count have been confirmed. */
    int eligible = allow && out.bots && out.players >= target;
    int full = out.players == ROOM_LIMIT && out.threshold > ROOM_LIMIT && out.threshold <= 64;
    int can_skip = out.skip && out.threshold >= 0 && (out.players >= out.threshold || full);
    /* BFV only emits its start events once. Re-enter when late arrivals
     * reach the separate skip threshold, including a late property change. */
    if (eligible && (!(entity[0xd8] & STARTED) ||
            (can_skip && !(entity[0xd8] & SKIPPED) && (entity[0xd8] & TIMING)))) {
        /* Supply this room's readiness only for the native evaluation.
         * BFV owns the timer, its events, network state and cancellation. */
        unsigned char ready = entity[0xd8] & READY;
        entity[0xd8] |= READY;
        EVALUATE(entity);
        entity[0xd8] = (entity[0xd8] & ~READY) | ready;
        /* A map can request 64 seats in a 60-seat room. Never edit a
         * shared map property or extend an existing countdown. */
        if (can_skip && full && out.seconds >= 0 && out.seconds <= 600 &&
            (entity[0xd8] & (STARTED | TIMING | WARMUP | SKIPPED)) == (STARTED | TIMING | WARMUP) &&
            AT(float, entity, 0xd0) > (float)out.seconds) {
            entity[0xd8] |= SKIPPED;
            TIMER(entity, out.seconds);
        }
    }
    out.flags = entity[0xd8];
    float left = AT(float, entity, 0xd0);
    out.remaining = left > 0 && left <= 3600 ? (int)left : 0;
    return out;
}

static int sync_lua(Object state) {
    server_only(state, "PlayerManager.SyncFirestormPreRound");
    Result result = sync_round(check_integer(state, 1));
    push_integer(state, result.status);
    push_integer(state, result.players);
    push_integer(state, result.bots);
    push_integer(state, result.target);
    push_integer(state, (result.flags & STARTED) != 0);
    push_integer(state, result.skip);
    push_integer(state, result.threshold);
    push_integer(state, result.seconds);
    push_integer(state, result.remaining);
    push_integer(state, (result.flags & SKIPPED) != 0);
    return 10;
}

/* Use the game's typed property readers with the current entity's binding
 * context. PlaneCurrentPosition is a LinearTransform, not a Vec3. */
#ifndef FIRESTORM_TEST
static Object bound(Object entity, Address getter, Address type) {
    Address context[4] = {0}, ref[2] = {0};
    if (!PTR(entity, 0x20) || !PTR(entity, 0x28)) return 0;
    ((void (*)(Object, Address *))0x141b965d0ULL)(PTR(entity, 0x20), context);
    ((void (*)(Object, Address *, Address *))getter)(PTR(entity, 0x28), ref, context);
    return ((Object (*)(Address *, Address))0x140569f30ULL)(ref, type);
}
static int telemetry_supported(void) {
    return AT(Address, 0x1409ebb53ULL, 0) == 0x4902c697fe058d48ULL &&
        AT(Address, 0x14086af6aULL, 0) == 0x4902da79ff058d48ULL &&
        AT(Address, 0x1407dfff0ULL, 0) == 0x0b08e0fc08578418bULL &&
        AT(Address, 0x1409f8492ULL, 0) == 0xba000000037843c7ULL &&
        AT(Address, 0x14179d6c0ULL, 0) == 0x0ff20a7400287980ULL &&
        AT(Address, 0x141b965d0ULL, 0) == 0x418b20ec83485340ULL &&
        AT(unsigned, 0x14329b981ULL, 0) == 0x40eb68e7u &&
        AT(unsigned, 0x143225e71ULL, 0) == 0x56f74293u &&
        AT(unsigned, 0x1432264beULL, 0) == 0xf610c56au &&
        AT(unsigned, 0x14322646eULL, 0) == 0xc67c0025u &&
        AT(unsigned, 0x14322641eULL, 0) == 0xcf3faf03u;
}
#define GAME_TIME ((float (*)(Object))0x14179d6c0ULL)
#endif

static int dm(Object p, int offset) {
    float v = AT(float, p, offset);
    return v >= -32000 && v <= 32000 ? (int)(v * 10) : -999999;
}

/* Fixed tuple, in decimetres. Do not expose a future unannounced target,
 * engine addresses, player data or an editable interface to Lua. */
static int read_lua(Object state) {
    server_only(state, "PlayerManager.ReadFirestorm");
    Object server = SERVER;
    if (!supported() || !telemetry_supported() || !server || !PTR(server, 0x10) ||
        !PTR(server, 0x30) || !dakar(PTR(server, 0x30))) return 0;
    Listeners found = listeners(PTR(server, 0x10));
    Object area = found.area, plane = found.flight;
    int v[18] = {0};
    v[2] = -1;
    if (area && AT(unsigned, area, 0x78) >= 2 && AT(unsigned, area, 0x78) <= 4) {
        v[0] = AT(int, area, 0x78);
        v[1] = AT(int, area, 0x80);
        Object clock = PTR(server, 0x28);
        if (clock && v[0] != 4) {
            float left = AT(float, area, 0x7c) - GAME_TIME(clock);
            if (left >= 0 && left <= 3600) v[2] = (int)left;
        }
        Object announce = bound(area, 0x14329b960ULL, 0x144bd9c00ULL);
        v[3] = announce && *announce;
        v[4] = dm(area, 0x40);
        v[5] = dm(area, 0x48);
        v[6] = dm(area, 0x64);
        if (v[3] || v[0] >= 3) {
            v[7] = dm(area, 0x50);
            v[8] = dm(area, 0x58);
            v[9] = dm(area, 0x68);
        }
    }
    if (plane) {
        Object active = bound(plane, 0x143225e50ULL, 0x144bd9c00ULL);
        if (active && *active) {
            v[10] = 1;
            Object start = bound(plane, 0x1432264a0ULL, 0x1443c82c0ULL);
            Object end = bound(plane, 0x143226450ULL, 0x1443c82c0ULL);
            Object pos = bound(plane, 0x143226400ULL, 0x1443c8550ULL);
            if (start && end && pos) {
                v[11] = dm(start, 0); v[12] = dm(start, 8);
                v[13] = dm(end, 0); v[14] = dm(end, 8);
                v[15] = dm(pos, 0x30); v[16] = dm(pos, 0x34); v[17] = dm(pos, 0x38);
            }
        }
    }
    for (int i = 0; i < 18; ++i) push_integer(state, v[i]);
    return 18;
}

/* Use the same typed Lua handles and generation checks as soldier.player
 * and entity.isValid. No IDs, slot choices, coordinates or addresses from Lua. */
typedef struct { Object entity; Address generation; } EntityRef;
extern Object check_userdata(Object, int, const char *);
extern void check_entity(EntityRef *, Object, int);
extern Object entity_mutex(void);
extern int lock_registry(Object);
extern int unlock_registry(Object);
extern Object resolve_entity(const EntityRef *);

#define LOOT_TABLE ((Object)0x143654b28ULL)
#define VEST_TABLE ((Object)0x143702ec0ULL)
#define SOLDIER_TABLE ((Object)0x143a62638ULL)
#define WEAPON_TABLE ((Object)0x143702328ULL)
typedef struct { float x, y, z, w; } Vec;
typedef struct { Vec right, up, forward, position; } Transform;

#ifndef FIRESTORM_TEST
static int pickup_supported(void) {
    return PTR(LOOT_TABLE, 0) == (Object)0x1409f0d10ULL &&
        PTR(VEST_TABLE, 0) == (Object)0x140d78f10ULL &&
        PTR(SOLDIER_TABLE, 0) == (Object)0x140df79d0ULL &&
        PTR(WEAPON_TABLE, 0x50) == (Object)0x140d7d040ULL &&
        AT(Address, 0x140d7d040ULL, 0) == 0x5541544157565540ULL &&
        AT(Address, 0x1409f29fcULL, 0) == 0x4cfffffe488d8d48ULL &&
        AT(Address, 0x1409edff0ULL, 0) == 0x00031b840fd28548ULL &&
        AT(Address, 0x1409ee12eULL, 0) == 0x0f00000001c1b980ULL &&
        AT(Address, 0x1409ee1adULL, 0) == 0x3c840fc0844050ffULL &&
        AT(Address, 0x1409ee2eeULL, 0) == 0x8b4c5050ff018b48ULL &&
        AT(Address, 0x1409f0cc0ULL, 0) == 0x08c1834870498b48ULL &&
        AT(Address, 0x142099505ULL, 0) == 0x4800001d68998b48ULL &&
        AT(Address, 0x1417c0420ULL, 0) == 0x49b60f4140498b4cULL &&
        AT(Address, 0x1417c5290ULL, 0) == 0x4856415755c48b48ULL &&
        AT(Address, 0x14185e880ULL, 0) == 0x74c9854898498b48ULL &&
        AT(Address, 0x1420e77c0ULL, 0) == 0x4800000350898b48ULL &&
        AT(Address, 0x141ec60f0ULL, 0) == 0x8b4820ec83485340ULL;
}

static int live_soldier(Object soldier) {
    typedef unsigned char (*Query)(Object);
    return PTR(soldier, 0x350) && PTR(soldier, 0x178) && PTR(soldier, 0xc80) &&
        ((Query)0x14185e880ULL)(soldier + 0x3b8) && !((Query)0x1420e77c0ULL)(soldier);
}

static int visible(Object soldier, Object loot) {
    /* Same transforms, pose and sight flags as the server's raycast API.
     * Stop just short of the pickup's own collision. */
    typedef void (*ReadTransform)(Object, Transform *);
    typedef void (*Raycast)(Object, const char *, int, Vec *, Vec *, Vec *, int, Object, float);
    Object world = PTR(0x144769968ULL, 0);
    if (!world || !PTR(soldier, 0x40) || !PTR(loot, 0x40)) return -6;
    _Alignas(16) Transform body, item;
    ((ReadTransform)0x1417c0420ULL)(soldier, &body);
    ((ReadTransform)0x1417c0420ULL)(loot, &item);
    Vec *a = &body.position, *b = &item.position;
    float dx = b->x - a->x, dz = b->z - a->z, dy = b->y - a->y;
    float flat = dx*dx + dz*dz;
    if (!(flat >= 0.04f && flat + dy*dy <= 9.0f)) return -5;
    int pose = ((int (*)(Object))0x141ec60f0ULL)(PTR(soldier, 0x178));
    a->y += pose == 2 ? 0.3f : pose == 1 ? 1.0f : 1.6f;
    dy = b->y - a->y;
    float length = __builtin_sqrtf(flat + dy*dy);
    if (!(length > 0.25f && length <= 3.0f)) return -5;
    float margin = 0.20f / length;
    b->x -= dx*margin;
    b->y -= dy*margin;
    b->z -= dz*margin;
    a->w = b->w = 0;
    _Alignas(16) Vec hit[4] = {0};
    hit[3].x = 2;
    ((Raycast)0x1417c5290ULL)(world, "TongaRaycast", 1, a, b, hit, 0xb5, 0, 0);
    return hit[3].x > 1.0f ? 1 : -6;
}

/* BFV's single-item server transaction. Using the same object as owner and
 * selected pickup excludes the separate group-management operation. The
 * engine owns acceptance, transfers, slot selection and world replication. */
static void request_pickup(Object loot, Object soldier) {
    ((void (*)(Object, Object, Object, int))0x1409edff0ULL)(loot, soldier, loot, -1);
}
#endif

static int current_bot(Object manager, Object handle) {
    if (!manager || manager != created_manager || !handle || !created_begin) return 0;
    Object player = PTR(handle, 8), soldier = PTR(handle, 0);
    if (!player || !soldier) return 0;
    Address span = (Address)created_end - (Address)created_begin;
    if (span > 256 * sizeof(Created) || span % sizeof(Created)) return 0;
    Created *it = created_begin;
    while (it != created_end && it->player != player) ++it;
    if (it == created_end || ((Object)it)[0x24]) return 0;
    Object *first = AT(Object *, manager, 0x2b0), *last = AT(Object *, manager, 0x2b8);
    span = (Address)last - (Address)first;
    if (!first || span > 256 * sizeof(Object) || span % sizeof(Object)) return 0;
    while (first != last && *first != player) ++first;
    return first != last && !player[0x1c3a] &&
        AT(int, player, 0x1d60) == AT(int, handle, 0x10) && PTR(player, 0x1d68) == soldier &&
        PTR(soldier, 0) == SOLDIER_TABLE && PTR(soldier, 0x428) == player && live_soldier(soldier);
}

static int inspect_pickup(Object handle, const EntityRef *reference) {
    if (!supported() || !pickup_supported()) return -1;
    Object server = SERVER;
    if (!server || !PTR(server, 0x30) || !dakar(PTR(server, 0x30)) || !PTR(server, 0x10)) return -2;
    if (handle) {
        Listeners found = listeners(PTR(server, 0x10));
        if (found.warmup || !found.area || AT(unsigned, found.area, 0x78) < 2 ||
            AT(unsigned, found.area, 0x78) > 4) return -2;
        if (!current_bot(PTR(server, 0x60), handle)) return -3;
    }
    Object mutex = entity_mutex();
    if (!mutex || lock_registry(mutex)) return -4;
    Object loot = resolve_entity(reference);
    unlock_registry(mutex);
    /* The simulation thread owns both objects. Never call game logic under
     * the registry lock, and never touch loot after the transaction. */
    if (!loot || (PTR(loot, 0) != LOOT_TABLE && PTR(loot, 0) != VEST_TABLE) ||
        PTR(loot, 0x1a8) != (Object)0x143654dd8ULL ||
        PTR(loot, 0x1b8) != (Object)0x143654de0ULL || !loot[0x1c1]) return -4;
    Object kind = PTR(loot, 0x218);
    if (!kind || !PTR(kind, 0) || !PTR(kind, 8)) return -7;
    Object data = PTR(kind, 8);
    if (AT(unsigned, data, 0x118) >= 10 || data[0x181] || !data[0xef] ||
        ((Object (*)(Object))PTR(PTR(kind, 0), 0))(kind) == (Object)0x144cd61e0ULL) return -7;
    if (PTR(kind, 0) == WEAPON_TABLE) {
        /* The mesh may outlive the weapon. BFV's weapon selector needs a
         * live unlock entry, even if its ammunition count is zero. */
        Object first = PTR(kind, 0x28), end = PTR(kind, 0x30);
        Address span = (Address)end - (Address)first;
        if (!first || span > 64 * 0xd8 || span % 0xd8) return -8;
        while (first != end && !PTR(first, 8)) first += 0xd8;
        if (first == end) return -8;
    }
    if (!handle) return 1;
    Object soldier = PTR(handle, 0);
    int status = visible(soldier, loot);
    if (status != 1) return status;
    request_pickup(loot, soldier);
    return 1; /* dispatched, never a receipt */
}

static int pickup_lua(Object state) {
    server_only(state, "PlayerManager.TryFirestormPickup");
    Object soldier = check_userdata(state, 1, "ServerSoldierEntity");
    EntityRef ref;
    check_entity(&ref, state, 2);
    push_integer(state, soldier ? inspect_pickup(soldier, &ref) : -3);
    return 1;
}

static int inspect_lua(Object state) {
    server_only(state, "PlayerManager.ReadFirestormLoot");
    EntityRef ref;
    check_entity(&ref, state, 1);
    push_integer(state, inspect_pickup(0, &ref));
    return 1;
}

void register_firestorm(Object state, const char *name, const Method *original) {
    Method methods[15];
    for (int i = 0; i < 10; ++i) methods[i] = original[i];
    methods[10] = (Method){"SyncFirestormPreRound", sync_lua};
    methods[11] = (Method){"ReadFirestorm", read_lua};
    methods[12] = (Method){"TryFirestormPickup", pickup_lua};
    methods[13] = (Method){"ReadFirestormLoot", inspect_lua};
    methods[14] = (Method){0};
    register_methods(state, name, methods);
}
