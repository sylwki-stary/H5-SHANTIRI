using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Shantiri.Assets.Exchange;

/// <summary>Plik .glb: opis w JSON i dane binarne obok. Format opisuje specyfikacja glTF 2.0, rozdział 4.</summary>
internal sealed record GlbFile(JsonObject Json, byte[] Data)
{
    private const uint Magic = 0x46546C67, JsonChunk = 0x4E4F534A, DataChunk = 0x004E4942; // "glTF", "JSON", "BIN"
    private const int HeaderSize = 12, ChunkHeaderSize = 8;

    /// <exception cref="InvalidDataException">Plik jest ucięty albo to nie jest .glb.</exception>
    public static GlbFile Read(byte[] file)
    {
        if (file.Length < HeaderSize || U32(file, 0) != Magic)
            throw new InvalidDataException("To nie jest plik .glb. Przy eksporcie z Blendera wybierz format „glTF Binary (.glb)”.");
        if (U32(file, 4) != 2)
            throw new InvalidDataException("Plik .glb ma starą wersję. Potrzebny jest glTF 2.0.");
        // Edytor mógł jeszcze nie skończyć zapisu.
        if (U32(file, 8) > file.Length)
            throw new InvalidDataException("Plik .glb jest ucięty.");

        JsonObject? json = null;
        byte[] data = [];
        for (var at = HeaderSize; at + ChunkHeaderSize <= file.Length;)
        {
            var (size, kind) = (U32(file, at), U32(file, at + 4));
            at += ChunkHeaderSize;
            if (at + (long)size > file.Length)
                throw new InvalidDataException("Plik .glb jest ucięty.");
            var chunk = file.AsSpan(at, (int)size);
            if (kind == JsonChunk && json is null)
                json = Parse(chunk);
            else if (kind == DataChunk && data.Length == 0)
                data = chunk.ToArray();
            at += (int)size;
        }
        return json is null ? throw new InvalidDataException("Plik .glb nie ma opisu sceny.") : new(json, data);
    }

    public byte[] Write()
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(Json);
        var (jsonSize, dataSize) = (Align(json.Length), Align(Data.Length));
        var file = new byte[HeaderSize + ChunkHeaderSize + jsonSize + ChunkHeaderSize + dataSize];
        Put(0, Magic);
        Put(4, 2);
        Put(8, (uint)file.Length);
        Put(HeaderSize, (uint)jsonSize);
        Put(HeaderSize + 4, JsonChunk);
        var at = HeaderSize + ChunkHeaderSize;
        file.AsSpan(at, jsonSize).Fill((byte)' ');
        json.CopyTo(file, at);
        at += jsonSize;
        Put(at, (uint)dataSize);
        Put(at + 4, DataChunk);
        Data.CopyTo(file, at + ChunkHeaderSize);
        return file;

        void Put(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(at), value);
    }

    public static int Align(int size) => size + 3 & ~3;

    private static JsonObject Parse(ReadOnlySpan<byte> json)
    {
        try
        {
            return JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Opis sceny w pliku .glb jest pusty.");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("Opis sceny w pliku .glb jest uszkodzony.", e);
        }
    }

    private static uint U32(byte[] file, int at) => BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at));
}
