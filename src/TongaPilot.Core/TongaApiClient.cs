using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace TongaPilot.Core;

public sealed class TongaApiException : Exception
{
    public TongaApiException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

/// <summary>
/// Read-only client for the public TONGA server directory.
/// </summary>
public sealed class TongaApiClient
{
    public const string DefaultBaseUrl = "https://api.marne.io/";
    public const int DefaultPageSize = 100;
    public const int DefaultMaxPages = 25;

    private readonly HttpClient _http;
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public TongaApiClient(HttpClient http, Uri? baseUri = null)
    {
        _http = http;
        BaseUri = baseUri ?? new Uri(DefaultBaseUrl);
        if (!BaseUri.AbsoluteUri.EndsWith('/'))
            BaseUri = new Uri(BaseUri.AbsoluteUri + "/");
    }

    public Uri BaseUri { get; }

    public async Task<ServerListResult> GetServersAsync(
        int maxPages = DefaultMaxPages,
        int pageSize = DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (maxPages < 1) throw new ArgumentOutOfRangeException(nameof(maxPages));
        if (pageSize is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(pageSize));

        var servers = new List<ServerInfo>();
        var seen = new HashSet<int>();
        var partial = false;
        string? error = null;
        var total = 0;
        var pagesLoaded = 0;
        var page = 1;
        var last = 1;

        while (page <= last && page <= maxPages)
        {
            PageResponse? response;
            try
            {
                response = await ReadPageAsync(page, pageSize, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                if (page == 1) throw new TongaApiException("TONGA server directory request timed out.", new TimeoutException());
                partial = true;
                error = $"Page {page} timed out; showing the rooms that were already loaded.";
                break;
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or OperationCanceledException)
            {
                if (cancellationToken.IsCancellationRequested)
                    throw;
                if (page == 1)
                    throw new TongaApiException("Could not read the TONGA server directory.", ex);
                partial = true;
                error = $"Page {page} failed ({ex.Message}); showing the rooms that were already loaded.";
                break;
            }

            if (response is null || response.Data is null || response.Pagination is null)
            {
                if (page == 1)
                    throw new TongaApiException("The TONGA server directory returned an unexpected shape.");
                partial = true;
                error = $"Page {page} did not contain data/pagination; showing the rooms that were already loaded.";
                break;
            }

            var pagination = response.Pagination;
            if (pagination.Page != page)
            {
                if (page == 1)
                    throw new TongaApiException("The TONGA server directory returned the wrong page.");
                partial = true;
                error = $"Page {page} returned page {pagination.Page}; showing the rooms that were already loaded.";
                break;
            }

            total = pagination.Total;
            last = Math.Max(last, pagination.TotalPages);
            if (pagination.TotalPages > maxPages)
                partial = true;

            foreach (var server in response.Data)
            {
                if (server.Id <= 0)
                    continue;
                if (seen.Add(server.Id))
                    servers.Add(server);
            }

            pagesLoaded++;
            if (!pagination.HasNext)
                break;
            page++;
        }

        if (page > maxPages && last > maxPages)
            partial = true;

        return new ServerListResult
        {
            Servers = servers,
            Total = total,
            PagesLoaded = pagesLoaded,
            Partial = partial,
            Error = error
        };
    }

    /// <summary>
    /// Reads one directory page so callers can show the first page immediately
    /// and continue loading later pages in the background.
    /// </summary>
    public async Task<ServerPageResult> GetServerPageAsync(
        int page,
        int pageSize = DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (page < 1) throw new ArgumentOutOfRangeException(nameof(page));
        if (pageSize is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(pageSize));

        PageResponse? response;
        try
        {
            response = await ReadPageAsync(page, pageSize, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TongaApiException("TONGA server directory request timed out.", new TimeoutException());
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or OperationCanceledException)
        {
            if (cancellationToken.IsCancellationRequested)
                throw;
            throw new TongaApiException("Could not read the TONGA server directory.", ex);
        }

        if (response is null || response.Data is null || response.Pagination is null)
            throw new TongaApiException("The TONGA server directory returned an unexpected shape.");
        if (response.Pagination.Page != page)
            throw new TongaApiException("The TONGA server directory returned the wrong page.");

        var servers = new List<ServerInfo>();
        var seen = new HashSet<int>();
        foreach (var server in response.Data)
        {
            if (server.Id > 0 && seen.Add(server.Id))
                servers.Add(server);
        }
        return new ServerPageResult
        {
            Servers = servers,
            Page = page,
            Total = Math.Max(0, response.Pagination.Total),
            TotalPages = Math.Max(1, response.Pagination.TotalPages),
            HasNext = response.Pagination.HasNext
        };
    }

    public async Task<ServerInfo?> GetServerAsync(long id, CancellationToken cancellationToken = default)
    {
        if (id <= 0 || id > int.MaxValue)
            return null;

        var url = new Uri(BaseUri, $"v2/games/bfv/servers/{id}");
        try
        {
            using var response = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return null;
            if (!response.IsSuccessStatusCode)
                throw new TongaApiException($"Server {id} returned HTTP {(int)response.StatusCode}.");

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var detail = await JsonSerializer.DeserializeAsync<ServerDetailResponse>(stream, _jsonOptions, cancellationToken).ConfigureAwait(false);
            if (detail?.Data is null || detail.Data.Id != id)
                throw new TongaApiException($"Server {id} returned an unexpected room detail.");
            return detail.Data;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TongaApiException($"Server {id} request timed out.", new TimeoutException());
        }
        catch (JsonException ex)
        {
            throw new TongaApiException($"Server {id} returned an unexpected shape.", ex);
        }
    }

    internal async Task<PageResponse?> ReadPageAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var url = new Uri(BaseUri, $"v2/games/bfv/servers?page={page}&pageSize={pageSize}");
        using var response = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Directory returned HTTP {(int)response.StatusCode}.");

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await JsonSerializer.DeserializeAsync<PageResponse>(stream, _jsonOptions, cancellationToken).ConfigureAwait(false);
    }

    internal sealed class PageResponse
    {
        public List<ServerInfo>? Data { get; set; }
        public ServerPagination? Pagination { get; set; }
    }

    private sealed class ServerDetailResponse
    {
        public ServerInfo? Data { get; set; }
    }
}
