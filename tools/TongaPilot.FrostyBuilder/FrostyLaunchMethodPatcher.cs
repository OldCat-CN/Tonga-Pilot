using System.Text;

namespace TongaPilot.FrostyBuilder;

internal static class FrostyLaunchMethodPatcher
{
    private const string TargetType = "Frosty.ModSupport.FrostyModExecutor";
    private const string TargetMethod = "LaunchGame";
    private const string RunMethod = "Run";
    private const string RunSymlinkMethod = "RunSymbolicLinkProcess";
    private const int RunGameWriteGuardOffset = 0x22A1;
    private const int RunGameWriteTargetOffset = 0x2327;
    private const int RunSymlinkAsAdminOffset = 0xCD;

    public static byte[] DisableAutomaticLaunch(byte[] assemblyImage)
    {
        if (assemblyImage is null)
            throw new ArgumentNullException(nameof(assemblyImage));
        var patched = (byte[])assemblyImage.Clone();
        var methodRva = FindMethodRva(patched, TargetMethod, 4);
        var methodOffset = RvaToFileOffset(patched, methodRva);
        var headerSize = GetMethodHeaderSize(patched, methodOffset);
        var firstInstruction = methodOffset + headerSize;

        if (patched[firstInstruction] != 0x2A)
        {
            if (patched[firstInstruction] != 0x02)
                throw new InvalidDataException("Frosty MOD 自动启动方法格式不符合预期，已停止处理。" );
            patched[firstInstruction] = 0x2A;
        }

        // Frosty 1.0.6.3 copies its private CryptBase.dll into the game
        // directory and deletes bcrypt.dll there. Both writes make EAAC reject
        // the game as untrusted. Jump over the complete data-version guard
        // before it evaluates its first condition; the stack is empty there.
        // This keeps the method verifiable, unlike changing a beq that has
        // already pushed comparison values into an unconditional branch.
        var runRva = FindMethodRva(patched, RunMethod, 7);
        var runOffset = RvaToFileOffset(patched, runRva);
        var runHeaderSize = GetMethodHeaderSize(patched, runOffset);
        var guardOffset = runOffset + runHeaderSize + RunGameWriteGuardOffset;
        EnsureRange(patched, guardOffset, 5);
        var guardAlreadyPatched = patched[guardOffset] == 0x38 &&
            patched[guardOffset + 1] == 0x81 &&
            patched[guardOffset + 2] == 0x00 &&
            patched[guardOffset + 3] == 0x00 &&
            patched[guardOffset + 4] == 0x00;
        if (!guardAlreadyPatched)
        {
            if (patched[guardOffset] != 0x28)
                throw new InvalidDataException("Frosty MOD 游戏目录写入逻辑格式不符合预期，已停止处理。" );
            var branchOffset = runOffset + runHeaderSize + 0x22CF;
            if (branchOffset + 1 < patched.Length &&
                patched[branchOffset] == 0x2B &&
                patched[branchOffset + 1] == 0x56)
            {
                // Normalize a copy produced by the earlier, non-verifiable
                // conditional-branch patch before applying the safe jump.
                patched[branchOffset] = 0x2E;
            }

            patched[guardOffset] = 0x38;
            var relative = RunGameWriteTargetOffset - (RunGameWriteGuardOffset + 5);
            patched[guardOffset + 1] = (byte)relative;
            patched[guardOffset + 2] = 0;
            patched[guardOffset + 3] = 0;
            patched[guardOffset + 4] = 0;
        }

        // The installer worker is already elevated. Frosty otherwise launches
        // cmd.exe /C run.bat with Verb=runas, which can request a second UAC
        // confirmation. Run the generated mklink script with the inherited
        // elevated token instead so the symlink step does not depend on a
        // second prompt.
        var symlinkRva = FindMethodRva(patched, RunSymlinkMethod, 1);
        var symlinkOffset = RvaToFileOffset(patched, symlinkRva);
        var symlinkHeaderSize = GetMethodHeaderSize(patched, symlinkOffset);
        var symlinkCode = symlinkOffset + symlinkHeaderSize;
        EnsureRange(patched, symlinkCode, RunSymlinkAsAdminOffset + 3);
        if (patched[symlinkCode + 0xCC] != 0x17 ||
            patched[symlinkCode + 0xCE] != 0x14 ||
            patched[symlinkCode + 0xCF] != 0x28)
        {
            throw new InvalidDataException("Frosty MOD 符号链接权限逻辑格式不符合预期，已停止处理。" );
        }
        if (patched[symlinkCode + RunSymlinkAsAdminOffset] == 0x17)
            patched[symlinkCode + RunSymlinkAsAdminOffset] = 0x16;
        else if (patched[symlinkCode + RunSymlinkAsAdminOffset] != 0x16)
            throw new InvalidDataException("Frosty MOD 符号链接权限逻辑格式不符合预期，已停止处理。" );

        return patched;
    }

    private static int FindMethodRva(byte[] image, string methodName, int parameterCount)
    {
        var peOffset = ReadInt32(image, 0x3C);
        EnsureRange(image, peOffset, 24);
        if (ReadUInt32(image, peOffset) != 0x00004550)
            throw new InvalidDataException("Frosty MOD 组件不是有效的 PE 文件。" );

        var coffOffset = peOffset + 4;
        var sectionCount = ReadUInt16(image, coffOffset + 2);
        var optionalHeaderSize = ReadUInt16(image, coffOffset + 16);
        var optionalHeaderOffset = coffOffset + 20;
        var optionalMagic = ReadUInt16(image, optionalHeaderOffset);
        var dataDirectoryOffset = optionalMagic switch
        {
            0x10B => optionalHeaderOffset + 96,
            0x20B => optionalHeaderOffset + 112,
            _ => throw new InvalidDataException("Frosty MOD 组件的 PE 格式不受支持。" )
        };
        var cliRva = ReadUInt32(image, dataDirectoryOffset + 14 * 8);
        if (cliRva == 0)
            throw new InvalidDataException("Frosty MOD 组件缺少 .NET 元数据。" );

        var sections = ReadSections(image, optionalHeaderOffset + optionalHeaderSize, sectionCount);
        var cliOffset = RvaToFileOffset(sections, checked((int)cliRva));
        var metadataRva = ReadUInt32(image, cliOffset + 8);
        var metadataOffset = RvaToFileOffset(sections, checked((int)metadataRva));
        var streams = ReadMetadataStreams(image, metadataOffset);
        var tablesOffset = streams.TryGetValue("#~", out var optimizedTables)
            ? optimizedTables.Offset
            : streams.TryGetValue("#-", out var unoptimizedTables)
                ? unoptimizedTables.Offset
                : throw new InvalidDataException("Frosty MOD 组件缺少元数据表。" );
        if (!streams.TryGetValue("#Strings", out var stringsStream) ||
            !streams.TryGetValue("#Blob", out var blobStream))
            throw new InvalidDataException("Frosty MOD 组件的元数据堆不完整。" );

        return FindMethodRva(image, tablesOffset, stringsStream.Offset, blobStream.Offset, methodName, parameterCount);
    }

    private static int FindMethodRva(
        byte[] image,
        int tablesOffset,
        int stringsOffset,
        int blobOffset,
        string methodName,
        int parameterCount)
    {
        var position = tablesOffset;
        position += 4;
        position += 1;
        position += 1;
        var heapSizes = image[position++];
        position++;
        var validTables = ReadUInt64(image, position);
        position += 8;
        position += 8;

        var rowCounts = new int[64];
        for (var table = 0; table < rowCounts.Length; table++)
        {
            if ((validTables & (1UL << table)) == 0)
                continue;
            rowCounts[table] = ReadInt32(image, position);
            position += 4;
        }

        var stringIndexSize = (heapSizes & 0x01) != 0 ? 4 : 2;
        var guidIndexSize = (heapSizes & 0x02) != 0 ? 4 : 2;
        var blobIndexSize = (heapSizes & 0x04) != 0 ? 4 : 2;
        var moduleRowSize = 2 + stringIndexSize + guidIndexSize * 3;
        var resolutionScopeSize = GetCodedIndexSize(rowCounts, new[] { 0, 26, 35, 1 }, 2);
        var typeRefRowSize = resolutionScopeSize + stringIndexSize * 2;
        var typeDefOrRefSize = GetCodedIndexSize(rowCounts, new[] { 2, 1, 27 }, 2);
        var fieldIndexSize = GetTableIndexSize(rowCounts[4]);
        var methodIndexSize = GetTableIndexSize(rowCounts[6]);
        var typeDefRowSize = 4 + stringIndexSize * 2 + typeDefOrRefSize + fieldIndexSize + methodIndexSize;

        var typeDefOffset = position + rowCounts[0] * moduleRowSize + rowCounts[1] * typeRefRowSize;
        var fieldPtrOffset = typeDefOffset + rowCounts[2] * typeDefRowSize;
        var fieldPtrSize = rowCounts[3] * fieldIndexSize;
        var fieldOffset = fieldPtrOffset + fieldPtrSize;
        var fieldRowSize = 2 + stringIndexSize + blobIndexSize;
        var methodPtrOffset = fieldOffset + rowCounts[4] * fieldRowSize;
        var methodPtrSize = rowCounts[5] * methodIndexSize;
        var methodDefOffset = methodPtrOffset + methodPtrSize;

        var targetFirstMethod = 0;
        var targetLastMethod = 0;
        var typeNameOffset = typeDefOffset;
        for (var row = 1; row <= rowCounts[2]; row++)
        {
            var nameIndexOffset = typeNameOffset + 4;
            var typeNameIndex = ReadIndex(image, nameIndexOffset, stringIndexSize);
            var namespaceIndex = ReadIndex(image, nameIndexOffset + stringIndexSize, stringIndexSize);
            var methodListOffset = nameIndexOffset + stringIndexSize * 2 + typeDefOrRefSize + fieldIndexSize;
            var firstMethod = ReadIndex(image, methodListOffset, methodIndexSize);
            var nextMethod = row == rowCounts[2]
                ? rowCounts[6] + 1
                : ReadIndex(image, methodListOffset + typeDefRowSize, methodIndexSize);

            var fullName = ReadString(image, stringsOffset, typeNameIndex);
            var typeNamespace = ReadString(image, stringsOffset, namespaceIndex);
            if (string.Equals(typeNamespace + "." + fullName, TargetType, StringComparison.Ordinal))
            {
                targetFirstMethod = firstMethod;
                targetLastMethod = nextMethod - 1;
                break;
            }

            typeNameOffset += typeDefRowSize;
        }

        if (targetFirstMethod <= 0 || targetLastMethod < targetFirstMethod)
            throw new InvalidDataException("未找到 Frosty MOD 构建方法。" );

        var methodRowSize = 8 + stringIndexSize + blobIndexSize + GetTableIndexSize(rowCounts[8]);
        for (var methodRow = targetFirstMethod; methodRow <= targetLastMethod; methodRow++)
        {
            var rowOffset = methodDefOffset + (methodRow - 1) * methodRowSize;
            var rva = ReadInt32(image, rowOffset);
            var nameIndex = ReadIndex(image, rowOffset + 8, stringIndexSize);
            if (!string.Equals(ReadString(image, stringsOffset, nameIndex), methodName, StringComparison.Ordinal))
                continue;

            var signatureIndexOffset = rowOffset + 8 + stringIndexSize;
            var signatureIndex = ReadIndex(image, signatureIndexOffset, blobIndexSize);
            if (GetSignatureParameterCount(image, blobOffset, signatureIndex) == parameterCount)
                return rva;
        }

        throw new InvalidDataException("未找到 Frosty MOD 目标方法。" );
    }

    private static int GetSignatureParameterCount(byte[] image, int blobHeapOffset, int signatureIndex)
    {
        var position = blobHeapOffset + signatureIndex;
        var signatureLength = ReadCompressedInteger(image, ref position);
        if (signatureLength < 2)
            return -1;

        var callingConvention = image[position++];
        if ((callingConvention & 0x10) != 0)
            _ = ReadCompressedInteger(image, ref position);
        return ReadCompressedInteger(image, ref position);
    }

    private static Dictionary<string, MetadataStream> ReadMetadataStreams(byte[] image, int metadataOffset)
    {
        var position = metadataOffset;
        if (ReadUInt32(image, position) != 0x424A5342)
            throw new InvalidDataException("Frosty MOD 组件的元数据签名无效。" );
        position += 12;
        var versionLength = ReadInt32(image, position);
        position += 4 + versionLength;
        position = (position + 3) & ~3;
        position += 2;
        var streamCount = ReadUInt16(image, position);
        position += 2;

        var streams = new Dictionary<string, MetadataStream>(StringComparer.Ordinal);
        for (var index = 0; index < streamCount; index++)
        {
            var relativeOffset = ReadInt32(image, position);
            var size = ReadInt32(image, position + 4);
            position += 8;
            var nameStart = position;
            while (image[position] != 0)
                position++;
            var name = Encoding.ASCII.GetString(image, nameStart, position - nameStart);
            position = (position + 4) & ~3;
            streams.Add(name, new MetadataStream(metadataOffset + relativeOffset, size));
        }

        return streams;
    }

    private static List<PeSection> ReadSections(byte[] image, int sectionTableOffset, int sectionCount)
    {
        var sections = new List<PeSection>(sectionCount);
        for (var index = 0; index < sectionCount; index++)
        {
            var offset = sectionTableOffset + index * 40;
            sections.Add(new PeSection(
                ReadInt32(image, offset + 8),
                ReadInt32(image, offset + 12),
                ReadInt32(image, offset + 16),
                ReadInt32(image, offset + 20)));
        }

        return sections;
    }

    private static int RvaToFileOffset(byte[] image, int rva)
    {
        var peOffset = ReadInt32(image, 0x3C);
        var coffOffset = peOffset + 4;
        var sectionCount = ReadUInt16(image, coffOffset + 2);
        var optionalHeaderOffset = coffOffset + 20;
        var optionalHeaderSize = ReadUInt16(image, coffOffset + 16);
        var sections = ReadSections(image, optionalHeaderOffset + optionalHeaderSize, sectionCount);
        return RvaToFileOffset(sections, rva);
    }

    private static int RvaToFileOffset(IReadOnlyList<PeSection> sections, int rva)
    {
        foreach (var section in sections)
        {
            var virtualEnd = section.VirtualAddress + Math.Max(section.VirtualSize, section.RawSize);
            if (rva >= section.VirtualAddress && rva < virtualEnd)
            {
                var rawOffset = section.RawOffset + rva - section.VirtualAddress;
                if (rawOffset < section.RawOffset || rawOffset >= section.RawOffset + section.RawSize)
                    break;
                return rawOffset;
            }
        }

        throw new InvalidDataException("Frosty MOD 组件的 PE 地址无效。" );
    }

    private static int GetMethodHeaderSize(byte[] image, int methodOffset)
    {
        EnsureRange(image, methodOffset, 2);
        var firstByte = image[methodOffset];
        return (firstByte & 0x03) switch
        {
            0x02 => 1,
            0x03 => GetFatMethodHeaderSize(image, methodOffset),
            _ => throw new InvalidDataException("Frosty MOD 自动启动方法的 IL 格式无效。" )
        };
    }

    private static int GetFatMethodHeaderSize(byte[] image, int methodOffset)
    {
        var headerSize = (ReadUInt16(image, methodOffset) >> 12) * 4;
        if (headerSize < 12)
            throw new InvalidDataException("Frosty MOD 自动启动方法的 IL 头无效。" );
        EnsureRange(image, methodOffset, headerSize + 1);
        return headerSize;
    }

    private static int ReadCompressedInteger(byte[] image, ref int position)
    {
        EnsureRange(image, position, 1);
        var first = image[position++];
        if ((first & 0x80) == 0)
            return first;
        if ((first & 0xC0) == 0x80)
        {
            EnsureRange(image, position, 1);
            return ((first & 0x3F) << 8) | image[position++];
        }
        if ((first & 0xE0) == 0xC0)
        {
            EnsureRange(image, position, 3);
            var value = ((first & 0x1F) << 24) |
                        (image[position] << 16) |
                        (image[position + 1] << 8) |
                        image[position + 2];
            position += 3;
            return value;
        }

        throw new InvalidDataException("Frosty MOD 元数据中的长度编码无效。" );
    }

    private static string ReadString(byte[] image, int heapOffset, int index)
    {
        var start = heapOffset + index;
        EnsureRange(image, start, 1);
        var end = start;
        while (end < image.Length && image[end] != 0)
            end++;
        if (end == image.Length)
            throw new InvalidDataException("Frosty MOD 元数据中的字符串无效。" );
        return Encoding.UTF8.GetString(image, start, end - start);
    }

    private static int GetTableIndexSize(int rowCount) => rowCount < 0x10000 ? 2 : 4;

    private static int GetCodedIndexSize(int[] rowCounts, int[] tableIndexes, int tagBits)
    {
        var maximumRows = tableIndexes.Max(tableIndex => rowCounts[tableIndex]);
        return maximumRows < (1 << (16 - tagBits)) ? 2 : 4;
    }

    private static int ReadIndex(byte[] image, int offset, int size) =>
        size == 2 ? ReadUInt16(image, offset) : ReadInt32(image, offset);

    private static ushort ReadUInt16(byte[] image, int offset)
    {
        EnsureRange(image, offset, 2);
        return BitConverter.ToUInt16(image, offset);
    }

    private static int ReadInt32(byte[] image, int offset)
    {
        EnsureRange(image, offset, 4);
        return BitConverter.ToInt32(image, offset);
    }

    private static uint ReadUInt32(byte[] image, int offset)
    {
        EnsureRange(image, offset, 4);
        return BitConverter.ToUInt32(image, offset);
    }

    private static ulong ReadUInt64(byte[] image, int offset)
    {
        EnsureRange(image, offset, 8);
        return BitConverter.ToUInt64(image, offset);
    }

    private static void EnsureRange(byte[] image, int offset, int length)
    {
        if (offset < 0 || length < 0 || offset > image.Length - length)
            throw new InvalidDataException("Frosty MOD 组件已损坏或版本不受支持。" );
    }

    private readonly struct PeSection
    {
        public PeSection(int virtualSize, int virtualAddress, int rawSize, int rawOffset)
        {
            VirtualSize = virtualSize;
            VirtualAddress = virtualAddress;
            RawSize = rawSize;
            RawOffset = rawOffset;
        }

        public int VirtualSize { get; }
        public int VirtualAddress { get; }
        public int RawSize { get; }
        public int RawOffset { get; }
    }

    private readonly struct MetadataStream
    {
        public MetadataStream(int offset, int size)
        {
            Offset = offset;
            Size = size;
        }

        public int Offset { get; }
        public int Size { get; }
    }
}
