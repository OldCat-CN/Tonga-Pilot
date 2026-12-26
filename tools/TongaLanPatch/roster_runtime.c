/* BFV 3635338 / Tonga-Admin-V9 roster synchronization patch.
 *
 * The runtime has three playerstats emitter call sites.  One already follows
 * its playerstats push with a switchteam push containing the player's current
 * team field; the other two only emit playerstats.  BFV's automatic round
 * transition can use those stats-only paths, leaving the launcher's team
 * assignments stale even though fresh playerstats arrive.
 *
 * Reuse TONGA's existing switchteam message builder for the two stats-only
 * paths.  During that replay, return immediately after the send and skip both
 * the "assigned to team" log and the wrapped native set-team call.  The
 * launched game therefore sees exactly the same state mutation as before.
 */
typedef unsigned char *Object;
typedef unsigned long long Address;
typedef void (*PlayerStats)(Object, Object);
typedef void (*SwitchTeam)(Object, int);

/* The build script maps these symbols to unchanged addresses in Tonga.dll. */
extern void original_playerstats(Object context, Object stats);
extern void roster_switchteam_send(Object player, int team);
extern void roster_after_send_continue(void);
extern void roster_wrapper_epilogue(void);

/* One pointer-sized slot in the writable .tgstate tail.  Zero means "no
 * synthetic send"; otherwise it holds the thread id owning that send. */
volatile Address roster_replay_owner __attribute__((section(".tpstate")));

static Address current_thread_id(void)
{
    Address value;
    __asm__ volatile("movq %%gs:0x48, %0" : "=r"(value));
    return value;
}

/* The two stats-only callers keep their player context in RSI.  This tiny
 * entry stub moves it into the third Microsoft x64 argument register and
 * tail-jumps, preserving the original caller's return address. */
__asm__(
    ".text\n"
    ".globl roster_stats_via_rsi\n"
    "roster_stats_via_rsi:\n"
    "    movq %rsi, %r8\n"
    "    jmp roster_stats_common\n"
);

void roster_stats_common(Object context, Object stats, Object player);

void roster_stats_common(Object context, Object stats, Object player)
{
    original_playerstats(context, stats);
    if (!player)
        return;

    const char *name = *(const char *const *)(player + 0x18);
    if (!name || !name[0])
        return;

    int team = *(const int *)(player + 0x1c48);
    if (team < 0 || team > 16)
        return;

    Address owner = current_thread_id();
    roster_replay_owner = owner;
    roster_switchteam_send(player, team);
    roster_replay_owner = 0;
}

/* The switchteam builder reaches this point immediately after publishing its
 * message.  A normal game call continues through TONGA's log and calls the
 * original set-team function.  A replay returns through the wrapper's normal
 * epilogue without either side effect. */
__asm__(
    ".text\n"
    ".globl roster_after_team_send\n"
    "roster_after_team_send:\n"
    "    movq %gs:0x48, %rax\n"
    "    cmpq roster_replay_owner(%rip), %rax\n"
    "    jne 1f\n"
    "    xorl %eax, %eax\n"
    "    jmp roster_wrapper_epilogue\n"
    "1:\n"
    "    leaq -0x58(%rbp), %rcx\n"
    "    movl $1, %edx\n"
    "    jmp roster_after_send_continue\n"
);

static const char roster_marker[] __attribute__((used)) =
    "TongaPilot-Roster-runtime-v1";
