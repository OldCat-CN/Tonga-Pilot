/*
 * BFV 3635338 / Tonga-Admin-V9 faction synchronization patch.
 *
 * The launcher used to infer each team's faction from the map name, which is
 * wrong for levels whose default TeamId 1 and TeamId 2 are not in the catalogue
 * order.  The runtime already owns a Luau state with the game ResourceManager
 * API.  Install one small script on the server ScriptManager that reads the
 * current LevelData -> LevelDescription -> VeniceGameplayLevelDescriptionComponent
 * default factions on every Level:Loaded event and publishes them to the C
 * cache below.  The clientstate JSON hook only adds the two faction ids when
 * its m_Level matches the level that produced the cached values.
 *
 * The script never sends localized country names.  The launcher maps numeric
 * BFFactionId values to its own localized labels.
 */
typedef unsigned char *Object;
typedef unsigned long long Address;
typedef int (*LuaCFunction)(void *);

/* Original functions / runtime Lua entry points; mapped by build_factions_runtime.py. */
extern void fac_original_script_manager_load(void *manager, void *path);
extern Object fac_original_json_copy(Object destination, Object source);
extern Object fac_json_at(Object object, const char *key);
extern int fac_lua_gettop(void *state);
extern void fac_lua_settop(void *state, int index);
extern int fac_lua_pcall(void *state, int args, int results, int error_function);
extern void *fac_lua_newthread(void *state);
extern void fac_lua_sandboxthread(void *state);
extern void fac_lua_script_context(void *state, void *source, int realm);
extern void fac_lua_pushcclosurek(void *state, LuaCFunction function, const char *name,
                                  int upvalues, void *continuation);
extern int fac_luau_load(void *state, const char *chunk_name, const char *source,
                         unsigned long long source_length, int environment);
extern const char *fac_lua_tolstring(void *state, int index, unsigned long long *length);
extern int fac_lua_tointegerx(void *state, int index, int *is_number);
extern char *fac_luau_compile(const char *source, unsigned long long source_length,
                              void *options, unsigned long long *bytecode_length);
extern void *fac_lua_compile_free_slot;

#define FAC_MAP_CAPACITY 160

typedef struct {
    volatile unsigned lock;
    volatile unsigned valid;
    volatile unsigned team1;
    volatile unsigned team2;
    volatile unsigned map_length;
    volatile char map[FAC_MAP_CAPACITY];
    volatile unsigned install_status;
} FactionCache;

/* Zero-initialized writable space appended to .tgstate by the build script. */
static FactionCache faction_cache __attribute__((section(".tpstate")));

typedef struct {
    unsigned valid;
    unsigned team1;
    unsigned team2;
    unsigned map_length;
    char map[FAC_MAP_CAPACITY];
} FactionSnapshot;

/* MSVC std::string view for the runtime's own plugin-context helper.  The
 * helper only reads the pointer, length and capacity fields. */
typedef struct {
    const char *data;
    Address reserved;
    Address length;
    Address capacity;
} RuntimeString;

static const char faction_script[] __attribute__((used)) =
    "local setf = ...\n"
    "local function publish()\n"
    "  local ok, map = pcall(function() return Game:GetMapName() end)\n"
    "  if not ok or type(map) ~= 'string' or map == '' then setf('', 0, 0) return end\n"
    "  local okd, dc = pcall(function() return ResourceManager:SearchForDataContainer(map) end)\n"
    "  if not okd or dc == nil then setf(map, 0, 0) return end\n"
    "  local okl, level = pcall(function() return LevelData(dc) end)\n"
    "  if not okl or level == nil then setf(map, 0, 0) return end\n"
    "  local desc = level.LevelDescription\n"
    "  if desc == nil or desc.Components == nil then setf(map, 0, 0) return end\n"
    "  for _, component in ipairs(desc.Components) do\n"
    "    local info = component.typeInfo\n"
    "    if info ~= nil and info.name == 'VeniceGameplayLevelDescriptionComponent' then\n"
    "      local okc, gameplay = pcall(function()\n"
    "        return VeniceGameplayLevelDescriptionComponent(component)\n"
    "      end)\n"
    "      if okc and gameplay ~= nil then\n"
    "        local a = tonumber(gameplay.DefaultTeam1Faction) or 0\n"
    "        local b = tonumber(gameplay.DefaultTeam2Faction) or 0\n"
    "        setf(map, a, b)\n"
    "        return\n"
    "      end\n"
    "    end\n"
    "  end\n"
    "  setf(map, 0, 0)\n"
    "end\n"
    "Events:Subscribe('Level:Loaded', function() pcall(publish) end)\n"
    "Events:Subscribe('Player:LevelLoaded', function() pcall(publish) end)\n"
    "pcall(publish)\n";

static void cache_lock(void) {
    while (__atomic_exchange_n(&faction_cache.lock, 1u, __ATOMIC_ACQUIRE))
        __builtin_ia32_pause();
}

static void cache_unlock(void) {
    __atomic_store_n(&faction_cache.lock, 0u, __ATOMIC_RELEASE);
}

static void cache_publish(const char *map, unsigned length, int team1, int team2) {
    unsigned valid = map != 0 && length > 0 && length < FAC_MAP_CAPACITY &&
                     team1 > 0 && team1 < 256 && team2 > 0 && team2 < 256;
    cache_lock();
    faction_cache.valid = valid;
    faction_cache.team1 = valid ? (unsigned)team1 : 0u;
    faction_cache.team2 = valid ? (unsigned)team2 : 0u;
    faction_cache.map_length = valid ? length : 0u;
    if (valid) {
        for (unsigned i = 0; i < length; i++)
            faction_cache.map[i] = map[i];
        faction_cache.map[length] = 0;
    } else {
        faction_cache.map[0] = 0;
    }
    cache_unlock();
}

static void cache_read(FactionSnapshot *snapshot) {
    cache_lock();
    snapshot->valid = faction_cache.valid;
    snapshot->team1 = faction_cache.team1;
    snapshot->team2 = faction_cache.team2;
    snapshot->map_length = faction_cache.map_length;
    if (snapshot->map_length >= FAC_MAP_CAPACITY)
        snapshot->map_length = 0;
    for (unsigned i = 0; i < snapshot->map_length; i++)
        snapshot->map[i] = faction_cache.map[i];
    cache_unlock();
}

static unsigned char ascii_lower(unsigned char value) {
    return value >= 'A' && value <= 'Z' ? (unsigned char)(value + ('a' - 'A')) : value;
}

static int source_level_matches(Object source, const char *map, unsigned length) {
    Object field;
    Object text;
    Address text_length;
    Address capacity;
    const char *value;

    if (!source)
        return 0;
    field = fac_json_at(source, "m_Level");
    if (!field || *field != 3)
        return 0;
    text = *(Object *)(field + 8);
    if (!text)
        return 0;
    text_length = *(Address *)(text + 16);
    capacity = *(Address *)(text + 24);
    value = capacity < 16 ? (const char *)text : *(const char **)text;
    if (!value || text_length != length)
        return 0;
    for (unsigned i = 0; i < length; i++) {
        if (ascii_lower((unsigned char)value[i]) != ascii_lower((unsigned char)map[i]))
            return 0;
    }
    return 1;
}

static void add_integer(Object object, const char *name, unsigned value) {
    Object field = fac_json_at(object, name);
    if (!field)
        return;
    *field = 5; /* TONGA JSON integer tag */
    *(Address *)(field + 8) = (Address)value;
}

/* The clientstate builder calls json_copy at 0x168FA immediately after it has
 * populated m_Level/m_Mode.  Masking the same call site keeps every existing
 * clientstate shape and only adds fields when the cached level is current. */
Object fac_clientstate_hook(Object destination, Object source) {
    FactionSnapshot snapshot;
    cache_read(&snapshot);
    if (snapshot.valid && source_level_matches(source, (const char *)snapshot.map, snapshot.map_length)) {
        add_integer(source, "m_Team1Faction", snapshot.team1);
        add_integer(source, "m_Team2Faction", snapshot.team2);
    }
    return fac_original_json_copy(destination, source);
}

static int fac_lua_set_factions(void *state) {
    Address length = 0;
    const char *map = fac_lua_tolstring(state, 1, &length);
    int team1 = fac_lua_tointegerx(state, 2, 0);
    int team2 = fac_lua_tointegerx(state, 3, 0);
    cache_publish(map, length > 0xffffu ? 0xffffu : (unsigned)length, team1, team2);
    return 0;
}

static void fac_install_lua_helper(void *manager) {
    void *state;
    void *thread;
    int top;
    int status;
    unsigned long long bytecode_length = 0;
    char *bytecode;
    char options[0x70] = {0};
    typedef void (*FreeFunction)(void *);

    if (!manager) {
        faction_cache.install_status = 1;
        return;
    }
    state = *(void **)((char *)manager + 8);
    if (!state) {
        faction_cache.install_status = 2;
        return;
    }
    /* Match the script manager's own plugin environment: a sandboxed thread
     * with REALM/SCRIPT_NAME globals.  Events:Subscribe looks up the owning
     * ScriptManager from that realm and therefore cannot run on the raw shared
     * Lua state.  The new thread stays rooted on the state's stack. */
    thread = fac_lua_newthread(state);
    if (!thread) {
        faction_cache.install_status = 7;
        return;
    }
    fac_lua_sandboxthread(thread);
    RuntimeString name = { "TongaPilot/factions", 0,
                           (Address)(sizeof("TongaPilot/factions") - 1),
                           (Address)(sizeof("TongaPilot/factions") - 1) };
    fac_lua_script_context(thread, &name, 0);
    top = fac_lua_gettop(thread);
    *(unsigned long long *)options = 0x100000001ULL;
    bytecode = fac_luau_compile(faction_script,
                                (unsigned long long)(sizeof(faction_script) - 1),
                                options, &bytecode_length);
    if (!bytecode) {
        faction_cache.install_status = 6;
        fac_lua_settop(thread, top);
        return;
    }
    status = fac_luau_load(thread, "=@TongaPilot/factions", bytecode, bytecode_length, 0);
    ((FreeFunction)*(void **)&fac_lua_compile_free_slot)(bytecode);
    if (status != 0) {
        faction_cache.install_status = 3;
        fac_lua_settop(thread, top);
        return;
    }
    fac_lua_pushcclosurek(thread, (LuaCFunction)fac_lua_set_factions, "TongaPilotFactions", 0, 0);
    status = fac_lua_pcall(thread, 1, 0, 0);
    fac_lua_settop(thread, top);
    faction_cache.install_status = status == 0 ? 5u : 4u;
}

/* Mask the server ScriptManager plugin-load call at 0x262DC2.  The caller has
 * already published the manager in the runtime root when this runs, so the
 * shared ScriptManager is available to Events:Subscribe. */
void fac_script_manager_ready_hook(void *manager, void *path) {
    fac_original_script_manager_load(manager, path);
    fac_install_lua_helper(manager);
}
