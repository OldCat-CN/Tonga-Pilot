/*
 * BFV's ResetSpecTree action supplies the ID field of the selected tree.
 * V9's last talent preview can belong to another, still valid loadout.
 * Use the request to identify the target. Validate it again after BFV
 * handles the synchronous action. Retain V9's clear, refresh and profile save.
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

static Word bucket(Id key, Word count) {
    return (key.a + (key.b & 65535u) + (key.b >> 16)) % count;
}

static Object requested_tree(Object provider, Object request) {
    Object *table = (Object *)REF(provider, 0x280);
    Word count = U32(provider, 0x288);
    if (!request || !valid_table(table, count)) return 0;

    /* Both UI handlers pass &tree->id. Compare addresses before reading it.
     * Also require the provider's lookup key to match that same field. */
    Word budget = 4096;
    for (Word i = 0; i < count; ++i) {
        for (Object node = table[i]; node && node != table[count]; node = REF(node, 0x180)) {
            if (!budget--) return 0;
            if (node + 32 != request) continue;
            Id key = GUID_AT(node, 0);
            if (!present(key) || bucket(key, count) != i || !same_id(key, GUID_AT(node, 32))) return 0;
            /* A second provider entry with the same ID is ambiguous. */
            for (Object other = table[i]; other && other != table[count]; other = REF(other, 0x180)) {
                if (!budget-- || (other != node && same_id(key, GUID_AT(other, 0)))) return 0;
            }
            return node + 16;
        }
    }
    return 0;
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

    Object model = 0;
    Word budget = 4096;
    for (Object node = table[bucket(key, count)]; node && node != table[count]; node = REF(node, next)) {
        if (!budget--) return 0;
        if (!same_id(GUID_AT(node, 0), key)) continue;
        if (model) return 0;
        model = node + 16;
    }
    return model;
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
    if (!present(asset) || !valid_table(table, count)) return 0;

    Word budget = 4096;
    Word id = 0;
    for (Object node = table[bucket(key, count)]; node && node != table[count]; node = REF(node, 0x28)) {
        if (!budget--) return 0;
        Id other = GUID_AT(node, 0x10);
        int matches = specific ? same_id(other, key) : !present(other) && same_id(GUID_AT(node, 0), key);
        if (!matches) continue;
        if (id || !same_id(GUID_AT(node, 0), asset)) return 0;
        id = U32(node, 0x20);
        if (id >> 24 != 1) return 0;
    }
    if (!id) return 0;

    /* The same group, stride and duplicated IDs checked by V9 save_talent. */
    Address lo = (Address)REF(inventory, 48), hi = (Address)REF(inventory, 56);
    if (lo < 65536 || (lo & 7) || hi <= lo || hi > 0x7fffffffffffULL ||
        (hi - lo) % 1720 || (hi - lo) / 1720 > 4096) return 0;
    Object found = 0;
    for (Address row = lo; row < hi; row += 1720) {
        if (U32((Object)row, 0) != id) continue;
        Object item = (Object)row + 8;
        if (U32(item, 40) != id || (U32(item, 44) & 5) != 1) return 0;
        if (found || !same_id(GUID_AT(item, 8), asset)) return 0;
        Id owner = GUID_AT(item, 24);
        if (specific ? !same_id(owner, instance) : present(owner) && !same_id(owner, asset)) return 0;
        found = item;
    }
    return found;
}

typedef void (*Reset)(Object, Object, Word);
extern void reset_action(Object, Object, Word);
extern Reset resolve_original(Reset, void *);

static Object current_tree(Object provider, Object request) {
    if (!provider || provider != *(Object volatile *)0x144667578ULL ||
        *(Address *)provider != 0x143681738ULL) return 0;
    return requested_tree(provider, request);
}

/* BFUIResetSpecTreeEntityData dispatches through the provider's reset action.
 * One caller is the shared specialization screen and the other is the
 * weapon/vehicle screen. Both values of the reset mode are valid.
 * Forward the original request once, even when local handling is inapplicable. */
Object resolve_talent_reset(Object provider, Object request, Word mode,
                            TalentContext *ctx, Address caller) {
    Reset next = resolve_original(reset_action, 0);
    if (!next || next == reset_action) return 0;
    Object tree = 0;
    Id key = {0}, asset = {0}, instance = {0};
    if (caller == 0x140bf7ef3ULL || caller == 0x140bfb18aULL) {
        tree = current_tree(provider, request);
        Object owner = tree ? equipment(provider, tree) : 0;
        if (owner) {
            key = GUID_AT(tree, 16);
            asset = GUID_AT(owner, 16);
            instance = GUID_AT(owner, 32);
        }
    }

    next(provider, request, mode);
    /* A provider rebuild during the original call invalidates borrowed data. */
    if (!tree || current_tree(provider, request) != tree ||
        !same_id(key, GUID_AT(tree, 16))) return 0;
    Object manager = *(Object volatile *)0x14465c590ULL;
    if (!manager || REF(provider, 32) != manager ||
        *(Address *)manager != 0x143686e40ULL ||
        *(Address *)(manager + 0x108) != 0x143652988ULL) return 0;

    Object model = equipment(provider, tree);
    if (!model || !same_id(asset, GUID_AT(model, 16)) ||
        !same_id(instance, GUID_AT(model, 32))) return 0;
    Object item = find_row(manager + 0x108, model);
    if (!item) return 0;
    ctx->tree = tree;
    ctx->provider = provider;
    ctx->item = item;
    return item;
}
