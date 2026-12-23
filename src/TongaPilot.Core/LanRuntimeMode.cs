using System;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace TongaPilot.Core;

/// <summary>
/// Coordinates the launcher with the LAN runtime patch in Tonga.dll. The runtime
/// reads a short-lived session file from the TONGA data directory when a host
/// or client network worker starts. This type only handles the launcher side of
/// that private contract; see docs/局域网运行时模式.md.
/// </summary>
public static class LanRuntimeMode
{
    public const string ConfigFileName = "lan-mode.bin";
    public const string RuntimeMarker = "TongaPilot-LAN-runtime-v1";
    public const int ConfigSize = 312;
    public const uint HostFlag = 1;
    public const uint ClientFlag = 2;

    private const uint ConfigMagic = 0x314E414C; // "LAN1" in little-endian
    private const uint ConfigVersion = 1;
    private const int ExpiryMinutes = 15;
    private const int KeyOffset = 16;
    private const int IvOffset = 32;
    private const int FlagsOffset = 48;
    private const int ServerIdOffset = 52;
    private const int TargetOffset = 56;
    private const int TargetCapacity = 256;
    private const string KeyDerivationDomain = "TongaPilot-LAN-v1";

    public static string GetConfigPath(AppPaths paths) =>
        Path.Combine(paths.RoamingDirectory, ConfigFileName);

    /// <summary>
    /// Derives the LAN transport key, IV and synthetic server id. The values
    /// must match on the host and every client. They are intentionally derived
    /// from the room id and port instead of being treated as a secret; LAN mode
    /// is for a trusted private subnet and the game's room password remains the
    /// access check.
    /// </summary>
    public static LanRuntimeMaterial DeriveMaterial(string roomId, int gamePort)
    {
        if (!LanWire.IsHex(roomId, LanWire.RoomIdLength))
            throw new ArgumentException("A 12-character hexadecimal room id is required.", nameof(roomId));
        if (gamePort is <= 0 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(gamePort));

        var normalizedRoomId = roomId.ToUpperInvariant();
        var input = string.Create(
            CultureInfo.InvariantCulture,
            $"{KeyDerivationDomain}|{normalizedRoomId}|{gamePort}");
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        var key = hash.AsSpan(0, 16).ToArray();
        var iv = hash.AsSpan(16, 16).ToArray();
        var serverId = BinaryPrimitives.ReadUInt32LittleEndian(hash.AsSpan(0, 4)) & 0x7FFFFFFF;
        if (serverId == 0)
            serverId = 1;
        return new LanRuntimeMaterial(key, iv, serverId);
    }

    public static void ArmHost(
        AppPaths paths,
        string roomId,
        int gamePort,
        string serverName,
        DateTimeOffset? now = null)
    {
        if (string.IsNullOrWhiteSpace(serverName))
            throw new ArgumentException("A server name is required for LAN hosting.", nameof(serverName));

        var material = DeriveMaterial(roomId, gamePort);
        var config = BuildConfig(
            HostFlag,
            material,
            serverName,
            now ?? DateTimeOffset.UtcNow);
        WriteConfig(paths, config);
    }

    public static void ArmClient(
        AppPaths paths,
        string roomId,
        IPAddress hostAddress,
        int gamePort,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(hostAddress);
        if (gamePort is <= 0 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(gamePort));

        var material = DeriveMaterial(roomId, gamePort);
        var target = string.Create(
            CultureInfo.InvariantCulture,
            $"{hostAddress}:{gamePort}");
        var config = BuildConfig(
            ClientFlag,
            material,
            target,
            now ?? DateTimeOffset.UtcNow);
        WriteConfig(paths, config);
    }

    public static void Clear(AppPaths paths)
    {
        var path = GetConfigPath(paths);
        if (File.Exists(path))
            File.Delete(path);
    }

    /// <summary>
    /// Checks for the marker embedded in the LAN-enabled runtime build. This is
    /// feature detection, not a security verification.
    /// </summary>
    public static bool RuntimeSupportsLan(string? runtimeDllPath)
    {
        if (string.IsNullOrWhiteSpace(runtimeDllPath) || !File.Exists(runtimeDllPath))
            return false;

        try
        {
            var bytes = File.ReadAllBytes(runtimeDllPath);
            return bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(RuntimeMarker)) >= 0;
        }
        catch
        {
            return false;
        }
    }

    private static byte[] BuildConfig(
        uint flags,
        LanRuntimeMaterial material,
        string target,
        DateTimeOffset now)
    {
        var targetBytes = Encoding.UTF8.GetBytes(target);
        if (targetBytes.Length == 0 ||
            targetBytes.Length > TargetCapacity - 1 ||
            Array.IndexOf(targetBytes, (byte)0) >= 0)
        {
            throw new ArgumentException("The LAN runtime target is invalid or too long.", nameof(target));
        }

        var config = new byte[ConfigSize];
        BinaryPrimitives.WriteUInt32LittleEndian(config.AsSpan(0), ConfigMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(config.AsSpan(4), ConfigVersion);
        var expiry = now.UtcDateTime.AddMinutes(ExpiryMinutes).ToFileTimeUtc();
        BinaryPrimitives.WriteUInt64LittleEndian(config.AsSpan(8), (ulong)expiry);
        material.Key.CopyTo(config, KeyOffset);
        material.Iv.CopyTo(config, IvOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(config.AsSpan(FlagsOffset), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(config.AsSpan(ServerIdOffset), material.ServerId);
        targetBytes.CopyTo(config, TargetOffset);
        return config;
    }

    private static void WriteConfig(AppPaths paths, byte[] config)
    {
        var path = GetConfigPath(paths);
        Directory.CreateDirectory(paths.RoamingDirectory);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(temporary, config);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
            catch
            {
            }
            throw;
        }
    }
}

/// <summary>
/// Session material shared by the host and clients in one LAN room.
/// </summary>
public readonly record struct LanRuntimeMaterial(byte[] Key, byte[] Iv, uint ServerId);
