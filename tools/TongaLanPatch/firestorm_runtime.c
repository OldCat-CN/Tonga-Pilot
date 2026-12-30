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
     * Keep smaller map targets, and never lower the target to the number
     * of connected humans. Only a full room can use the capacity correction. */
    if (allow && out.bots && out.players > out.bots && target > ROOM_LIMIT && out.players >= ROOM_LIMIT)
        AT(int, entity, 0xc0) = target = ROOM_LIMIT;
    out.target = target;
    Object enabled = property(entity, 0xf8);
    Object threshold = property(entity, 0x108), seconds = property(entity, 0x118);
    out.skip = enabled && *enabled;
    out.threshold = threshold ? AT(int, threshold, 0) : -1;
    out.seconds = seconds ? AT(int, seconds, 0) : -1;
    int eligible = allow && out.bots && out.players > out.bots && out.players >= target;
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

void register_firestorm(Object state, const char *name, const Method *original) {
    Method methods[13];
    for (int i = 0; i < 10; ++i) methods[i] = original[i];
    methods[10] = (Method){"SyncFirestormPreRound", sync_lua};
    methods[11] = (Method){"ReadFirestorm", read_lua};
    methods[12] = (Method){0};
    register_methods(state, name, methods);
}
