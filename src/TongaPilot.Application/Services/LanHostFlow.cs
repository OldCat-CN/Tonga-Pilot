using TongaPilot.Core;

namespace TongaPilot.Application.Services;

/// <summary>
/// Creates the LAN host directory and arms the LAN runtime session from the
/// same advertised room id. Clients derive their session material from the
/// LL1 offer, so the directory and runtime must keep using one room id.
/// </summary>
public static class LanHostFlow
{
    public static LanDirectoryHost CreateDirectoryHost(
        AppPaths paths,
        LanNetworkAdapter adapter,
        string serverName,
        Func<LanRoomPresence>? presenceProvider = null,
        int directoryPort = LanWire.DirectoryPort,
        bool allowCrossSubnetQueries = false,
        Func<ModManifest?>? modManifestProvider = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(adapter);
        ArgumentException.ThrowIfNullOrWhiteSpace(serverName);

        var directoryHost = new LanDirectoryHost(adapter, serverName, LanWire.GamePort, directoryPort,
            presenceProvider, allowCrossSubnetQueries, modManifestProvider);
        try
        {
            LanRuntimeMode.ArmHost(paths, directoryHost.Room.Id, directoryHost.Room.GamePort, serverName);
            return directoryHost;
        }
        catch
        {
            directoryHost.Dispose();
            throw;
        }
    }
}
