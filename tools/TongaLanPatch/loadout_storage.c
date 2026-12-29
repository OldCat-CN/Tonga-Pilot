/* Relocate only the V6 loadout pair. The original loader holds its profile
 * lock and owns both scratch buffers until the first load succeeds. */
typedef unsigned short Wide;
typedef unsigned int Word;
typedef unsigned long long Size;
typedef struct {
    Word magic, generation, count, check;
    unsigned char choices[2048][56];
} Bank;
typedef struct {
    Word sentinel, loaded, bank, dirty, letter;
    Wide path[512];
    Bank buffers[2];
} Loadout;
_Static_assert(sizeof(Bank) == 114704, "V6 bank layout");
_Static_assert(__builtin_offsetof(Loadout, buffers) == 0x414, "V6 state layout");

/* Replace just the inlined path setup. The original B-to-A copy loop also
 * needs RBX pointing to the V6 state. Keep its stack frame and epilogue. */
__asm__(
    ".text\n"
    ".globl loadout_path\n"
    "loadout_path:\n"
    "leaq loadout_state(%rip), %rbx\n"
    "movq %rbx, %rcx\n"
    "call prepare_loadout\n"
    "testl %eax, %eax\n"
    "jz path_error\n"
    "jmp read_loadout\n");

enum { UNREADABLE = -2, MISSING = 0, GOOD = 1, MOVEFILE_WRITE_THROUGH = 8 };
extern int read_v6_bank(Word index, Bank *out);
__declspec(dllimport) Word GetEnvironmentVariableW(const Wide *, Wide *, Word);
__declspec(dllimport) void *_wfopen(const Wide *, const Wide *);
__declspec(dllimport) Size fwrite(const void *, Size, Size, void *);
__declspec(dllimport) int fclose(void *);
__declspec(dllimport) int MoveFileExW(const Wide *, const Wide *, Word);

static int set_path(Loadout *s, int legacy) {
    static const Wide old[] = L"\\TONGA\\Profiles\\LoadoutV6-A.bin";
    static const Wide current[] = L"\\TongaPilot\\LoadoutV6-A.bin";
    const Wide *suffix = legacy ? old : current;
    Word length = (legacy ? sizeof(old) : sizeof(current)) / sizeof(Wide);
    Word n = GetEnvironmentVariableW(legacy ? L"APPDATA" : L"LOCALAPPDATA", s->path, 512);
    if (n < 3 || n > 512 - length - 4) return 0; /* space for .tmp */
    int drive = s->path[1] == ':' && s->path[2] == '\\';
    int unc = s->path[0] == '\\' && s->path[1] == '\\';
    if (!drive && !(legacy && unc)) return 0;
    for (Word i = 0; i < length; ++i) s->path[n+i] = suffix[i];
    s->letter = n + length - 6;
    return 1;
}

/* Publish only a complete, validated copy. MoveFileExW without REPLACE_EXISTING
 * also protects a destination created between the initial check and rename. */
static int import_bank(Loadout *s, Word index) {
    Bank *b = &s->buffers[index];
    Word generation = b->generation, check = b->check;
    Word bytes = 16 + b->count * sizeof(b->choices[0]);
    Wide destination[512];
    s->path[s->letter] = 'A' + index;
    Word end = s->letter + 5;
    for (Word i = 0; i <= end; ++i) destination[i] = s->path[i];
    for (Word i = 0; i < 5; ++i) s->path[end+i] = L".tmp"[i];
    void *f = _wfopen(s->path, L"wb");
    int ok = 0;
    if (f) {
        Size written = fwrite(b, 1, bytes, f);
        ok = !fclose(f) && written == bytes && read_v6_bank(index, b) == GOOD &&
             b->generation == generation && b->check == check &&
             MoveFileExW(s->path, destination, MOVEFILE_WRITE_THROUGH);
    }
    s->path[end] = 0;
    return ok;
}

int prepare_loadout(Loadout *s) {
    if (!set_path(s, 0)) return 0;
    /* Treat the two files as one history. Never fill a missing local bank
     * from an unrelated, potentially higher-generation legacy history. */
    if (read_v6_bank(0, &s->buffers[0]) != MISSING ||
        read_v6_bank(1, &s->buffers[1]) != MISSING) return 1;

    if (!set_path(s, 1)) return 0;
    int a = read_v6_bank(0, &s->buffers[0]);
    int b = read_v6_bank(1, &s->buffers[1]);
    if (!set_path(s, 0) || a == UNREADABLE || b == UNREADABLE) return 0;
    if (a != GOOD && b != GOOD) return a == MISSING && b == MISSING;

    /* Install the newest valid generation first. If interrupted, the next
     * load either retries the import or sees the most recent complete save. */
    Word newest = b == GOOD && (a != GOOD ||
                  s->buffers[1].generation > s->buffers[0].generation);
    if (!import_bank(s, newest)) return 0;
    if (a == GOOD && b == GOOD) import_bank(s, newest ^ 1);
    return 1;
}
