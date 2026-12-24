using System.Runtime.InteropServices;
using Shantiri.Core;
using static Shantiri.Render.Sound.WinMm;

namespace Shantiri.Render.Sound;

/// <summary>Odtwarza dźwięki przez Windows. Urządzenie jest otwarte tylko wtedy, gdy coś gra, więc program nie zajmuje go bez potrzeby.</summary>
// Gra używa biblioteki FMOD 3.75 (H5-Render: docs/pseudocode/sound.md). Program jej nie ma, więc miesza dźwięki sam.
public sealed class SoundPlayer : ISoundPlayer, IDisposable
{
    // Cztery bufory po 17 ms: dźwięk się nie rwie, a opóźnienia względem obrazu nie widać.
    private const int Rate = 44100, Channels = 2, BufferCount = 4, BufferFrames = 768;

    private readonly Lock _lock = new();
    private readonly SoundMixer _mixer = new(Rate);
    private Thread? _thread;
    private volatile bool _isDisposed;

    public ISoundVoice Play(GameSound sound, float start, float volume, float speed, bool isLooped)
    {
        lock (_lock)
        {
            var voice = _mixer.Add(sound, start, volume, speed, isLooped);
            if (_isDisposed)
                _mixer.Fail(null);
            else if (_thread is null)
            {
                _thread = new(Run) { IsBackground = true, Name = "Dźwięk" };
                _thread.Start();
            }
            return voice;
        }
    }

    public ISceneVoice Play(SceneSounds sounds) => new SceneVoice(this, sounds, Random.Shared);

    public void Dispose()
    {
        _isDisposed = true;
        Thread? thread;
        lock (_lock)
            thread = _thread;
        thread?.Join(1000);
    }

    private void Run()
    {
        string? problem = null;
        while (!TryFinish(problem))
            problem = PlayAll();
    }

    /// <summary>Kończy wątek, o ile w tej chwili nikt nie dodał nowego dźwięku.</summary>
    private bool TryFinish(string? problem)
    {
        lock (_lock)
        {
            if (problem is not null || _isDisposed)
                _mixer.Fail(problem);
            if (!_mixer.IsEmpty)
                return false;
            _thread = null;
            return true;
        }
    }

    /// <summary>Otwiera urządzenie i gra, dopóki jest co.</summary>
    /// <returns>Dlaczego się nie udało, albo null.</returns>
    private unsafe string? PlayAll()
    {
        const int size = BufferFrames * Channels;
        var format = new WaveFormat
        {
            Kind = 1, Channels = Channels, Rate = Rate, BytesPerSecond = Rate * Channels * sizeof(short), BlockSize = Channels * sizeof(short), Bits = 16,
        };
        using var ready = new AutoResetEvent(false);
        if (waveOutOpen(out var device, AnyDevice, format, ready.SafeWaitHandle.DangerousGetHandle(), 0, CallbackEvent) is not 0 and var code)
            return $"Windows nie ma urządzenia, które odtworzy dźwięk (błąd {code}).";

        // Windows pisze do nagłówków w swoim wątku, więc nie mogą leżeć w pamięci, którą przesuwa .NET.
        var headers = (WaveHeader*)NativeMemory.AllocZeroed(BufferCount, (nuint)sizeof(WaveHeader));
        var data = (short*)NativeMemory.AllocZeroed(BufferCount * size, sizeof(short));
        try
        {
            for (var i = 0; i < BufferCount; i++)
            {
                headers[i].Data = data + i * size;
                headers[i].Size = size * sizeof(short);
                waveOutPrepareHeader(device, headers + i, sizeof(WaveHeader));
                headers[i].Flags |= HeaderDone;
            }
            // Dopiero otwarte urządzenie potrafi zgubić pierwsze milisekundy, więc zaczyna od ciszy.
            var isFirst = true;
            // Po ostatnim dźwięku zostaje cisza na wszystkie bufory, żeby jego koniec zdążył zagrać.
            for (var silent = 0; silent <= BufferCount && !_isDisposed;)
            {
                for (var i = 0; i < BufferCount; i++)
                {
                    if ((headers[i].Flags & HeaderDone) == 0)
                        continue;
                    silent = _mixer.IsEmpty ? silent + 1 : 0;
                    if (!isFirst)
                        _mixer.Mix(new(headers[i].Data, size));
                    isFirst = false;
                    headers[i].Flags &= ~HeaderDone;
                    if (waveOutWrite(device, headers + i, sizeof(WaveHeader)) is not 0 and var failed)
                        return $"Windows przerwał odtwarzanie dźwięku (błąd {failed}).";
                }
                ready.WaitOne(200);
            }
            return null;
        }
        finally
        {
            waveOutReset(device);
            for (var i = 0; i < BufferCount; i++)
                waveOutUnprepareHeader(device, headers + i, sizeof(WaveHeader));
            waveOutClose(device);
            NativeMemory.Free(headers);
            NativeMemory.Free(data);
        }
    }
}
