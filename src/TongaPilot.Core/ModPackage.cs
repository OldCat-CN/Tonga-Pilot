using System;
using System.IO;
using System.Text;

namespace TongaPilot.Core;

/// <summary>Metadata stored in the header of a Frosty .fbmod package.</summary>
public sealed record ModPackageMetadata(
    uint FormatVersion,
    string Title,
    string Author,
    string Category,
    string Version,
    string Description,
    string ModPageLink,
    byte[]? IconData = null);

/// <summary>
/// Small, read-only reader for the prefix of Frosty .fbmod packages. The
/// launcher uses this for display and local update detection only; it never
/// parses or applies the resource payload itself.
/// </summary>
public static class ModPackageReader
{
    public const long MaximumFileSize = 2L * 1024 * 1024 * 1024;

    private const ulong Magic = 0x01005954534F5246;
    private const int MaximumStringBytes = 64 * 1024;
    private const int MaximumIconBytes = 8 * 1024 * 1024;

    public static ModPackageMetadata ReadMetadata(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        var info = new FileInfo(fullPath);
        if (!info.Exists)
            throw new FileNotFoundException("找不到 MOD 文件。", fullPath);
        if (info.Length is <= 32 or > MaximumFileSize)
            throw new InvalidDataException("MOD 文件为空或超过 2 GB。");

        using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = new BinaryReader(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true);
        if (reader.ReadUInt64() != Magic)
            throw new InvalidDataException("不是有效的 Frosty .fbmod 文件。");

        var formatVersion = reader.ReadUInt32();
        if (formatVersion is < 5 or > 6)
            throw new InvalidDataException("当前只支持 Frosty 1.0.x 的 V5 和 V6 .fbmod 文件。");

        var dataOffset = reader.ReadInt64();
        var dataCount = reader.ReadInt32();
        var profile = formatVersion >= 6
            ? ReadNullTerminatedString(reader, 64)
            : ReadSizedString(reader, 64);
        if (!string.Equals(profile, "bfv", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("该 MOD 不是为 Battlefield V 制作的。");

        _ = reader.ReadUInt32(); // head
        var title = ReadNullTerminatedString(reader, MaximumStringBytes);
        var author = ReadNullTerminatedString(reader, MaximumStringBytes);
        var category = ReadNullTerminatedString(reader, MaximumStringBytes);
        var version = ReadNullTerminatedString(reader, MaximumStringBytes);
        var description = ReadNullTerminatedString(reader, MaximumStringBytes);
        var link = ReadNullTerminatedString(reader, MaximumStringBytes);
        var iconData = TryReadIcon(reader, dataOffset, dataCount, info.Length);

        return new ModPackageMetadata(
            formatVersion,
            title.Trim(),
            author.Trim(),
            category.Trim(),
            version.Trim(),
            description.Trim(),
            link.Trim(),
            iconData);
    }

    /// <summary>
    /// Frosty stores the first embedded resource as the MOD icon. Icon bytes
    /// are optional display data: malformed or unsupported icon resources are
    /// ignored so they never prevent the MOD itself from being imported.
    /// </summary>
    private static byte[]? TryReadIcon(BinaryReader reader, long dataOffset, int dataCount, long fileLength)
    {
        try
        {
            if (dataCount <= 0 || dataOffset < 0 || dataOffset > fileLength)
                return null;

            var resourceCount = reader.ReadInt32();
            if (resourceCount <= 0)
                return null;
            _ = reader.ReadByte(); // resource type; the data table is shared by all resource kinds
            var resourceIndex = reader.ReadInt32();
            if (resourceIndex < 0 || resourceIndex >= dataCount)
                return null;

            var dataTableEnd = dataOffset + (long)dataCount * 16;
            var entryOffset = dataOffset + (long)resourceIndex * 16;
            if (dataTableEnd < dataOffset || dataTableEnd > fileLength || entryOffset + 16 > fileLength)
                return null;

            reader.BaseStream.Position = entryOffset;
            var iconOffset = reader.ReadInt64();
            var iconLength = reader.ReadInt64();
            if (iconOffset < 0 || iconLength is <= 0 or > MaximumIconBytes)
                return null;

            var iconStart = dataTableEnd + iconOffset;
            if (iconStart < dataTableEnd || iconStart > fileLength || iconLength > fileLength - iconStart)
                return null;
            reader.BaseStream.Position = iconStart;
            var icon = reader.ReadBytes((int)iconLength);
            return icon.Length == iconLength && IsSupportedImage(icon) ? icon : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or OverflowException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static bool IsSupportedImage(byte[] data)
    {
        if (data.Length >= 8 &&
            data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 &&
            data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A)
        {
            return true;
        }
        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
            return true;
        if (data.Length >= 6 &&
            data[0] == (byte)'G' && data[1] == (byte)'I' && data[2] == (byte)'F' &&
            data[3] == (byte)'8' && (data[4] == (byte)'7' || data[4] == (byte)'9') &&
            data[5] == (byte)'a')
        {
            return true;
        }
        if (data.Length >= 2 && data[0] == (byte)'B' && data[1] == (byte)'M')
            return true;
        return data.Length >= 4 &&
               ((data[0] == (byte)'I' && data[1] == (byte)'I' && data[2] == 0x2A && data[3] == 0x00) ||
                (data[0] == (byte)'M' && data[1] == (byte)'M' && data[2] == 0x00 && data[3] == 0x2A));
    }

    private static string ReadSizedString(BinaryReader reader, int maximumBytes)
    {
        var length = Read7BitEncodedInt32(reader);
        if (length < 0 || length > maximumBytes || length > reader.BaseStream.Length - reader.BaseStream.Position)
            throw new InvalidDataException("MOD 文件头中的字符串长度无效。");
        return Encoding.UTF8.GetString(reader.ReadBytes(length));
    }

    private static int Read7BitEncodedInt32(BinaryReader reader)
    {
        uint value = 0;
        for (var shift = 0; shift < 35; shift += 7)
        {
            var next = reader.ReadByte();
            value |= (uint)(next & 0x7F) << shift;
            if ((next & 0x80) == 0)
                return checked((int)value);
        }

        throw new InvalidDataException("MOD 文件头中的整数编码无效。");
    }

    private static string ReadNullTerminatedString(BinaryReader reader, int maximumBytes)
    {
        using var buffer = new MemoryStream();
        while (true)
        {
            var next = reader.ReadByte();
            if (next == 0)
                return Encoding.UTF8.GetString(buffer.ToArray());
            if (buffer.Length >= maximumBytes)
                throw new InvalidDataException("MOD 文件头中的字符串过长。");
            buffer.WriteByte(next);
        }
    }
}
