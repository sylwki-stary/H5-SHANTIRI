using Shantiri.Core;

namespace Shantiri.Render.Sound;

/// <summary>Miesza grające dźwięki w jeden strumień stereo. Można go używać z wielu wątków.</summary>
/// <param name="rate">Próbek wyniku na sekundę.</param>
internal sealed class SoundMixer(int rate)
{
    // Bez krótkiego przejścia początek w środku dźwięku i zatrzymanie słychać jako trzask.
    private const float FadeSeconds = 0.005f;

    private readonly Lock _lock = new();
    private readonly List<Voice> _voices = [];
    private float[] _sum = [];

    public bool IsEmpty
    {
        get
        {
            lock (_lock)
                return _voices.Count == 0;
        }
    }

    public Voice Add(GameSound sound, float start, float volume, float speed, bool isLooped)
    {
        var voice = new Voice(sound, start, FadeSeconds * rate) { Volume = volume, Speed = speed, IsLooped = isLooped };
        lock (_lock)
            _voices.Add(voice);
        return voice;
    }

    /// <summary>Kończy wszystkie dźwięki z podaną przyczyną.</summary>
    public void Fail(string? problem)
    {
        lock (_lock)
        {
            foreach (var voice in _voices)
                voice.End(problem);
            _voices.Clear();
        }
    }

    /// <param name="output">Lewy i prawy kanał na zmianę.</param>
    public void Mix(Span<short> output)
    {
        lock (_lock)
        {
            if (_sum.Length != output.Length)
                _sum = new float[output.Length];
            _sum.AsSpan().Clear();
            _voices.RemoveAll(voice => !voice.AddTo(_sum, rate));
        }
        for (var i = 0; i < output.Length; i++)
            output[i] = (short)Math.Clamp(_sum[i], short.MinValue, short.MaxValue);
    }

    // Pola ustawia wątek okna, a czyta wątek dźwięku. Każde jest osobną liczbą, więc wystarczy, że są ulotne.
    internal sealed class Voice : ISoundVoice
    {
        private readonly GameSound _sound;
        private readonly float _fade;
        private double _at;
        private float _gain, _left = -1, _right = -1;
        private volatile float _volume, _speed, _time, _pan;
        private volatile bool _isPlaying = true, _isStopped, _isLooped;
        private volatile string? _problem;

        public Voice(GameSound sound, float start, float fade)
        {
            (_sound, _fade, _at, _time) = (sound, fade, Math.Max(0, start) * (double)sound.Content.Rate, start);
            // Od początku dźwięk gra od razu z pełną siłą, bo cichszy początek stępiłby uderzenia.
            _gain = start > 0 ? 0 : 1;
        }

        public bool IsPlaying => _isPlaying && !_isStopped;
        public string? Problem => _problem;
        public float Time => _time;
        public float Volume { get => _volume; set => _volume = Math.Clamp(value, 0, 1); }
        public float Speed { get => _speed; set => _speed = Math.Clamp(value, 0.01f, 8); }
        public bool IsLooped { get => _isLooped; set => _isLooped = value; }
        public float Pan { get => _pan; set => _pan = Math.Clamp(value, -1, 1); }

        public void Stop() => _isStopped = true;

        public void End(string? problem) => (_problem, _isPlaying) = (problem, false);

        /// <returns>Fałsz, gdy dźwięk się skończył.</returns>
        public bool AddTo(float[] sum, int rate)
        {
            var (content, volume, step) = (_sound.Content, _volume * _sound.Volume, (double)_speed * _sound.Content.Rate / rate);
            var (samples, length, channels) = (content.Samples, content.Length, content.Channels);
            var right = channels > 1 ? 1 : 0; // Dźwięk z jednym kanałem słychać z obu stron.
            var (from, to) = _isLooped && _sound.LoopEnd > _sound.LoopStart ? (_sound.LoopStart, _sound.LoopEnd) : (0, length);
            var target = _isStopped ? 0 : 1;
            // Założenie: dźwięk z boku cichnie po dalszej stronie, a po bliższej zostaje bez zmian. Tego, jak robi to FMOD, badania nie opisują.
            var pan = _pan;
            var (leftVolume, rightVolume) = (volume * Math.Min(1, 1 - pan), volume * Math.Min(1, 1 + pan));
            if (_left < 0)
                (_left, _right) = (leftVolume, rightVolume);
            // Skok głośności słychać jako trzask, więc nowa narasta przez cały bufor.
            var (leftStep, rightStep) = ((leftVolume - _left) * 2 / sum.Length, (rightVolume - _right) * 2 / sum.Length);
            for (var i = 0; i < sum.Length; i += 2)
            {
                if (_at >= to)
                {
                    // Po wyłączeniu pętli dźwięk gra do końca, także za jej końcem.
                    if (!_isLooped || length == 0)
                    {
                        End(null);
                        return false;
                    }
                    _at = from + (_at - from) % (to - from);
                }
                _gain = Math.Clamp(_gain + (target - 0.5f) * 2 / _fade, 0, 1);
                if (_isStopped && _gain == 0)
                {
                    End(null);
                    return false;
                }
                var (whole, part) = ((int)_at, (float)(_at - (int)_at));
                var next = whole + 1 < to ? whole + 1 : _isLooped ? from : whole;
                var (left, other) = (whole * channels, next * channels);
                _left += leftStep;
                _right += rightStep;
                sum[i] += (samples[left] + (samples[other] - samples[left]) * part) * _gain * _left;
                sum[i + 1] += (samples[left + right] + (samples[other + right] - samples[left + right]) * part) * _gain * _right;
                _at += step;
            }
            (_left, _right) = (leftVolume, rightVolume);
            _time = (float)(_at / content.Rate);
            return true;
        }
    }
}
