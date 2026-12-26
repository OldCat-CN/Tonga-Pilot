#include <assert.h>
#include <stdint.h>
#include <stdio.h>

typedef unsigned char *Object;
typedef unsigned long long Address;

volatile Address roster_replay_owner;

static unsigned stats_calls;
static unsigned stats_order;
static unsigned switch_calls;
static unsigned switch_order;
static unsigned sequence;
static Object seen_player;
static int seen_team;
static Address owner_during_switch;

void original_playerstats(Object context, Object stats)
{
    assert(context == (Object)0x1111);
    assert(stats == (Object)0x2222);
    stats_calls++;
    stats_order = ++sequence;
}

void roster_switchteam_send(Object player, int team)
{
    Address thread_id;
    __asm__ volatile("movq %%gs:0x48, %0" : "=r"(thread_id));

    assert(stats_calls == 1);
    assert(player != NULL);
    switch_calls++;
    switch_order = ++sequence;
    seen_player = player;
    seen_team = team;
    assert(switch_order > stats_order);
    owner_during_switch = roster_replay_owner;
    assert(owner_during_switch == thread_id);
}

void roster_after_send_continue(void)
{
    assert(!"the after-send assembly must not be entered by this test");
}

void roster_wrapper_epilogue(void)
{
    assert(!"the wrapper epilogue must not be entered by this test");
}

#include "roster_runtime.c"

int main(void)
{
    unsigned char player[0x1c50] = {0};
    const char name[] = "RosterTest";
    Object context = (Object)0x1111;
    Object stats = (Object)0x2222;

    *(const char **)(player + 0x18) = name;
    *(int *)(player + 0x1c48) = 2;
    roster_stats_common(context, stats, player);
    assert(stats_calls == 1);
    assert(switch_calls == 1);
    assert(seen_player == player && seen_team == 2);
    assert(owner_during_switch != 0);
    assert(roster_replay_owner == 0);

    stats_calls = 0;
    switch_calls = 0;
    roster_stats_common(context, stats, NULL);
    assert(stats_calls == 1 && switch_calls == 0);

    stats_calls = 0;
    *(int *)(player + 0x1c48) = 17;
    roster_stats_common(context, stats, player);
    assert(stats_calls == 1 && switch_calls == 0);

    *(const char **)(player + 0x18) = NULL;
    roster_stats_common(context, stats, player);
    assert(stats_calls == 2 && switch_calls == 0);

    puts("roster runtime hook tests passed");
    return 0;
}
