/* Reuse TONGA's own go-offline call only when the local launcher asks for it.
 * The command handler runs on the same RCON dispatch path as server/client, so
 * the native BFV setting call keeps its original thread context. */
typedef unsigned char *Object;
typedef unsigned long long Address;

extern void original_command(Object response, const char *request);
extern void go_offline(void *context, void *frame);

__attribute__((used)) const char auto_offline_marker[] = "TongaPilot-AutoOffline-v1";

static int contains(const char *text, const char *needle) {
    Address i = 0, j;
    for (; text[i]; ++i) {
        for (j = 0; needle[j] && text[i + j] == needle[j]; ++j) {
        }
        if (!needle[j]) return 1;
    }
    return 0;
}

void command_with_auto_offline(Object response, const char *request) {
    unsigned long long frame[8];
    int offline_requested = 0;

    /* The handler consumes the raw request text, so inspect it first. The
     * launcher's compact JSON keeps the field order and spelling below. */
    if (request &&
        contains(request, "\"command\":\"keepalive\"") &&
        contains(request, "\"m_TPAutoOffline\":\"1\"")) {
        offline_requested = 1;
    }

    original_command(response, request);
    if (!offline_requested) return;

    /* The native helper only uses the second pointer as an exception frame. */
    go_offline(frame, frame);
}
