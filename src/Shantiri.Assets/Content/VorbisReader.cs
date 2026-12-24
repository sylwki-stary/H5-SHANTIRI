using System.Buffers.Binary;
using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Czyta Ogg Vorbis według opisu formatu Vorbis I (xiph.org). Gra robi to przez FMOD, którego program nie używa.</summary>
internal static class VorbisReader
{
    private const int MaxChannels = 8;

    // Tyle zajmuje w pamięci godzina muzyki. Większa liczba oznacza uszkodzony plik.
    private const long MaxSamples = 3600L * 48000 * 2;

    public static SoundContent Read(byte[] file)
    {
        var (packets, end) = ReadPackets(file);
        if (packets.Count < 3)
            throw new InvalidDataException("Plik OGG nie ma nagłówków dźwięku.");
        var stream = new VorbisStream(packets[0], packets[2]);
        var (channels, samples) = (stream.Channels, new List<short>());
        foreach (var packet in packets.Skip(3))
        {
            foreach (var value in stream.Decode(packet))
                samples.Add((short)Math.Clamp(MathF.Round(value * 32768), short.MinValue, short.MaxValue));
            if (samples.Count > MaxSamples)
                throw new InvalidDataException("Plik OGG jest dłuższy niż godzina.");
        }
        // Ostatni pakiet jest dopełniony, a prawdziwą długość podaje ostatnia strona.
        var length = end > 0 && end * channels < samples.Count ? (int)end * channels : samples.Count;
        return new(channels, stream.Rate, [.. samples[..length]], "OGG Vorbis");
    }

    /// <summary>Dzieli plik na strony i składa z nich pakiety pierwszego strumienia. Ucięty koniec pomija.</summary>
    private static (List<byte[]> Packets, long End) ReadPackets(byte[] file)
    {
        const int header = 27;
        var (packets, packet, end) = (new List<byte[]>(), new List<byte>(), 0L);
        uint? stream = null;
        for (var at = 0; at + header <= file.Length && file.AsSpan(at, 4).SequenceEqual("OggS"u8);)
        {
            var (granule, serial, count) = (BinaryPrimitives.ReadInt64LittleEndian(file.AsSpan(at + 6)), BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at + 14)), file[at + 26]);
            var body = at + header + count;
            if (body > file.Length)
                break;
            var isWanted = serial == (stream ??= serial);
            foreach (var size in file.AsSpan(at + header, count))
            {
                if (isWanted)
                {
                    packet.AddRange(file.AsSpan(Math.Min(body, file.Length), Math.Clamp(file.Length - body, 0, size)));
                    // Kawałek krótszy niż 255 bajtów kończy pakiet.
                    if (size < 255 && body + size <= file.Length)
                    {
                        packets.Add([.. packet]);
                        packet.Clear();
                    }
                }
                body += size;
            }
            if (isWanted && granule > 0)
                end = granule;
            at = body;
        }
        return (packets, end);
    }

    /// <summary>Czyta bity od najmłodszego. Za końcem pakietu są same zera i <see cref="IsOver"/>.</summary>
    private sealed class BitReader(byte[] data)
    {
        private int _at;

        public bool IsOver => _at > data.Length * 8;

        public uint Peek(int count)
        {
            ulong value = 0;
            var first = _at >> 3;
            for (var i = 0; i < 5 && first + i < data.Length; i++)
                value |= (ulong)data[first + i] << (i * 8);
            return (uint)(value >> (_at & 7) & ((1UL << count) - 1));
        }

        public void Skip(int count) => _at += count;

        public int Read(int count)
        {
            var value = Peek(count);
            _at += count;
            return (int)value;
        }

        public bool ReadFlag() => Read(1) == 1;

        public void Expect(byte kind)
        {
            if (Read(8) != kind || !"vorbis".All(letter => Read(8) == letter))
                throw new InvalidDataException("Plik OGG nie zawiera dźwięku Vorbis.");
        }
    }

    /// <summary>Książka kodowa: kody Huffmana i wektory, które im odpowiadają.</summary>
    private sealed class Codebook
    {
        private const int FastBits = 10, MaxValues = 1 << 22;

        // Kod o długości do 10 bitów od razu daje wynik. Dłuższe idą gałęziami drzewa.
        private readonly int[] _fast = new int[1 << FastBits];
        private readonly byte[] _lengths;
        private readonly List<(int Zero, int One)> _tree = [(0, 0)];

        public Codebook(BitReader bits)
        {
            if (bits.Read(24) != 0x564342)
                throw new InvalidDataException("Plik OGG ma uszkodzoną książkę kodową.");
            (Dimensions, Entries) = (bits.Read(16), bits.Read(24));
            _lengths = new byte[Entries];
            if (bits.ReadFlag())
            {
                var length = bits.Read(5) + 1;
                for (var entry = 0; entry < Entries; length++)
                {
                    var count = bits.Read(BitLength(Entries - entry));
                    if (count > Entries - entry || length > 32)
                        throw new InvalidDataException("Plik OGG ma uszkodzoną książkę kodową.");
                    _lengths.AsSpan(entry, count).Fill((byte)length);
                    entry += count;
                }
            }
            else
            {
                var isSparse = bits.ReadFlag();
                for (var entry = 0; entry < Entries && !bits.IsOver; entry++)
                    if (!isSparse || bits.ReadFlag())
                        _lengths[entry] = (byte)(bits.Read(5) + 1);
            }
            BuildTree();
            ReadVectors(bits);
        }

        public int Dimensions { get; }
        public int Entries { get; }
        public float[]? Vectors { get; private set; }

        /// <returns>Numer wpisu albo -1 na końcu pakietu.</returns>
        public int Decode(BitReader bits)
        {
            var found = _fast[bits.Peek(FastBits)];
            if (found > 0)
                bits.Skip(_lengths[found - 1]);
            else
            {
                var node = 0;
                do
                {
                    var next = bits.ReadFlag() ? _tree[node].One : _tree[node].Zero;
                    if (next == 0 || bits.IsOver)
                        return -1;
                    (node, found) = next > 0 ? (next, 0) : (0, -next);
                }
                while (found == 0);
            }
            return bits.IsOver ? -1 : found - 1;
        }

        /// <summary>Każdy wpis dostaje pierwszy wolny kod swojej długości. W drzewie liczba dodatnia to gałąź, a ujemna wpis.</summary>
        private void BuildTree()
        {
            var used = _lengths.Count(length => length > 0);
            var free = new uint[33];
            var isFirst = true;
            for (var entry = 0; entry < Entries; entry++)
            {
                int length = _lengths[entry];
                if (length == 0)
                    continue;
                uint code;
                if (isFirst)
                {
                    code = 0;
                    for (var i = 1; i <= length; i++)
                        free[i] = 1u << (32 - i);
                    isFirst = false;
                }
                else
                {
                    var from = length;
                    while (from > 0 && free[from] == 0)
                        from--;
                    if (from == 0)
                        throw new InvalidDataException("Plik OGG ma za dużo kodów w książce kodowej.");
                    (code, free[from]) = (free[from], 0);
                    for (var i = length; i > from; i--)
                        free[i] = code + (1u << (32 - i));
                }
                AddCode(code, length, entry);
                // Jedyny kod w książce ma jeden bit i nie ma znaczenia, jaki on jest.
                if (used == 1 && length == 1)
                    AddCode(1u << 31, length, entry);
            }
        }

        private void AddCode(uint code, int length, int entry)
        {
            var node = 0;
            for (var i = 0; i < length; i++)
            {
                var isOne = (code >> (31 - i) & 1) != 0;
                var next = i == length - 1 ? -entry - 1 : isOne ? _tree[node].One : _tree[node].Zero;
                if (next == 0)
                {
                    next = _tree.Count;
                    _tree.Add((0, 0));
                }
                _tree[node] = isOne ? _tree[node] with { One = next } : _tree[node] with { Zero = next };
                node = next;
            }
            if (length > FastBits)
                return;
            // W pliku pierwszy bit kodu jest najmłodszy.
            uint reversed = 0;
            for (var i = 0; i < length; i++)
                reversed |= (code >> (31 - i) & 1) << i;
            for (var i = reversed; i < _fast.Length; i += 1u << length)
                _fast[i] = entry + 1;
        }

        private void ReadVectors(BitReader bits)
        {
            var kind = bits.Read(4);
            if (kind == 0)
                return;
            if (kind > 2)
                throw new InvalidDataException("Plik OGG ma nieznany rodzaj książki kodowej.");
            var (smallest, step, size, isSum) = (ReadFloat(bits), ReadFloat(bits), bits.Read(4) + 1, bits.ReadFlag());
            if ((long)Entries * Dimensions > MaxValues)
                throw new InvalidDataException("Plik OGG ma za dużą książkę kodową.");
            var steps = new int[kind == 1 ? FindGridSide(Entries, Dimensions) : Entries * Dimensions];
            for (var i = 0; i < steps.Length; i++)
                steps[i] = bits.Read(size);
            Vectors = new float[Entries * Dimensions];
            for (var entry = 0; entry < Entries; entry++)
            {
                var (last, divisor) = (0f, 1L);
                for (var i = 0; i < Dimensions; i++)
                {
                    var at = entry * Dimensions + i;
                    var value = steps[kind == 1 ? entry / divisor % steps.Length : at] * step + smallest + last;
                    Vectors[at] = value;
                    if (isSum)
                        last = value;
                    divisor = Math.Min(divisor * steps.Length, int.MaxValue);
                }
            }
        }

        /// <summary>Największa liczba, której potęga o tym wykładniku nie przekracza liczby wpisów.</summary>
        private static int FindGridSide(int entries, int dimensions)
        {
            if (entries == 0 || dimensions == 0)
                return 0;
            var side = 1;
            while (BigInteger.Pow(side + 1, dimensions) <= entries)
                side++;
            return side;
        }

        private static float ReadFloat(BitReader bits)
        {
            var packed = (uint)bits.Read(32);
            var value = MathF.ScaleB(packed & 0x1FFFFF, (int)(packed >> 21 & 0x3FF) - 788);
            return packed >> 31 != 0 ? -value : value;
        }
    }

    /// <summary>Obwiednia widma: łamana na kilkudziesięciu punktach, w skali logarytmicznej.</summary>
    private sealed class Floor
    {
        private static readonly int[] Ranges = [256, 128, 86, 64];
        private static readonly float[] Levels = [.. Enumerable.Range(0, 256).Select(i => MathF.Pow(10, (i - 255) * 7f / 256))];

        private readonly int[] _partitions;
        private readonly (int Dimensions, int Bits, int Master, int[] Books)[] _classes;
        private readonly int _multiplier;
        private readonly int[] _places;
        private readonly int[] _order;
        private readonly (int Low, int High)[] _neighbors;

        public Floor(BitReader bits, int bookCount)
        {
            if (bits.Read(16) != 1)
                throw new InvalidDataException("Plik OGG używa starego opisu widma (floor 0), którego program nie czyta.");
            _partitions = [.. Enumerable.Range(0, bits.Read(5)).Select(_ => bits.Read(4))];
            _classes = new (int, int, int, int[])[_partitions.Length == 0 ? 0 : _partitions.Max() + 1];
            for (var i = 0; i < _classes.Length; i++)
            {
                var (dimensions, choice) = (bits.Read(3) + 1, bits.Read(2));
                var master = choice > 0 ? bits.Read(8) : 0;
                int[] books = [.. Enumerable.Range(0, 1 << choice).Select(_ => bits.Read(8) - 1)];
                if (master >= bookCount || books.Any(book => book >= bookCount))
                    throw new InvalidDataException("Plik OGG wskazuje książkę kodową, której nie ma.");
                _classes[i] = (dimensions, choice, master, books);
            }
            _multiplier = bits.Read(2) + 1;
            var size = bits.Read(4);
            var places = new List<int> { 0, 1 << size };
            foreach (var partition in _partitions)
                for (var i = 0; i < _classes[partition].Dimensions; i++)
                    places.Add(bits.Read(size));
            _places = [.. places];
            _order = [.. Enumerable.Range(0, _places.Length).OrderBy(i => _places[i])];
            _neighbors = new (int, int)[_places.Length];
            for (var i = 2; i < _places.Length; i++)
            {
                var (low, high) = (0, 1);
                for (var j = 0; j < i; j++)
                {
                    if (_places[j] < _places[i] && _places[j] > _places[low])
                        low = j;
                    if (_places[j] > _places[i] && _places[j] < _places[high])
                        high = j;
                }
                _neighbors[i] = (low, high);
            }
        }

        /// <returns>Wysokości punktów albo null, gdy kanał w tym pakiecie milczy.</returns>
        public int[]? Read(BitReader bits, Codebook[] books)
        {
            if (!bits.ReadFlag())
                return null;
            var values = new int[_places.Length];
            var first = BitLength(Ranges[_multiplier - 1] - 1);
            (values[0], values[1]) = (bits.Read(first), bits.Read(first));
            var at = 2;
            foreach (var partition in _partitions)
            {
                var (dimensions, choice, master, choices) = _classes[partition];
                var chosen = choice > 0 ? books[master].Decode(bits) : 0;
                if (chosen < 0)
                    return null;
                for (var i = 0; i < dimensions; i++, chosen >>= choice)
                {
                    var book = choices[chosen & (1 << choice) - 1];
                    var value = book >= 0 ? books[book].Decode(bits) : 0;
                    if (value < 0)
                        return null;
                    values[at++] = value;
                }
            }
            return bits.IsOver ? null : values;
        }

        /// <summary>Mnoży widmo przez obwiednię.</summary>
        public void Apply(int[] values, Span<float> spectrum)
        {
            var range = Ranges[_multiplier - 1];
            var (heights, isUsed) = (new int[values.Length], new bool[values.Length]);
            (heights[0], heights[1], isUsed[0], isUsed[1]) = (values[0], values[1], true, true);
            for (var i = 2; i < values.Length; i++)
            {
                var (low, high) = _neighbors[i];
                var expected = FindHeight(_places[low], heights[low], _places[high], heights[high], _places[i]);
                var (above, below, value) = (range - expected, expected, values[i]);
                heights[i] = expected;
                if (value == 0)
                    continue;
                (isUsed[low], isUsed[high], isUsed[i]) = (true, true, true);
                heights[i] = value >= 2 * Math.Min(above, below) ? above > below ? value - below + expected : expected - value + above - 1
                    : value % 2 == 1 ? expected - (value + 1) / 2 : expected + value / 2;
            }

            var (x, y) = (0, heights[0] * _multiplier);
            foreach (var i in _order.AsSpan(1))
                if (isUsed[i])
                {
                    var (nextX, nextY) = (_places[i], heights[i] * _multiplier);
                    Draw(spectrum, x, y, nextX, nextY);
                    (x, y) = (nextX, nextY);
                }
            if (x < spectrum.Length)
                Draw(spectrum, x, y, spectrum.Length, y);
        }

        private static int FindHeight(int x0, int y0, int x1, int y1, int x)
        {
            var (rise, width) = (y1 - y0, x1 - x0);
            var change = Math.Abs(rise) * (x - x0) / width;
            return rise < 0 ? y0 - change : y0 + change;
        }

        /// <summary>Odcinek liczony na liczbach całkowitych, dokładnie tak, jak w opisie formatu.</summary>
        private static void Draw(Span<float> spectrum, int x0, int y0, int x1, int y1)
        {
            var (rise, width) = (y1 - y0, x1 - x0);
            if (width <= 0)
                return;
            var step = rise / width;
            var (part, error, y) = (Math.Abs(rise) - Math.Abs(step) * width, 0, y0);
            for (var x = x0; x < Math.Min(x1, spectrum.Length); x++)
            {
                spectrum[x] *= Levels[Math.Clamp(y, 0, 255)];
                error += part;
                y += step;
                if (error >= width)
                {
                    error -= width;
                    y += rise < 0 ? -1 : 1;
                }
            }
        }
    }

    /// <summary>Szczegóły widma, które zostają po odjęciu obwiedni.</summary>
    private sealed class Residue
    {
        private const int Passes = 8;

        private readonly int _kind, _begin, _end, _size, _classCount, _classBook;
        private readonly int[][] _books;

        public Residue(BitReader bits, Codebook[] books)
        {
            _kind = bits.Read(16);
            (_begin, _end, _size, _classCount, _classBook) = (bits.Read(24), bits.Read(24), bits.Read(24) + 1, bits.Read(6) + 1, bits.Read(8));
            int[] uses = [.. Enumerable.Range(0, _classCount).Select(_ => bits.Read(3) | (bits.ReadFlag() ? bits.Read(5) << 3 : 0))];
            _books = [.. uses.Select(use => Enumerable.Range(0, Passes).Select(pass => (use >> pass & 1) != 0 ? bits.Read(8) : -1).ToArray())];
            if (_kind > 2 || _end < _begin || _classBook >= books.Length || books[_classBook].Dimensions == 0
                || _books.SelectMany(list => list).Any(book => book >= 0 && (book >= books.Length || books[book].Vectors is null || books[book].Dimensions == 0)))
                throw new InvalidDataException("Plik OGG ma uszkodzony opis widma.");
        }

        /// <param name="isSilent">Kanały, których ten pakiet nie zapisuje.</param>
        public void Read(BitReader bits, Codebook[] books, float[][] channels, bool[] isSilent, int length)
        {
            if (_kind != 2)
            {
                Read(bits, books, channels, isSilent, length, (vector, book, at, target) => Add(books[book], vector, target, at));
                return;
            }
            if (isSilent.All(silent => silent))
                return;
            // Rodzaj 2 zapisuje wszystkie kanały na zmianę, jako jeden.
            var joined = new float[length * channels.Length];
            Read(bits, books, [joined], [false], joined.Length, (vector, book, at, target) => Add(books[book], vector, target, at));
            for (var i = 0; i < joined.Length; i++)
                channels[i % channels.Length][i / channels.Length] = joined[i];
        }

        private delegate void Adder(int entry, int book, int at, float[] target);

        private void Read(BitReader bits, Codebook[] books, float[][] channels, bool[] isSilent, int length, Adder add)
        {
            var (begin, end) = (Math.Min(_begin, length), Math.Min(_end, length));
            var count = (end - begin) / _size;
            var group = books[_classBook].Dimensions;
            var classes = channels.Select(_ => new int[count + group]).ToArray();
            for (var pass = 0; pass < Passes; pass++)
                for (var partition = 0; partition < count;)
                {
                    if (pass == 0)
                        for (var c = 0; c < channels.Length; c++)
                        {
                            if (isSilent[c])
                                continue;
                            var packed = books[_classBook].Decode(bits);
                            if (packed < 0)
                                return;
                            for (var i = group - 1; i >= 0; i--, packed /= _classCount)
                                classes[c][partition + i] = packed % _classCount;
                        }
                    for (var i = 0; i < group && partition < count; i++, partition++)
                        for (var c = 0; c < channels.Length; c++)
                        {
                            if (isSilent[c] || _books[classes[c][partition]][pass] is not (>= 0 and var book))
                                continue;
                            var (at, dimensions) = (begin + partition * _size, books[book].Dimensions);
                            for (var done = 0; done < _size; done += dimensions)
                            {
                                var entry = books[book].Decode(bits);
                                if (entry < 0)
                                    return;
                                add(entry, book, _kind == 0 ? at + done / dimensions : at + done, channels[c]);
                            }
                        }
                }
        }

        private void Add(Codebook book, int entry, float[] target, int at)
        {
            // W rodzaju 0 kolejne liczby wektora są rozłożone co stały odstęp.
            var step = _kind == 0 ? _size / book.Dimensions : 1;
            var vector = book.Vectors.AsSpan(entry * book.Dimensions, book.Dimensions);
            for (var i = 0; i < vector.Length && at + i * step < target.Length; i++)
                target[at + i * step] += vector[i];
        }
    }

    private sealed record Mapping((int Strong, int Angle)[] Couples, int[] Groups, (int Floor, int Residue)[] Parts);

    /// <summary>Odwrotne przekształcenie MDCT jednego rozmiaru bloku, policzone szybką transformatą Fouriera.</summary>
    internal sealed class Mdct
    {
        private readonly int _half;
        private readonly Complex32[] _twist, _turns, _work;
        private readonly float[] _wave;

        /// <param name="size">Rozmiar bloku, potęga dwójki od 8 w górę.</param>
        public Mdct(int size)
        {
            _half = size / 2;
            var count = size / 4;
            _twist = [.. Enumerable.Range(0, count).Select(i => Complex32.Turn(-Math.PI * (4 * i + 0.5) / (4 * _half)))];
            _turns = [.. Enumerable.Range(0, count / 2).Select(i => Complex32.Turn(-2 * Math.PI * i / count))];
            (_work, _wave) = (new Complex32[count], new float[_half]);
        }

        /// <param name="spectrum">Połowa rozmiaru bloku.</param>
        /// <param name="output">Cały blok.</param>
        public void Run(ReadOnlySpan<float> spectrum, Span<float> output)
        {
            var (count, bits) = (_work.Length, BitOperations.Log2((uint)_work.Length));
            for (var i = 0; i < count; i++)
            {
                var target = bits == 0 ? 0 : (int)(Reverse((uint)i) >> (32 - bits));
                _work[target] = new Complex32(spectrum[2 * i], spectrum[_half - 1 - 2 * i]) * _twist[i];
            }
            for (var size = 2; size <= count; size *= 2)
                for (int start = 0, stride = count / size; start < count; start += size)
                    for (var i = 0; i < size / 2; i++)
                    {
                        ref var first = ref _work[start + i];
                        ref var second = ref _work[start + i + size / 2];
                        var turned = second * _turns[i * stride];
                        (first, second) = (first + turned, first - turned);
                    }
            for (var i = 0; i < count; i++)
            {
                var value = _work[i] * _twist[i];
                (_wave[2 * i], _wave[_half - 1 - 2 * i]) = (value.Real, -value.Imaginary);
            }
            // Z fali o połowie rozmiaru powstaje cały blok, bo reszta to jej odbicia.
            for (var i = 0; i < output.Length; i++)
            {
                var at = i + _half / 2;
                output[i] = at < _half ? _wave[at] : at < 2 * _half ? -_wave[2 * _half - 1 - at] : -_wave[at - 2 * _half];
            }
        }

        private static uint Reverse(uint value)
        {
            value = (value >> 1 & 0x55555555) | (value & 0x55555555) << 1;
            value = (value >> 2 & 0x33333333) | (value & 0x33333333) << 2;
            value = (value >> 4 & 0x0F0F0F0F) | (value & 0x0F0F0F0F) << 4;
            return BinaryPrimitives.ReverseEndianness(value);
        }

        private readonly record struct Complex32(float Real, float Imaginary)
        {
            public static Complex32 Turn(double angle) => new((float)Math.Cos(angle), (float)Math.Sin(angle));
            public static Complex32 operator +(Complex32 a, Complex32 b) => new(a.Real + b.Real, a.Imaginary + b.Imaginary);
            public static Complex32 operator -(Complex32 a, Complex32 b) => new(a.Real - b.Real, a.Imaginary - b.Imaginary);
            public static Complex32 operator *(Complex32 a, Complex32 b) =>
                new(a.Real * b.Real - a.Imaginary * b.Imaginary, a.Real * b.Imaginary + a.Imaginary * b.Real);
        }
    }

    /// <summary>Nagłówki i stan dekodera. Kolejne pakiety nakładają się na siebie połową bloku.</summary>
    private sealed class VorbisStream
    {
        private readonly int[] _sizes;
        private readonly Mdct[] _transforms;
        private readonly float[][] _slopes;
        private readonly Codebook[] _books;
        private readonly Floor[] _floors;
        private readonly Residue[] _residues;
        private readonly Mapping[] _mappings;
        private readonly (bool IsLong, int Mapping)[] _modes;
        private readonly float[][] _spectra, _blocks, _tails;
        private int _tailLength;

        public VorbisStream(byte[] identification, byte[] setup)
        {
            var bits = new BitReader(identification);
            bits.Expect(1);
            if (bits.Read(32) != 0)
                throw new InvalidDataException("Plik OGG ma nieznaną wersję formatu Vorbis.");
            (Channels, Rate) = (bits.Read(8), bits.Read(32));
            bits.Skip(96); // przepływność nie ma znaczenia przy odczycie
            _sizes = [1 << bits.Read(4), 1 << bits.Read(4)];
            if (Channels is < 1 or > MaxChannels || Rate is < 1000 or > 384000 || _sizes[0] < 64 || _sizes[1] > 8192 || _sizes[0] > _sizes[1])
                throw new InvalidDataException("Plik OGG ma nieprawidłowy opis formatu.");
            _transforms = [new(_sizes[0]), new(_sizes[1])];
            // Zbocze okna: narasta przez połowę bloku, a opada tak samo w odwrotnej kolejności.
            _slopes = [.. _sizes.Select(size => Enumerable.Range(0, size / 2)
                .Select(i => (float)Math.Sin(Math.PI / 2 * Math.Pow(Math.Sin((i + 0.5) / size * Math.PI), 2))).ToArray())];

            bits = new(setup);
            bits.Expect(5);
            _books = ReadList(bits, 8, () => new Codebook(bits));
            ReadList(bits, 6, () => bits.Read(16)); // pole bez znaczenia
            _floors = ReadList(bits, 6, () => new Floor(bits, _books.Length));
            _residues = ReadList(bits, 6, () => new Residue(bits, _books));
            _mappings = ReadList(bits, 6, () => ReadMapping(bits));
            _modes = ReadList(bits, 6, () =>
            {
                var isLong = bits.ReadFlag();
                bits.Skip(32); // rodzaj okna i przekształcenia, zawsze zero
                return (isLong, bits.Read(8));
            });
            if (bits.IsOver || _modes.Any(mode => mode.Mapping >= _mappings.Length))
                throw new InvalidDataException("Plik OGG ma uszkodzone nagłówki.");
            _spectra = [.. Enumerable.Range(0, Channels).Select(_ => new float[_sizes[1] / 2])];
            _blocks = [.. Enumerable.Range(0, Channels).Select(_ => new float[_sizes[1]])];
            _tails = [.. Enumerable.Range(0, Channels).Select(_ => new float[_sizes[1] / 2])];
        }

        public int Channels { get; }
        public int Rate { get; }

        /// <returns>Gotowe próbki, kanały na zmianę. Pierwszy pakiet nic nie daje, bo nie ma się na co nałożyć.</returns>
        public float[] Decode(byte[] packet)
        {
            var bits = new BitReader(packet);
            if (packet.Length == 0 || bits.ReadFlag())
                return []; // To nie jest pakiet z dźwiękiem.
            var number = bits.Read(BitLength(_modes.Length - 1));
            if (number >= _modes.Length)
                return [];
            var mode = _modes[number];
            var size = _sizes[mode.IsLong ? 1 : 0];
            var (isPreviousLong, isNextLong) = mode.IsLong ? (bits.ReadFlag(), bits.ReadFlag()) : (false, false);

            ReadSpectra(bits, _mappings[mode.Mapping], size / 2);
            for (var c = 0; c < Channels; c++)
            {
                var block = _blocks[c].AsSpan(0, size);
                _transforms[mode.IsLong ? 1 : 0].Run(_spectra[c].AsSpan(0, size / 2), block);
                ApplyWindow(block, _slopes[isPreviousLong ? 1 : 0], _slopes[isNextLong ? 1 : 0]);
            }
            return Join(size);
        }

        private void ReadSpectra(BitReader bits, Mapping mapping, int length)
        {
            var envelopes = new int[]?[Channels];
            for (var c = 0; c < Channels; c++)
            {
                envelopes[c] = _floors[mapping.Parts[mapping.Groups[c]].Floor].Read(bits, _books);
                _spectra[c].AsSpan().Clear();
            }
            var isSilent = envelopes.Select(envelope => envelope is null).ToArray();
            foreach (var (strong, angle) in mapping.Couples)
                isSilent[strong] = isSilent[angle] = isSilent[strong] && isSilent[angle];
            for (var part = 0; part < mapping.Parts.Length; part++)
            {
                int[] members = [.. Enumerable.Range(0, Channels).Where(c => mapping.Groups[c] == part)];
                if (members.Length > 0)
                    _residues[mapping.Parts[part].Residue].Read(bits, _books, [.. members.Select(c => _spectra[c])], [.. members.Select(c => isSilent[c])], length);
            }
            foreach (var (strong, angle) in mapping.Couples.Reverse())
                Separate(_spectra[strong].AsSpan(0, length), _spectra[angle].AsSpan(0, length));
            for (var c = 0; c < Channels; c++)
                if (envelopes[c] is { } envelope)
                    _floors[mapping.Parts[mapping.Groups[c]].Floor].Apply(envelope, _spectra[c].AsSpan(0, length));
                else
                    _spectra[c].AsSpan().Clear();
        }

        /// <summary>Kanał główny i różnica między kanałami dają z powrotem oba kanały.</summary>
        private static void Separate(Span<float> strong, Span<float> angle)
        {
            for (var i = 0; i < strong.Length; i++)
            {
                var (m, a) = (strong[i], angle[i]);
                (strong[i], angle[i]) = m > 0 ? a > 0 ? (m, m - a) : (m + a, m) : a > 0 ? (m, m + a) : (m - a, m);
            }
        }

        /// <summary>Długi blok obok krótkiego ma w tym miejscu krótkie zbocze, a poza nim zera i jedynki.</summary>
        private static void ApplyWindow(Span<float> block, float[] rise, float[] fall)
        {
            var half = block.Length / 2;
            var start = (half - Math.Min(rise.Length, half)) / 2;
            block[..start].Clear();
            for (var i = 0; i < Math.Min(rise.Length, half); i++)
                block[start + i] *= rise[i];
            var end = half + (half - Math.Min(fall.Length, half)) / 2;
            for (var i = 0; i < Math.Min(fall.Length, half); i++)
                block[end + i] *= fall[fall.Length - 1 - i];
            block[(end + Math.Min(fall.Length, half))..].Clear();
        }

        private float[] Join(int size)
        {
            // Środki sąsiednich bloków dzieli ćwierć jednego i ćwierć drugiego.
            var (half, count) = (size / 2, _tailLength == 0 ? 0 : _tailLength / 2 + size / 4);
            var result = new float[count * Channels];
            for (var c = 0; c < Channels; c++)
            {
                var (block, tail) = (_blocks[c], _tails[c]);
                var shift = half / 2 - _tailLength / 2; // miejsce w nowym bloku, na które przypada początek reszty starego
                for (var i = 0; i < count; i++)
                    result[i * Channels + c] = (i < _tailLength ? tail[i] : 0) + (i + shift >= 0 ? block[i + shift] : 0);
                block.AsSpan(half, half).CopyTo(tail);
            }
            _tailLength = half;
            return result;
        }

        private Mapping ReadMapping(BitReader bits)
        {
            if (bits.Read(16) != 0)
                throw new InvalidDataException("Plik OGG ma nieznany układ kanałów.");
            var count = bits.ReadFlag() ? bits.Read(4) + 1 : 1;
            var size = BitLength(Channels - 1);
            (int Strong, int Angle)[] couples = [.. Enumerable.Range(0, bits.ReadFlag() ? bits.Read(8) + 1 : 0).Select(_ => (bits.Read(size), bits.Read(size)))];
            bits.Skip(2);
            int[] groups = [.. Enumerable.Range(0, Channels).Select(_ => count > 1 ? bits.Read(4) : 0)];
            (int Floor, int Residue)[] parts = [.. Enumerable.Range(0, count).Select(_ =>
            {
                bits.Skip(8);
                return (bits.Read(8), bits.Read(8));
            })];
            if (couples.Any(couple => couple.Strong == couple.Angle || Math.Max(couple.Strong, couple.Angle) >= Channels) || groups.Any(group => group >= count)
                || parts.Any(part => part.Floor >= _floors.Length || part.Residue >= _residues.Length))
                throw new InvalidDataException("Plik OGG ma uszkodzony układ kanałów.");
            return new(couples, groups, parts);
        }

        private static T[] ReadList<T>(BitReader bits, int countBits, Func<T> read)
        {
            var items = new T[bits.Read(countBits) + 1];
            for (var i = 0; i < items.Length; i++)
                items[i] = read();
            return items;
        }
    }

    /// <summary>Ile bitów zajmuje ta liczba. Zero zajmuje zero.</summary>
    private static int BitLength(int value) => 32 - BitOperations.LeadingZeroCount((uint)value);
}
