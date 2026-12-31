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
    string ModPageLink);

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

        _ = reader.ReadInt64(); // data offset
        _ = reader.ReadInt32(); // data count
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

        return new ModPackageMetadata(
            formatVersion,
            title.Trim(),
            author.Trim(),
            category.Trim(),
            version.Trim(),
            description.Trim(),
            link.Trim());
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
