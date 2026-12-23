using System.Buffers.Binary;

namespace Shantiri.Assets.Content;

/// <summary>Rozpakowuje sekcje plików Granny.</summary>
// H5-Render: docs/pseudocode/oodle1.md (granny2.dll 5002F3D0). Nazwy i kolejność kroków jak w badaniach.
internal static class Oodle1
{
    private const int HeaderSize = 36;

    /// <param name="stops">Miejsca w wyniku, w których kończą się kolejne trzy bloki.</param>
    public static byte[] Unpack(byte[] data, int[] stops)
    {
        var decoder = new RangeDecoder(data.AsSpan(HeaderSize).ToArray());
        // Ostatni ciąg może wyjść poza granicę, dlatego jest zapas na najdłuższy.
        var output = new byte[stops[^1] + 512];
        var at = 0;
        for (var i = 0; i < stops.Length; i++)
        {
            if (stops[i] > stops[^1])
                throw new InvalidDataException("Plik Granny ma nieprawidłowe granice bloków.");
            var block = new Block(data.AsSpan(i * 12, 12));
            while (at < stops[i])
                at = block.Step(decoder, output, at);
        }
        return output[..stops[^1]];
    }

    private sealed class RangeDecoder(byte[] data)
    {
        private uint _code = (uint)data[0] >> 1;
        private uint _low = (uint)data[0] & 1;
        private uint _range = 0x80;
        private uint _unit;
        private int _next = 1;

        public int Uniform(int n)
        {
            if (n <= 0)
                throw new InvalidDataException("Spakowane dane są uszkodzone.");
            Fill();
            _unit = _range / (uint)n;
            var value = Math.Min(_code / _unit, (uint)n - 1);
            Take(value, 1, (uint)n);
            return (int)value;
        }

        public uint Peek()
        {
            Fill();
            _unit = _range >> 14;
            return Math.Min(_code / _unit, 0x3FFF);
        }

        public void Take(uint start, uint width, uint total)
        {
            _code -= _unit * start;
            _range = start + width < total ? _unit * width : _range - _unit * start;
        }

        private void Fill()
        {
            while (_range <= 0x800000)
            {
                uint value = _next < data.Length ? data[_next] : 0u;
                _next++;
                _code = (_code * 2 + _low) << 7 | value >> 1;
                _low = value & 1;
                _range <<= 8;
            }
        }
    }

    /// <summary>Model adaptacyjny. Pozycja 0 oznacza symbol, który jeszcze nie wystąpił.</summary>
    private sealed class Model(int top, int unique)
    {
        private readonly List<int> _count = [4];
        private readonly List<int> _value = [0];
        private readonly int _limit = Math.Clamp(32 * top, 0x100, 0x3B38);
        private uint[] _bounds = [0, 0x4000];
        private int _built;
        private int _total = 4;
        private int _nextRebuild = 8;
        private int _step = 4;

        public int Decode(RangeDecoder decoder, int choices)
        {
            if (_total >= _nextRebuild)
            {
                if (_nextRebuild >= _limit)
                    Halve();
                Rebuild();
            }

            var point = decoder.Peek();
            var found = Array.BinarySearch(_bounds, point);
            // Puste przedziały dają powtórzone granice. Liczy się ostatnia z nich.
            var k = found < 0 ? ~found - 1 : found;
            while (_bounds[k + 1] <= point)
                k++;
            decoder.Take(_bounds[k], _bounds[k + 1] - _bounds[k], 0x4000);
            _count[k]++;
            _total++;
            if (k > 0)
                return _value[k];

            var last = _count.Count - 1;
            if (last != _built && decoder.Uniform(2) == 1)
            {
                k = _built + 1 + decoder.Uniform(last - _built);
                _count[k] += 2;
                _total += 2;
                return _value[k];
            }
            _count.Add(2);
            _total += 2;
            if (last + 1 == unique)
            {
                _total -= _count[0];
                _count[0] = 0;
            }
            _value.Add(decoder.Uniform(choices));
            return _value[^1];
        }

        private void Rebuild()
        {
            var scale = 0x20000 / _total;
            _bounds = new uint[_count.Count + 1];
            for (var i = 0; i < _count.Count; i++)
                _bounds[i + 1] = _bounds[i] + (uint)(_count[i] * scale >> 3);
            _bounds[^1] = 0x4000;
            _built = _count.Count - 1;

            var longest = Math.Max(0x80, Math.Min(2 * top, _limit / 2 - 0x20));
            if (2 * _step <= longest)
            {
                _step *= 2;
                _nextRebuild = _total + _step;
            }
            else
                _nextRebuild = _total + longest;
        }

        private void Halve()
        {
            _count[0] >>= 1;
            var (best, where) = (0, 0);
            for (var i = 1; i < _count.Count;)
            {
                if (_count[i] <= 1)
                {
                    (_count[i], _value[i]) = (_count[^1], _value[^1]);
                    _count.RemoveAt(_count.Count - 1);
                    _value.RemoveAt(_value.Count - 1);
                    continue;
                }
                _count[i] >>= 1;
                if (_count[i] > best)
                    (best, where) = (_count[i], i);
                i++;
            }
            if (best > 0)
            {
                (_count[where], _count[^1]) = (_count[^1], _count[where]);
                (_value[where], _value[^1]) = (_value[^1], _value[where]);
            }
            if (_count.Count - 1 != unique && _count[0] == 0)
                _count[0] = 1;
            _total = _count.Sum();
        }
    }

    private sealed class Block
    {
        private static readonly int[] LongRuns = [128, 192, 256, 512];

        private readonly int _letters;
        private readonly int _window;
        private readonly int _lows;
        private readonly Model[] _literal;
        private readonly Model[] _length;
        private readonly Model _low;
        private readonly Model _high;
        private readonly Model[] _mid;
        private int _lastLength;
        private int _produced;

        public Block(ReadOnlySpan<byte> header)
        {
            var (a, b, c) = (U32(header), U32(header[4..]), U32(header[8..]));
            _letters = (int)(a & 0x1FF);
            _window = (int)(a >> 9);
            _lows = Math.Min(4, _window + 1);
            var mids = Math.Min(0x100, _window / 4 + 1);
            var highs = _window / 1024 + 1;
            _literal = CreateModels(4, _ => new(_letters - 1, (int)(b & 0x1FF)));
            _length = CreateModels(65, i => new(64, (int)(c >> (24 - Math.Min(i / 16, 3) * 8) & 0xFF)));
            _low = new(_lows - 1, _lows);
            _high = new(highs - 1, (int)(b >> 19) + 1);
            _mid = CreateModels(highs, _ => new(mids - 1, mids));
        }

        /// <summary>Dopisuje jeden bajt albo kopię wcześniejszego ciągu i zwraca nowy koniec wyniku.</summary>
        public int Step(RangeDecoder decoder, byte[] output, int at)
        {
            var length = _lastLength = _length[_lastLength].Decode(decoder, 65);
            if (length == 0)
            {
                output[at] = (byte)_literal[at & 3].Decode(decoder, _letters);
                _produced++;
                return at + 1;
            }

            var count = length < 61 ? length + 1 : LongRuns[length - 61];
            var reach = Math.Min(_window, _produced);
            var low = _low.Decode(decoder, _lows) + 1;
            var high = _high.Decode(decoder, reach / 1024 + 1);
            var mid = _mid[high].Decode(decoder, reach >= 1024 ? 256 : reach / 4 + 1);
            var from = at - (4 * (256 * high + mid) + low);
            // Po jednym bajcie, bo ciąg może nachodzić na siebie.
            for (var i = 0; i < count; i++)
                output[at + i] = output[from + i];
            _produced += count;
            return at + count;
        }

        private static Model[] CreateModels(int count, Func<int, Model> create) => [.. Enumerable.Range(0, count).Select(create)];

        private static uint U32(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt32LittleEndian(data);
    }
}
