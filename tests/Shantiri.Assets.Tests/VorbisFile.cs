namespace Shantiri.Assets.Tests;

/// <summary>Najprostszy plik Ogg Vorbis: jeden kanał, płaska obwiednia i jeden prążek widma w każdym pakiecie.</summary>
internal static class VorbisFile
{
    public const int BlockSize = 64;

    /// <param name="bin">Który prążek ma wartość 1.</param>
    /// <param name="height">Poziom obwiedni, od 0 do 255.</param>
    /// <param name="length">Liczba próbek z ostatniej strony albo zero, gdy wynika z pakietów.</param>
    public static byte[] Create(int bin, int height, int packets, int length = 0) =>
    [
        .. Page(0, 0, CreateIdentification()),
        .. Page(1, 0, [3, .. "vorbis"u8, .. new byte[8], 1], CreateSetup()),
        .. Page(2, length > 0 ? length : (packets - 1) * BlockSize / 2, [.. Enumerable.Repeat(CreatePacket(bin, height), packets)]),
    ];

    private static byte[] Page(int number, long end, params byte[][] packets) =>
    [
        .. "OggS"u8, 0, 0, .. BitConverter.GetBytes(end), 7, 0, 0, 0, .. BitConverter.GetBytes(number), 0, 0, 0, 0,
        (byte)packets.Sum(packet => packet.Length / 255 + 1),
        .. packets.SelectMany(packet => Enumerable.Repeat((byte)255, packet.Length / 255).Append((byte)(packet.Length % 255))),
        .. packets.SelectMany(packet => packet),
    ];

    private static byte[] CreateIdentification() =>
        [1, .. "vorbis"u8, 0, 0, 0, 0, 1, .. BitConverter.GetBytes(22050), .. new byte[12], 0x66, 1]; // oba rozmiary bloku: 2 do potęgi 6

    private static byte[] CreateSetup()
    {
        var bits = new BitWriter([5, .. "vorbis"u8]);
        bits.Add(8, 1); // dwie książki
        AddBook(0);
        AddBook(1);
        bits.Add(4, 1); // wartości z siatki: od 0, co 1, po jednym bicie: 0 i 1
        bits.Add(32, 0);
        bits.Add(32, 1 | 788u << 21);
        bits.Add(4, 0);
        bits.Add(1, 0);
        bits.Add(1, 0);
        bits.Add(1, 1);

        bits.Add(6, 0); // pole bez znaczenia
        bits.Add(16, 0);

        bits.Add(6, 0); // obwiednia z samych końców: 0 i 32
        bits.Add(16, 1);
        bits.Add(5, 0);
        bits.Add(2, 0);
        bits.Add(4, 5);

        bits.Add(6, 0); // jeden odcinek na całe widmo, jedna klasa, książka 1 w pierwszym przejściu
        bits.Add(16, 1);
        bits.Add(24, 0);
        bits.Add(24, BlockSize / 2);
        bits.Add(24, BlockSize / 2 - 1);
        bits.Add(6, 0);
        bits.Add(8, 0);
        bits.Add(3, 1);
        bits.Add(1, 0);
        bits.Add(8, 1);

        bits.Add(6, 0); // układ kanałów
        bits.Add(16, 0);
        bits.Add(1, 0);
        bits.Add(1, 0);
        bits.Add(2, 0);
        bits.Add(24, 0);

        bits.Add(6, 0); // jeden tryb
        bits.Add(1, 0);
        bits.Add(32, 0);
        bits.Add(8, 0);
        bits.Add(1, 1);
        return bits.ToArray();

        // Dwa wpisy, każdy z kodem o długości jednego bitu.
        void AddBook(int number)
        {
            bits.Add(24, 0x564342);
            bits.Add(16, 1);
            bits.Add(24, 2);
            bits.Add(1, 0);
            bits.Add(1, 0);
            bits.Add(5, 0);
            bits.Add(5, 0);
            if (number == 0)
                bits.Add(4, 0);
        }
    }

    private static byte[] CreatePacket(int bin, int height)
    {
        var bits = new BitWriter([]);
        bits.Add(1, 0); // dźwięk
        bits.Add(1, 1); // kanał nie milczy
        bits.Add(8, (uint)height);
        bits.Add(8, (uint)height);
        bits.Add(1, 0); // klasa odcinka
        for (var i = 0; i < BlockSize / 2; i++)
            bits.Add(1, i == bin ? 1u : 0);
        return bits.ToArray();
    }

    private sealed class BitWriter(byte[] start)
    {
        private readonly List<bool> _bits = [];

        public void Add(int count, uint value)
        {
            for (var i = 0; i < count; i++)
                _bits.Add((value >> i & 1) != 0);
        }

        public byte[] ToArray() => [.. start, .. _bits.Chunk(8).Select(part => (byte)part.Select((bit, i) => bit ? 1 << i : 0).Sum())];
    }
}
