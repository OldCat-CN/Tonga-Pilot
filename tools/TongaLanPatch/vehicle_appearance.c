/* BFV 3635338, verified V9 roster and profile callbacks.
 * No new game hooks. Keep V9's original hook identities, fingerprint checks,
 * inventory validation and lock. Never carry an inventory pointer across calls.
 */
typedef unsigned char Byte;
typedef unsigned short Wide;
typedef unsigned int Word;
typedef unsigned long long Size;
typedef Byte *Object;
typedef struct { Word a, b, c, d; } Guid;
typedef struct { Object rows; Word count, stride; } Group;
typedef struct { Group groups[3]; } Inventory;

#define U32(p, off) (*(Word *)((p) + (off)))
#define ASSET(p) (*(Guid *)((p) + 8))

/* Only reached on the unmatched-list branch of V9's screen classifier.
 * RAX = validated widget, RCX = input and output type, R8 = input getter.
 * Rejoin before the request, event type, binding and result checks. The
 * original native filter handles vehicle instances itself. No offer edits.
 */
__attribute__((section(".tpstate"))) Word vehicle_counts[8];
__asm__(
    ".text\n"
    ".globl vehicle_screen\n"
    "vehicle_screen:\n"
    "movabsq $0x144d7c120, %rdx\n"  /* BFUIVehicleAppearanceInstanceObjectList */
    "cmpq %rdx, %rcx\n"
    "jne other_screen\n"
    "cmpl $0x0a0cd912, 0x18(%rax)\n"
    "jne other_screen\n"
    "movq %r8, %r14\n"
    "leaq vehicle_counts(%rip), %r12\n"
    "jmp current_request\n");

extern void save_field(Object, Word, const char *, Word, const Guid *);
extern int inventory(Inventory *, Object);
extern Object by_id(const Inventory *, Word);
extern Object unique(const Group *, const Guid *);
extern Object slot_of(Object, const char *);
extern int text_equal(const char *, const char *);
extern Word fingerprint(const void *, Word);

#define API __declspec(dllimport)
API Word GetEnvironmentVariableW(const Wide *, Wide *, Word);
API void *malloc(Size);
API void free(void *);
API void *_wfopen(const Wide *, const Wide *);
API Size fread(void *, Size, Size, void *);
API Size fwrite(const void *, Size, Size, void *);
API int ferror(void *);
API int fclose(void *);
API int *_errno(void);

/* Same order as the BFV slot-name converter. VehicleDefinition is a vehicle
 * selection, not an appearance. Count is a sentinel. */
static const char slots[][48] = {
    "UIVehicleAppearanceSlot_Body",
    "UIVehicleAppearanceSlot_Dressing",
    "UIVehicleAppearanceSlot_LaunchTube",
    "UIVehicleAppearanceSlot_MuzzleBrake",
    "UIVehicleAppearanceSlot_CamoDressing"
};
enum { SLOT_COUNT = sizeof(slots) / sizeof(slots[0]), CLEAR = 3, MAX_CHOICES = 2048 };

/* V6 record layout and checksum, independent namespace and banks. Old V6
 * readers reject an entire soldier bank if even one slot is unknown. */
typedef struct { Guid owner, target; Word slot, kind; Guid reserved; } Choice;
typedef struct {
    Word magic, generation, count, check;
    Choice choices[MAX_CHOICES];
} Profile;
_Static_assert(sizeof(Choice) == 56 && sizeof(Profile) == 114704, "Loadout ABI");
#define MAGIC 0x31415654u /* TVA1 */

typedef struct {
    Wide path[512];
    Word letter;
    Profile banks[2];
} Storage;

static int present(Guid g) {
    return (g.a | g.b | g.c | g.d) != 0;
}

static int equal(Guid a, Guid b) {
    return a.a == b.a && a.b == b.b && a.c == b.c && a.d == b.d;
}

static int valid(const Choice *c) {
    return c->slot < SLOT_COUNT && present(c->owner) && !present(c->reserved) &&
           ((c->kind == CLEAR && !present(c->target)) ||
            (c->kind < CLEAR && present(c->target) && !equal(c->owner, c->target)));
}

static Word size_of(const Profile *p) {
    return 16 + p->count * sizeof(Choice);
}

enum { UNREADABLE = -2, CORRUPT = -1, MISSING = 0, GOOD = 1 };

static int read_bank(Storage *s, Word index) {
    s->path[s->letter] = 'A' + index;
    void *f = _wfopen(s->path, L"rb");
    if (!f) return *_errno() == 2 ? MISSING : UNREADABLE;
    Profile *p = &s->banks[index];
    Size n = fread(p, 1, sizeof(*p), f);
    Byte extra;
    Size more = fread(&extra, 1, 1, f);
    int error = ferror(f);
    if (fclose(f) || error) return UNREADABLE;
    if (more || n < 16 || p->magic != MAGIC || !p->generation ||
        !p->count || p->count > MAX_CHOICES || size_of(p) != n) return CORRUPT;
    Word expected = p->check;
    p->check = 0;
    if (fingerprint(p, (Word)n) != expected) return CORRUPT;
    p->check = expected;
    for (Word i = 0; i < p->count; ++i)
        if (!valid(&p->choices[i])) return CORRUPT;
    return GOOD;
}

/* The launcher creates its data root before starting the game. Never fall
 * back to a relative path, a game directory or TONGA's original profiles. */
static Profile *load(Storage *s) {
    static const Wide suffix[] = L"\\TongaPilot\\VehicleAppearance-A.bin";
    Word n = GetEnvironmentVariableW(L"LOCALAPPDATA", s->path, 512);
    Word length = sizeof(suffix) / sizeof(Wide);
    if (n < 3 || n > 512 - length || s->path[1] != ':' || s->path[2] != '\\') return 0;
    for (Word i = 0; i < length; ++i) s->path[n + i] = suffix[i];
    s->letter = n + length - 6; /* A.bin and the terminator */
    int a = read_bank(s, 0), b = read_bank(s, 1);
    if (a == UNREADABLE || b == UNREADABLE) return 0;
    if (b == GOOD && (a != GOOD || s->banks[1].generation > s->banks[0].generation))
        return &s->banks[1];
    if (a == GOOD) return &s->banks[0];
    if (a != MISSING || b != MISSING) return 0;
    Profile *p = &s->banks[1];
    p->magic = MAGIC;
    p->generation = p->count = 0;
    return p;
}

static int remember(Storage *s, Profile *p, const Choice *c) {
    if (p->generation == 0xffffffffu) return 0;
    Word i = 0;
    for (; i < p->count; ++i) {
        const Choice *old = &p->choices[i];
        if (old->slot != c->slot || !equal(old->owner, c->owner)) continue;
        if (old->kind == c->kind && equal(old->target, c->target)) return 1;
        break;
    }
    if (i == MAX_CHOICES) return 0;
    if (i == p->count) ++p->count;
    p->choices[i] = *c;
    ++p->generation;
    p->check = 0;
    Word bytes = size_of(p);
    p->check = fingerprint(p, bytes);
    Word other = p == &s->banks[0] ? 1 : 0;
    s->path[s->letter] = 'A' + other;
    void *f = _wfopen(s->path, L"wb");
    if (!f) return 0;
    Size written = fwrite(p, 1, bytes, f);
    if (fclose(f) || written != bytes) return 0;
    /* Read back through the same validator. The previous bank stays intact.
     * No cached active pointer survives a failure or a room change. */
    return read_bank(s, other) == GOOD && s->banks[other].generation == p->generation &&
           s->banks[other].check == p->check;
}

__attribute__((section(".tpstate"))) volatile Word vehicle_save_errors;

/* The original inventory update has already run under profile_change.
 * Look up both IDs again and require the accepted slot to match the request.
 * A numeric inventory ID is valid only for this rebuild. */
void save_vehicle_field(Object v, Word id, const char *key, Word value, const Guid *body) {
    Word slot = 0;
    if (key && !body)
        while (slot < SLOT_COUNT && !text_equal(key, slots[slot])) ++slot;
    if (!key || body || slot == SLOT_COUNT) {
        save_field(v, id, key, value, body);
        return;
    }

    Inventory inv;
    if (id >> 24 != 1 || !inventory(&inv, v)) return;
    Object owner = by_id(&inv, id);
    if (!owner) return;
    Object field = slot_of(owner, key);
    if (!field || U32(field, 48) != value) return;
    Choice c = { .owner = ASSET(owner), .slot = slot, .kind = CLEAR };
    if (unique(&inv.groups[1], &c.owner) != owner) return;
    if (value != 0xffffffffu) {
        Object target = by_id(&inv, value);
        if (!target || target == owner) return;
        c.kind = value >> 24;
        c.target = ASSET(target);
        if (c.kind >= CLEAR || unique(&inv.groups[c.kind], &c.target) != target) return;
    }
    if (!valid(&c)) return;

    Storage *s = malloc(sizeof(Storage));
    Profile *p = s ? load(s) : 0;
    if (!p || !remember(s, p, &c)) ++vehicle_save_errors;
    if (s) free(s);
}

static void apply(const Inventory *inv, const Choice *c) {
    Object owner = unique(&inv->groups[1], &c->owner);
    if (!owner || U32(owner, 40) >> 24 != 1 || U32(owner, 0x2a8) >= 12) return;
    const char *key = slots[c->slot];
    /* As in V6, a room's existing selection wins. A cleared slot supersedes
     * its older saved choice without inventing a replacement item. */
    if (c->kind == CLEAR || slot_of(owner, key)) return;
    Object target = unique(&inv->groups[c->kind], &c->target);
    if (!target || target == owner || U32(target, 40) >> 24 != c->kind) return;
    typedef Byte (*SetMetadata)(Object, const char *, Word);
    ((SetMetadata)0x1409e1620ULL)(owner, key, U32(target, 40));
}

/* Called only from the checked provider rebuild, inside V9's profile lock.
 * Keep V6 restoration independent even when both appearance banks are bad. */
int restore_vehicle_fields(Inventory *inv, Object v) {
    if (!inventory(inv, v)) return 0;
    Storage *s = malloc(sizeof(Storage));
    if (s) {
        Profile *p = load(s);
        if (p)
            for (Word i = 0; i < p->count; ++i) apply(inv, &p->choices[i]);
        free(s);
    }
    return 1;
}
