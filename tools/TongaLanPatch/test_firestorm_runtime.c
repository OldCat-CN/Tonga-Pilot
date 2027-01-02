/* Offline structural test. No game, files or network. */
#include <assert.h>
#include <stdio.h>
#include <string.h>
static unsigned char context[128], listener_table[16], entity_table[16];
static int valid = 1, flag = 1, locked, started, adds, removes, checks, prunes;
static void enter(unsigned char *p), leave(unsigned char *p), prune(unsigned char *p),
    enroll(unsigned char *p, unsigned char *q), withdraw(unsigned char *p, unsigned char *q),
    evaluate(unsigned char *p);
#define FIRESTORM_TEST
#define SERVER context
#define LISTENER_TABLE listener_table
#define ENTITY_TABLE entity_table
#define ENTER enter
#define LEAVE leave
#define PRUNE prune
#define ENROLL enroll
#define WITHDRAW withdraw
#define EVALUATE evaluate
static int skip, threshold, seconds;
static unsigned char *property(unsigned char *p, int offset) {
    return (unsigned char *)(offset == 0xf8 ? &skip : offset == 0x108 ? &threshold : &seconds);
}
static void timer(unsigned char *p, int n) { *(float *)(p + 0xd0) = (float)n; }
#define TIMER timer
#define supported() valid
#define disabled() flag
#define telemetry_supported() valid
#define GAME_TIME(p) 100.0f
static unsigned char *bound(unsigned char *entity, unsigned long long getter, unsigned long long type) {
    assert(!locked);
    return entity + 0x28;
}
static int registry_locked, requests, visibility = 1, living = 1;
static unsigned char handle[24], body[0x430], drop[0x220], registry;
static int pickup_supported(void) { return valid; }
static int live_soldier(unsigned char *p) { assert(p == body); return living; }
static int visible(unsigned char *a, unsigned char *b) {
    assert(a == body && b == drop && !locked && !registry_locked);
    return visibility;
}
static void request_pickup(unsigned char *a, unsigned char *b) {
    assert(a == drop && b == body && !locked && !registry_locked);
    ++requests;
    drop[0x1c1] = 0;
}
#include "firestorm_runtime.c"

static unsigned char level[128], attrs[24], manager[0x300], dispatcher[0x100], topic[80],
    listener[80], other[80], entity[0x128], players[62][0x1e20];
static int (*pickup)(Object);
static Address generation = 1;
Object check_userdata(Object state, int index, const char *name) {
    assert(index == 1 && !strcmp(name, "ServerSoldierEntity"));
    return handle;
}
void check_entity(EntityRef *ref, Object state, int index) {
    assert(index == 2);
    ref->entity = drop;
    ref->generation = generation;
}
Object entity_mutex(void) { return &registry; }
int lock_registry(Object p) { assert(!locked && !registry_locked); registry_locked = 1; return 0; }
int unlock_registry(Object p) { assert(registry_locked); registry_locked = 0; return 0; }
Object resolve_entity(const EntityRef *ref) {
    assert(registry_locked);
    return ref->generation == 1 ? ref->entity : 0;
}
static Object slots[62], references[62], roster[62];
static Created created[61];
Created *created_begin = created, *created_end = created + 59;
Object created_manager = manager;
static int (*method)(Object);
static int request, values[10], size;

void register_methods(Object state, const char *name, const Method *methods) {
    assert(strcmp(name, "PlayerManager") == 0);
    for (int i = 0; i < 10; ++i) assert(strcmp(methods[i].name, "original") == 0);
    assert(!methods[14].name && !strcmp(methods[10].name, "SyncFirestormPreRound"));
    assert(!strcmp(methods[13].name, "ReadFirestormLoot"));
    assert(!strcmp(methods[11].name, "ReadFirestorm"));
    assert(!strcmp(methods[12].name, "TryFirestormPickup"));
    pickup = methods[12].call;
    method = methods[10].call;
}
void server_only(Object state, const char *name) { ++checks; }
int check_integer(Object state, int index) { assert(index == 1); return request; }
void push_integer(Object state, int value) { assert(size < 10); values[size++] = value; }
static void enter(Object p) { assert(p == dispatcher + 0x40 && !locked); locked = 1; }
static void leave(Object p) { assert(p == dispatcher + 0x40 && locked); locked = 0; }
static void prune(Object p) { assert(!locked && p == entity); ++prunes; }
static void enroll(Object p, Object q) {
    assert(!locked && p == entity && count(p, q) == 0);
    int i = (int)((q - &players[0][0]) / sizeof(players[0]));
    assert(i >= 0 && i < 60);
    references[i] = q + 8;
    *AT(Object *, p, 0xa8)++ = (Object)&references[i];
    ++adds;
}
static void withdraw(Object p, Object q) {
    assert(!locked && count(p, q) == 1 && q != players[0]);
    for (int i = 0; i < count(p, 0); ++i) {
        if (PTR(roster[i], 0) != q + 8) continue;
        roster[i] = *--AT(Object *, p, 0xa8);
        if (count(p, 0) < AT(int, p, 0xc0)) p[0xd8] &= ~STARTED;
        ++removes;
        return;
    }
    assert(0);
}
static void evaluate(Object p) {
    assert(!locked && p == entity && (p[0xd8] & READY));
    assert(AT(int, p, 0xc0) <= count(p, 0));
    if (!(p[0xd8] & STARTED)) {
        p[0xd8] |= STARTED | TIMING;
        timer(p, 180);
        ++started;
    }
}
static void setup(const char *mode, int target) {
    memset(entity, 0, sizeof(entity));
    memset(created, 0, sizeof(created));
    PTR(context, 0x10) = dispatcher;
    PTR(context, 0x30) = level;
    PTR(context, 0x60) = manager;
    PTR(level, 0x30) = attrs + 8;
    AT(int, attrs, 4) = 1;
    PTR(attrs, 8) = (Object)"GameMode";
    PTR(attrs, 16) = (Object)mode;
    PTR(dispatcher, 0x98) = other;
    AT(int, other, 0x20) = 10;
    PTR(other, 8) = topic;
    AT(unsigned, topic, 0x20) = PLAYER_MESSAGES;
    PTR(topic, 0x40) = listener;
    PTR(listener, 0x20) = entity + 0x58;
    AT(unsigned, listener, 0x28) = PLAYER_MESSAGES;
    PTR(entity, 0) = ENTITY_TABLE;
    PTR(entity, 0x58) = LISTENER_TABLE;
    entity[0xd8] = ACTIVE | LISTENING | WARMUP;
    AT(int, entity, 0xc0) = target;
    AT(Object *, entity, 0xa0) = AT(Object *, entity, 0xa8) = roster;
    AT(Object *, manager, 0x2b0) = slots;
    AT(Object *, manager, 0x2b8) = slots + 60;
    for (int i = 0; i < 60; ++i) {
        slots[i] = players[i];
        if (i) created[i-1].player = slots[i];
    }
    created_end = created + 59;
    enroll(entity, players[0]);
    adds = removes = started = prunes = 0;
}
static Object kind_type(Object p) { return (Object)0x144cd6060ULL; }
static int attempt(void) {
    size = 0;
    assert(pickup(0) == 1 && size == 1 && !locked && !registry_locked);
    return values[0];
}
static void test_pickup(void) {
    static unsigned char area[0x1c0], node[80], kind[16], data[0x190];
    static Object method_table[] = {(Object)kind_type};
    setup("DakarSolo0", 60);
    PTR(listener, 0) = node;
    PTR(node, 0x20) = area + 0x1b8;
    AT(unsigned, node, 0x28) = PLAYER_MESSAGES;
    PTR(area, 0) = AREA_TABLE;
    PTR(area, 0x1b8) = (Object)0x143655518ULL;
    AT(unsigned, area, 0x78) = 2;
    PTR(handle, 0) = body;
    PTR(body, 0) = SOLDIER_TABLE;
    PTR(body, 0x428) = PTR(handle, 8) = players[1];
    PTR(players[1], 0x1d68) = body;
    PTR(drop, 0) = LOOT_TABLE;
    PTR(drop, 0x1a8) = (Object)0x143654dd8ULL;
    PTR(drop, 0x1b8) = (Object)0x143654de0ULL;
    drop[0x1c1] = 1;
    PTR(drop, 0x218) = kind;
    PTR(kind, 0) = (Object)method_table;
    PTR(kind, 8) = data;
    data[0xef] = 1;
    assert(attempt() == -2);
    entity[0xd8] = 0;
    PTR(handle, 8) = players[0];
    assert(attempt() == -3);
    PTR(handle, 8) = players[1];
    created_manager = 0;
    assert(attempt() == -3);
    created_manager = manager;
    ((Object)created)[0x24] = 1;
    assert(attempt() == -3);
    ((Object)created)[0x24] = 0;
    living = 0;
    assert(attempt() == -3);
    living = 1;
    ++generation;
    assert(attempt() == -4);
    --generation;
    data[0x181] = 1;
    assert(attempt() == -7);
    data[0x181] = 0;
    AT(unsigned, data, 0x118) = 10;
    assert(attempt() == -7);
    AT(unsigned, data, 0x118) = 0;
    visibility = -6;
    assert(attempt() == -6 && !requests);
    visibility = 1;
    assert(attempt() == 1 && requests == 1);
    assert(attempt() == -4 && requests == 1);
    puts("PASS Firestorm typed bot, live item, warmup, stale handle, group, obstruction and duplicate checks");
}
int main(void) {
    Method methods[11] = {0};
    for (int i = 0; i < 10; ++i) methods[i].name = "original";
    register_firestorm(0, "PlayerManager", methods);
    const char *modes[] = {"DakarSolo0", "DakarDuo0", "DakarSquad0"};
    for (int i = 0; i < 3; ++i) {
        setup(modes[i], 64);
        assert(sync_round(0).players == 1 && !adds && !started);
        flag = 0;
        assert(sync_round(1).status == -2 && !adds);
        flag = 1;
        created_end = created + 58;
        Result r = sync_round(1);
        assert(r.players == 59 && r.bots == 58 && r.target == 64 && !started);
        created_end++;
        request = 1; size = 0;
        assert(method(0) == 10 && size == 10 && values[0] == 1 && values[1] == 60 &&
            values[2] == 59 && values[3] == 60 && values[4] == 1 && values[8] == 180);
        assert(!(entity[0xd8] & READY) && started == 1 && adds == 59);
        assert(sync_round(1).players == 60 && started == 1 && adds == 59);
        ((Object)&created[0])[0x24] = 1;
        assert(sync_round(1).players == 59 && removes == 1 && !(entity[0xd8] & STARTED));
        assert(sync_round(0).players == 1 && removes == 59);
        setup(modes[i], 4);
        entity[0xd8] |= READY;
        created_end = created + 3;
        players[1][0x1c3a] = 1;
        assert(sync_round(1).players == 3 && !started);
        players[1][0x1c3a] = 0;
        assert(sync_round(1).players == 4 && started == 1 && (entity[0xd8] & READY));
        setup(modes[i], 2);
        skip = 1; threshold = 64; seconds = 30;
        created_end = created + 20;
        assert(sync_round(1).remaining == 180);
        created_end = created + 59;
        assert(sync_round(1).remaining == 30 && started == 1);
        timer(entity, 22);
        assert(sync_round(1).remaining == 22 && (entity[0xd8] & SKIPPED));
        skip = 0;
        /* A room filled entirely by Bot slots must also start the native
         * countdown once its effective roster reaches the room capacity. */
        setup(modes[i], 64);
        AT(Object *, entity, 0xa8) = roster;
        for (int j = 0; j < 60; ++j) created[j].player = players[j];
        created_end = created + 60;
        Result bot_only = sync_round(1);
        assert(bot_only.players == 60 && bot_only.bots == 60 && bot_only.target == 60 &&
            started == 1 && adds == 60);
    }
    assert(checks == 3);
    setup("Conquest0", 2);
    assert(sync_round(1).status == 0 && !prunes);
    setup("DakarSolo0", 60);
    valid = 0;
    assert(sync_round(1).status == -1 && !adds);
    valid = 1;
    entity[0xd8] &= ~WARMUP;
    assert(sync_round(1).status == 0 && !adds);
    entity[0xd8] |= WARMUP;
    AT(unsigned, listener, 0x2c) = 0x80000000u;
    assert(sync_round(1).status == 0 && !adds);
    AT(unsigned, listener, 0x2c) = 0;
    created_manager = 0;
    assert(sync_round(1).players == 1 && !adds);
    created_manager = manager;
    created[0].player = players[60];
    assert(sync_round(1).players == 59 && !started);
    assert(!locked);
    puts("PASS Firestorm server method, roster, room policy, membership and timer transitions");
    test_pickup();
}
