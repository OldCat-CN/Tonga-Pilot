using System.Text.Json;
using System.Text.Json.Serialization;

namespace TongaPilot.Core;

public sealed class ServerConnection
{
    [JsonPropertyName("ipAddress")]
    public string IpAddress { get; set; } = string.Empty;

    [JsonPropertyName("port")]
    public int Port { get; set; }
}

public sealed class ServerInfo
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("game")]
    public string Game { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("mapName")]
    public string MapName { get; set; } = string.Empty;

    [JsonPropertyName("gameMode")]
    public string GameMode { get; set; } = string.Empty;

    [JsonPropertyName("maxPlayers")]
    public int MaxPlayers { get; set; }

    [JsonPropertyName("currentPlayers")]
    public int CurrentPlayers { get; set; }

    [JsonPropertyName("currentSpectators")]
    public int CurrentSpectators { get; set; }

    [JsonPropertyName("botCount")]
    public int BotCount { get; set; }

    [JsonPropertyName("tickRate")]
    public int TickRate { get; set; }

    [JsonPropertyName("password")]
    public bool Password { get; set; }

    [JsonPropertyName("needSameMods")]
    public bool NeedSameMods { get; set; }

    [JsonPropertyName("allowMoreMods")]
    public bool AllowMoreMods { get; set; }

    [JsonPropertyName("isModded")]
    public bool IsModded { get; set; }

    [JsonPropertyName("natType")]
    public int NatType { get; set; }

    [JsonPropertyName("country")]
    public string Country { get; set; } = string.Empty;

    [JsonPropertyName("region")]
    public string Region { get; set; } = string.Empty;

    [JsonPropertyName("ipAddress")]
    public string IpAddress { get; set; } = string.Empty;

    [JsonPropertyName("port")]
    public int Port { get; set; }

    [JsonPropertyName("connection")]
    public ServerConnection? Connection { get; set; }

    [JsonPropertyName("lastSeen")]
    public string LastSeen { get; set; } = string.Empty;

    [JsonPropertyName("settings")]
    public PublicServerSettings? Settings { get; set; }

    [JsonPropertyName("playerList")]
    [JsonConverter(typeof(PublicPlayerListJsonConverter))]
    public List<PublicServerPlayer>? PlayerList { get; set; }

    [JsonPropertyName("details")]
    public PublicServerDetails? Details { get; set; }

    [JsonPropertyName("isproxied")]
    public bool IsProxied { get; set; }

    [JsonPropertyName("proxyip")]
    public string ProxyIp { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("dedicated")]
    public bool Dedicated { get; set; }

    [JsonPropertyName("host")]
    public string Host { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("statsSystem")]
    public int StatsSystem { get; set; }

    // The directory list endpoint omits these fields, while the detail
    // endpoint publishes object arrays. Keep the raw JSON so legacy string
    // values and newer arrays are both accepted without affecting the room
    // fields used by the launcher. Neither value is executed or displayed.
    [JsonPropertyName("rotation")]
    public JsonElement Rotation { get; set; }

    [JsonPropertyName("modList")]
    public JsonElement ModList { get; set; }

    [JsonIgnore]
    public string EndpointIp => !string.IsNullOrWhiteSpace(Connection?.IpAddress)
        ? Connection!.IpAddress
        : IpAddress;

    [JsonIgnore]
    public int EndpointPort => Connection?.Port is > 0 ? Connection!.Port : Port;

    [JsonIgnore]
    public PublicServerSettings? EffectiveSettings => Settings ?? Details?.Settings;

    [JsonIgnore]
    public IReadOnlyList<PublicServerPlayer> EffectivePlayerList
    {
        get
        {
            IReadOnlyList<PublicServerPlayer>? players = PlayerList;
            players ??= Details?.PlayerList;
            return players ?? Array.Empty<PublicServerPlayer>();
        }
    }

    public string DisplayMap
    {
        get
        {
            var map = MapName.Replace('\\', '/').TrimEnd('/');
            var slash = map.LastIndexOf('/');
            return slash >= 0 ? map[(slash + 1)..] : map;
        }
    }
}

public sealed class ServerPagination
{
    [JsonPropertyName("page")]
    public int Page { get; set; }

    [JsonPropertyName("pageSize")]
    public int PageSize { get; set; }

    [JsonPropertyName("total")]
    public int Total { get; set; }

    [JsonPropertyName("totalPages")]
    public int TotalPages { get; set; }

    [JsonPropertyName("hasNext")]
    public bool HasNext { get; set; }
}

public sealed class ServerListResult
{
    public List<ServerInfo> Servers { get; init; } = new();
    public int Total { get; init; }
    public int PagesLoaded { get; init; }
    public bool Partial { get; init; }
    public string? Error { get; init; }
}

/// <summary>One validated page from the public TONGA server directory.</summary>
public sealed class ServerPageResult
{
    public List<ServerInfo> Servers { get; init; } = new();
    public int Page { get; init; }
    public int Total { get; init; }
    public int TotalPages { get; init; }
    public bool HasNext { get; init; }
}
