static int compare_key(const char *a, const char *b) {
    for (;;) {
        unsigned char ca = (unsigned char)*a++;
        unsigned char cb = (unsigned char)*b++;
        if (ca != cb) return ca < cb ? -1 : 1;
        if (!ca) return 0;
    }
}

static Object find_value(Address map_address, const char *key) {
    Object map = (Object)map_address;
    Object node = *(Object volatile *)(map + 0x18);
    unsigned guard = 0;

    while (node && guard++ < 4096) {
        Object node_key = *(Object volatile *)(node + 0x20);
        const char *text = (const char *)node_key;
        int cmp;
        if (!text) return (Object)0;
        cmp = compare_key(key, text);
        if (!cmp) return (Object)(node + 0x28);
        /* BFV's GameSettings maps use a descending string order. */
        node = *(Object volatile *)(node + (cmp < 0 ? 8 : 0));
    }
    return (Object)0;
}
