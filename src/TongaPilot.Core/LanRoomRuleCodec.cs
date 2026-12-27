using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace TongaPilot.Core;

/// <summary>
/// Compact wire representation of the launcher's 49 BFV server rules for the
/// LAN directory offer. Booleans are packed in catalog order; the five
/// percentages follow as unsigned 16-bit little-endian values. Decoding always
/// recreates the same launcher keys and validates every range, so LAN details
/// never need the TONGA public-directory mapping.
/// </summary>
public static class LanRoomRuleCodec
{
    private const byte CurrentVersion = 1;
    private const int BooleanCount = 44;
    private const int PercentCount = 5;
    private const int BooleanBytes = 6;
    private const int PercentBytes = 2;
    private const int ByteLength = 1 + BooleanBytes + (PercentCount * PercentBytes);
    private const int TokenLength = 24;

    public static string Encode(ServerSettingsProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var booleanDefinitions = new List<ServerSettingDefinition>(BooleanCount);
        var percentDefinitions = new List<ServerSettingDefinition>(PercentCount);
        foreach (var definition in ServerSettingsCatalog.All)
        {
            if (definition.Kind == ServerSettingValueKind.Boolean)
                booleanDefinitions.Add(definition);
            else
                percentDefinitions.Add(definition);
        }

        if (booleanDefinitions.Count != BooleanCount || percentDefinitions.Count != PercentCount)
            throw new InvalidOperationException("The LAN rule wire format does not match the server settings catalog.");

        var buffer = new byte[ByteLength];
        buffer[0] = CurrentVersion;
        for (var index = 0; index < booleanDefinitions.Count; index++)
        {
            if (profile.GetBoolean(booleanDefinitions[index]))
                buffer[1 + (index / 8)] |= (byte)(1 << (index % 8));
        }

        var percentOffset = 1 + BooleanBytes;
        for (var index = 0; index < percentDefinitions.Count; index++)
        {
            var value = profile.GetPercent(percentDefinitions[index]);
            if (value < 0 || value > percentDefinitions[index].MaxPercent)
                throw new InvalidDataException("A server rule is outside the LAN broadcast range.");
            BinaryPrimitives.WriteUInt16LittleEndian(
                buffer.AsSpan(percentOffset + (index * PercentBytes), PercentBytes),
                (ushort)value);
        }

        return Convert.ToBase64String(buffer);
    }

    public static bool TryDecode(string? token, out ServerSettingsProfile? profile)
    {
        profile = null;
        if (string.IsNullOrEmpty(token) || token.Length != TokenLength || token.Contains('|'))
            return false;

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(token);
        }
        catch (FormatException)
        {
            return false;
        }

        if (bytes.Length != ByteLength || bytes[0] != CurrentVersion)
            return false;

        var booleanDefinitions = new List<ServerSettingDefinition>(BooleanCount);
        var percentDefinitions = new List<ServerSettingDefinition>(PercentCount);
        foreach (var definition in ServerSettingsCatalog.All)
        {
            if (definition.Kind == ServerSettingValueKind.Boolean)
                booleanDefinitions.Add(definition);
            else
                percentDefinitions.Add(definition);
        }
        if (booleanDefinitions.Count != BooleanCount || percentDefinitions.Count != PercentCount)
            return false;

        // The final four bits are reserved and must stay zero so every emitted
        // rule snapshot has one canonical representation.
        if ((bytes[BooleanBytes] & 0xF0) != 0)
            return false;

        var decoded = new ServerSettingsProfile();
        for (var index = 0; index < booleanDefinitions.Count; index++)
        {
            var enabled = (bytes[1 + (index / 8)] & (1 << (index % 8))) != 0;
            decoded.SetBoolean(booleanDefinitions[index], enabled);
        }

        var percentOffset = 1 + BooleanBytes;
        for (var index = 0; index < percentDefinitions.Count; index++)
        {
            var value = BinaryPrimitives.ReadUInt16LittleEndian(
                bytes.AsSpan(percentOffset + (index * PercentBytes), PercentBytes));
            if (value > percentDefinitions[index].MaxPercent)
                return false;
            decoded.SetPercent(percentDefinitions[index], value);
        }

        decoded.Normalize();
        profile = decoded;
        return true;
    }
}
