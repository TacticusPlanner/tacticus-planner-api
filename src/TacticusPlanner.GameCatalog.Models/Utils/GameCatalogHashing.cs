using System.Buffers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TacticusPlanner.GameCatalog.Utils;

/// <summary>
/// Content hashing for the catalog: order-independent canonical-JSON hashes (so reformatting never
/// changes a hash, but content does) plus the aggregate snapshot hash. These back the per-dataset ETags
/// and the manifest <c>sourceHash</c>.
/// <para>
/// Player-data sync hashes every chunk on each sync, so the canonical path keeps its working memory pooled: the value
/// is serialized into a rented buffer and parsed in place, and object properties are sorted in a rented array by their
/// raw UTF-8 names. The bytes hashed are the same as sorting with <c>OrderBy(Name, StringComparer.Ordinal)</c>.
/// </para>
/// </summary>
public static class GameCatalogHashing
{
    public static string ComputeCanonicalJsonHash<T>(T value, JsonSerializerOptions options)
    {
        // Not SerializeToElement: that copies the payload into a new document every call. Parsing the rented buffer
        // in place keeps both the payload and the document's metadata in pools.
        using var serialized = new PooledBufferWriter();
        using (var writer = new Utf8JsonWriter(serialized, new JsonWriterOptions { Encoder = options.Encoder, SkipValidation = true }))
        {
            JsonSerializer.Serialize(writer, value, options);
        }

        using var document = JsonDocument.Parse(serialized.WrittenMemory, new JsonDocumentOptions { MaxDepth = options.MaxDepth });

        return ComputeCanonicalJsonHash(document.RootElement);
    }

    public static string ComputeCanonicalJsonHash(JsonElement element)
    {
        using var canonical = new PooledBufferWriter();
        using (var writer = new Utf8JsonWriter(canonical))
        {
            WriteCanonicalValue(writer, element);
        }

        return ComputeSha256Hex(canonical.WrittenMemory.Span);
    }

    public static string ComputeSnapshotHash(
        string version,
        string schemaVersion,
        string gameVersion,
        IReadOnlyDictionary<string, string> datasetHashes
    )
    {
        var builder = new StringBuilder()
            .Append("version:")
            .Append(version)
            .Append('\n')
            .Append("schemaVersion:")
            .Append(schemaVersion)
            .Append('\n')
            .Append("gameVersion:")
            .Append(gameVersion)
            .Append('\n');

        foreach (var (key, hash) in datasetHashes.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            builder
                .Append(key)
                .Append(':')
                .Append(hash)
                .Append('\n');
        }

        return ComputeSha256Hex(Encoding.UTF8.GetBytes(builder.ToString()));
    }

    private static string ComputeSha256Hex(ReadOnlySpan<byte> bytes)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(bytes, hash);

        return Convert.ToHexStringLower(hash);
    }

    private static void WriteCanonicalValue(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                WriteSortedProperties(writer, element);
                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteCanonicalValue(writer, item);
                }

                writer.WriteEndArray();
                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static void WriteSortedProperties(Utf8JsonWriter writer, JsonElement element)
    {
        var count = element.GetPropertyCount();
        if (count == 0)
        {
            return;
        }

        var rented = ArrayPool<SortableProperty>.Shared.Rent(count);
        var properties = rented.AsSpan(0, count);
        try
        {
            var index = 0;
            foreach (var property in element.EnumerateObject())
            {
                properties[index] = new SortableProperty(property, index);
                index++;
            }

            properties.Sort(SortableProperty.Compare);
            foreach (ref readonly var entry in properties)
            {
                if (entry.IsPlain)
                {
                    writer.WritePropertyName(JsonMarshal.GetRawUtf8PropertyName(entry.Property));
                }
                else
                {
                    writer.WritePropertyName(entry.Property.Name);
                }

                WriteCanonicalValue(writer, entry.Property.Value);
            }
        }
        finally
        {
            // The entries hold the document; clear them so the pool does not keep it alive.
            properties.Clear();
            ArrayPool<SortableProperty>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// A property with its position in the object. A plain name (ASCII, no escape sequences) is compared by its raw
    /// UTF-8 bytes, which orders ASCII exactly as ordinal string comparison does without allocating the name. Any
    /// other name falls back to the unescaped string, and equal names keep their source order, so the result always
    /// matches a stable ordinal sort by <see cref="JsonProperty.Name"/>.
    /// </summary>
    private readonly struct SortableProperty
    {
        public SortableProperty(JsonProperty property, int index)
        {
            Property = property;
            Index = index;
            var rawName = JsonMarshal.GetRawUtf8PropertyName(property);
            IsPlain = !rawName.Contains((byte)'\\') && Ascii.IsValid(rawName);
        }

        public JsonProperty Property { get; }

        public int Index { get; }

        public bool IsPlain { get; }

        public static int Compare(SortableProperty left, SortableProperty right)
        {
            var byName = left.IsPlain && right.IsPlain
                ? JsonMarshal.GetRawUtf8PropertyName(left.Property).SequenceCompareTo(JsonMarshal.GetRawUtf8PropertyName(right.Property))
                : string.CompareOrdinal(left.Property.Name, right.Property.Name);

            return byName != 0 ? byName : left.Index.CompareTo(right.Index);
        }
    }

    /// <summary>An <see cref="IBufferWriter{T}"/> over arrays rented from <see cref="ArrayPool{T}.Shared"/>.</summary>
    private sealed class PooledBufferWriter : IBufferWriter<byte>, IDisposable
    {
        private const int InitialCapacity = 16 * 1024;

        private byte[] buffer = ArrayPool<byte>.Shared.Rent(InitialCapacity);
        private int written;

        public ReadOnlyMemory<byte> WrittenMemory => buffer.AsMemory(0, written);

        public void Advance(int count) => written += count;

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            EnsureCapacity(sizeHint);
            return buffer.AsMemory(written);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            EnsureCapacity(sizeHint);
            return buffer.AsSpan(written);
        }

        public void Dispose()
        {
            ArrayPool<byte>.Shared.Return(buffer);
            buffer = [];
            written = 0;
        }

        private void EnsureCapacity(int sizeHint)
        {
            var needed = written + Math.Max(sizeHint, 1);
            if (needed <= buffer.Length)
            {
                return;
            }

            var larger = ArrayPool<byte>.Shared.Rent(Math.Max(needed, buffer.Length * 2));
            buffer.AsSpan(0, written).CopyTo(larger);
            ArrayPool<byte>.Shared.Return(buffer);
            buffer = larger;
        }
    }
}
