/*
 * Resolve the owner of the active BFV specialization tree for V9's confirmed
 * reset. The UI rebuilds trees independently of inventory rows. In particular,
 * the first bind can invalidate the cached row after the last point was set.
 * Never use an old row pointer to decide which equipment to clear.
 *
 * The table layouts below are specific to the BFV build supported by V9.
 * No file access, inventory writes or calls into the game here. The original
 * reset still clears the slots, refreshes the UI and records the change.
 */
typedef unsigned char *Object;
typedef unsigned int Word;
typedef unsigned long long Address;
typedef struct { Word a, b, c, d; } Id;

typedef struct {
    Object tree;
    Object provider;
    Object item;
} TalentContext;

#define REF(base, offset) (*(Object *)((base) + (offset)))
#define U32(base, offset) (*(Word *)((base) + (offset)))
#define GUID_AT(base, offset) (*(const Id *)((base) + (offset)))

static int same_id(Id x, Id y) {
    return x.a == y.a && x.b == y.b && x.c == y.c && x.d == y.d;
}

static int present(Id id) {
    return (id.a | id.b | id.c | id.d) != 0;
}

/* The bucket after the last one contains the end sentinel. */
static int valid_table(Object *table, Word count) {
    return table && count && count <= 65536;
}

static int contains_tree(Object provider, Object tree) {
    Object *table = (Object *)REF(provider, 0x280);
    Word count = U32(provider, 0x288);
    if (!tree || !valid_table(table, count)) return 0;

    /* Check membership before reading any field of a possibly stale tree. */
    Word budget = 4096;
    for (Word i = 0; i < count; ++i) {
        for (Object node = table[i]; node && node != table[count]; node = REF(node, 0x180)) {
            if (!budget--) return 0;
            if (node + 16 == tree) return 1;
        }
    }
    return 0;
}

static Word bucket(Id key, Word count) {
    return (key.a + (key.b & 65535u) + (key.b >> 16)) % count;
}

static Object equipment(Object provider, Object tree) {
    Word type = U32(tree, 0x20);
    if (type != 1 && type != 2) return 0;
    Id key = GUID_AT(tree, type == 1 ? 0x34 : 0x24);
    Word offset = type == 1 ? 0x130 : 0x1c0;
    Word next = type == 1 ? 0x108 : 0xc8;
    Object *table = (Object *)REF(provider, offset);
    Word count = U32(provider, offset + 8);
    if (!present(key) || !valid_table(table, count)) return 0;

    Word budget = 4096;
    for (Object node = table[bucket(key, count)]; node && node != table[count]; node = REF(node, next)) {
        if (!budget--) return 0;
        if (same_id(GUID_AT(node, 0), key)) return node + 16;
    }
    return 0;
}

/* BFV uses the instance ID for distinct instances, otherwise the asset ID.
 * Read the same equipment index as the game, never assume row zero is empty. */
static Object find_row(Object inventory, Object model) {
    Id asset = GUID_AT(model, 0x10);
    Id instance = GUID_AT(model, 0x20);
    int specific = present(instance) && !same_id(instance, asset);
    Id key = specific ? instance : asset;
    Object *table = (Object *)REF(inventory, 0xe8);
    Word count = U32(inventory, 0xf0);
    if (!present(key) || !valid_table(table, count)) return 0;

    Word budget = 4096;
    Word id = 0;
    for (Object node = table[bucket(key, count)]; node && node != table[count]; node = REF(node, 0x28)) {
        if (!budget--) return 0;
        Id other = GUID_AT(node, 0x10);
        int matches = specific ? same_id(other, key) : !present(other) && same_id(GUID_AT(node, 0), key);
        if (!matches) continue;
        if (id) return 0;
        id = U32(node, 0x20);
        if (id >> 24 != 1) return 0;
    }
    if (!id) return 0;

    /* The same group, stride and duplicated IDs checked by V9 save_talent. */
    Address lo = (Address)REF(inventory, 48), hi = (Address)REF(inventory, 56);
    if (lo < 65536 || (lo & 7) || hi <= lo || hi > 0x7fffffffffffULL ||
        (hi - lo) % 1720 || (hi - lo) / 1720 > 4096) return 0;
    for (Address row = lo; row < hi; row += 1720) {
        if (U32((Object)row, 0) != id) continue;
        Object item = (Object)row + 8;
        if (U32(item, 40) != id || (U32(item, 44) & 5) != 1) return 0;
        return item;
    }
    return 0;
}

static Object resolve_target(TalentContext *ctx, Object provider, Object manager) {
    if (!provider || !manager || REF(provider, 32) != manager ||
        *(Address *)manager != 0x143686e40ULL ||
        *(Address *)(manager + 0x108) != 0x143652988ULL) return 0;

    Object tree = ctx->tree;
    if (!contains_tree(provider, tree)) return 0;
    Object model = equipment(provider, tree);
    if (!model) return 0;
    Object item = find_row(manager + 0x108, model);
    if (!item || ctx->tree != tree) return 0;
    ctx->provider = provider;
    ctx->item = item;
    return item;
}

/* Use V9's current provider and inventory manager, including on first bind. */
Object resolve_talent_reset(TalentContext *ctx) {
    Object provider = *(Object volatile *)0x144667578ULL;
    Object manager = *(Object volatile *)0x14465c590ULL;
    return resolve_target(ctx, provider, manager);
}
