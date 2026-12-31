/* Offline logic tests for the launcher-requested go-offline hook. */
#include <stdio.h>
#include <string.h>

typedef unsigned char *Object;
typedef unsigned long long Address;

extern void command_with_auto_offline(Object response, const char *request);

static int original_calls;
static int offline_calls;
static int order[4];
static int order_count;

void original_command(Object response, const char *request) {
    (void)response;
    (void)request;
    original_calls++;
    order[order_count++] = 1;
}

void go_offline(void *context, void *frame) {
    (void)context;
    (void)frame;
    offline_calls++;
    order[order_count++] = 2;
}

static void reset(void) {
    original_calls = offline_calls = order_count = 0;
    memset(order, 0, sizeof(order));
}

static int run(const char *label, const char *request, int expected_offline) {
    reset();
    command_with_auto_offline(0, request);
    if (original_calls != 1) {
        fprintf(stderr, "%s: original command was not called once\n", label);
        return 0;
    }
    if (offline_calls != expected_offline) {
        fprintf(stderr, "%s: expected %d offline calls, got %d\n", label, expected_offline, offline_calls);
        return 0;
    }
    if (expected_offline && (order_count != 2 || order[0] != 1 || order[1] != 2)) {
        fprintf(stderr, "%s: expected original then offline order\n", label);
        return 0;
    }
    return 1;
}

int main(void) {
    if (!run("plain keepalive", "{\"command\":\"keepalive\"}", 0)) return 1;
    if (!run("marked keepalive", "{\"command\":\"keepalive\",\"m_TPAutoOffline\":\"1\"}", 1)) return 1;
    if (!run("zero marker", "{\"command\":\"keepalive\",\"m_TPAutoOffline\":\"0\"}", 0)) return 1;
    if (!run("other command", "{\"command\":\"server\",\"m_TPAutoOffline\":\"1\"}", 0)) return 1;
    if (!run("marker without command", "{\"m_TPAutoOffline\":\"1\"}", 0)) return 1;
    if (!run("null request", 0, 0)) return 1;
    puts("auto offline hook tests passed");
    return 0;
}
