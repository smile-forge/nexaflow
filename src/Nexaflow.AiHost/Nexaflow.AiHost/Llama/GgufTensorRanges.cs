using System.Text;

namespace Nexaflow.AiHost.Llama;

/// <summary>Where a tensor's bytes lie in its GGUF file: from <see cref="Offset"/>, <see cref="Length"/> long — up to where the next
/// tensor starts, so its padding with it.</summary>
internal readonly record struct TensorRange(string Name, long Offset, long Length);

/// <summary>
/// A GGUF file's tensor directory, read from its header: each tensor's name and where its bytes lie in the file — what finding a
/// tensor in a mapping of the file takes, without reading its metadata or its data. GGUF versions 2 and 3, little-endian.
/// </summary>
internal static class GgufTensorRanges
{
    private const uint Magic = 0x46554747;   // "GGUF"
    private const uint DefaultAlignment = 32;
    private const string AlignmentKey = "general.alignment";

    private enum ValueType : uint
    {
        UInt8 = 0, Int8 = 1, UInt16 = 2, Int16 = 3, UInt32 = 4, Int32 = 5, Float32 = 6, Bool = 7, String = 8, Array = 9,
        UInt64 = 10, Int64 = 11, Float64 = 12,
    }

    /// <exception cref="InvalidDataException">The file is not a GGUF of a version this reads, or its header is cut short.</exception>
    public static IReadOnlyList<TensorRange> Read(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        using var reader = new BinaryReader(file, Encoding.UTF8, leaveOpen: true);
        try
        {
            if (reader.ReadUInt32() != Magic) throw new InvalidDataException($"{path} is not a GGUF file.");
            uint version = reader.ReadUInt32();
            if (version is not (2 or 3)) throw new InvalidDataException($"{path} is GGUF version {version}, which this does not read.");
            ulong tensors = reader.ReadUInt64(), values = reader.ReadUInt64();

            uint alignment = DefaultAlignment;
            for (ulong i = 0; i < values; i++)
            {
                string key = ReadString(reader);
                var type = (ValueType)reader.ReadUInt32();
                if (key == AlignmentKey && type == ValueType.UInt32) alignment = reader.ReadUInt32();
                else Skip(reader, type);
            }

            var infos = new List<(string Name, ulong Offset)>(checked((int)tensors));
            for (ulong i = 0; i < tensors; i++)
            {
                string name = ReadString(reader);
                uint dimensions = reader.ReadUInt32();
                file.Seek(8L * dimensions + 4, SeekOrigin.Current);   // each dimension, then the type
                infos.Add((name, reader.ReadUInt64()));
            }

            long data = (file.Position + alignment - 1) / alignment * alignment;
            var byOffset = infos.OrderBy(t => t.Offset).ToList();
            var ranges = new List<TensorRange>(byOffset.Count);
            for (int i = 0; i < byOffset.Count; i++)
            {
                long start = data + (long)byOffset[i].Offset;
                long end = i + 1 < byOffset.Count ? data + (long)byOffset[i + 1].Offset : file.Length;
                ranges.Add(new TensorRange(byOffset[i].Name, start, end - start));
            }
            return ranges;
        }
        catch (EndOfStreamException ex) { throw new InvalidDataException($"{path}'s GGUF header is cut short.", ex); }
    }

    private static string ReadString(BinaryReader reader)
    {
        ulong length = reader.ReadUInt64();
        return Encoding.UTF8.GetString(reader.ReadBytes(checked((int)length)));
    }

    /// <summary>Steps over a value of <paramref name="type"/> — an array of fixed-size values in one seek, of strings one length at a time.</summary>
    private static void Skip(BinaryReader reader, ValueType type)
    {
        var stream = reader.BaseStream;
        switch (type)
        {
            case ValueType.String:
                stream.Seek((long)reader.ReadUInt64(), SeekOrigin.Current);
                break;
            case ValueType.Array:
                var element = (ValueType)reader.ReadUInt32();
                ulong count = reader.ReadUInt64();
                if (element is ValueType.String or ValueType.Array)
                    for (ulong i = 0; i < count; i++) Skip(reader, element);
                else stream.Seek(checked((long)count * SizeOf(element)), SeekOrigin.Current);
                break;
            default:
                stream.Seek(SizeOf(type), SeekOrigin.Current);
                break;
        }
    }

    private static int SizeOf(ValueType type) => type switch
    {
        ValueType.UInt8 or ValueType.Int8 or ValueType.Bool => 1,
        ValueType.UInt16 or ValueType.Int16 => 2,
        ValueType.UInt32 or ValueType.Int32 or ValueType.Float32 => 4,
        ValueType.UInt64 or ValueType.Int64 or ValueType.Float64 => 8,
        _ => throw new InvalidDataException($"A GGUF value of type {(uint)type}, which this does not read."),
    };
}
