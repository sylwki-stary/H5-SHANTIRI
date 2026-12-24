namespace Shantiri.Assets.Files;

/// <summary>Suma kontrolna CRC-32: ta sama w ZIP, w PNG i w plikach Granny.</summary>
internal static class Crc32
{
    private static readonly uint[] Table = CreateTable();

    public static uint Get(ReadOnlySpan<byte> data)
    {
        var crc = uint.MaxValue;
        foreach (var value in data)
            crc = Table[(byte)(crc ^ value)] ^ crc >> 8;
        return ~crc;
    }

    private static uint[] CreateTable()
    {
        var table = new uint[256];
        for (var i = 0u; i < table.Length; i++)
        {
            var value = i;
            for (var bit = 0; bit < 8; bit++)
                value = (value & 1) != 0 ? value >> 1 ^ 0xEDB88320 : value >> 1;
            table[i] = value;
        }
        return table;
    }
}
