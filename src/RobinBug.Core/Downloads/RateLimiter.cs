using System.Diagnostics;

namespace RobinBug.Core.Downloads;

/// <summary>Balde de fichas compartilhado por todos os downloads do gerenciador (limite global / modo jogo).</summary>
public sealed class RateLimiter
{
    private readonly object _lock = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _bytesPerSecond;
    private double _tokens;
    private double _lastRefill;

    /// <summary>0 = sem limite.</summary>
    public long BytesPerSecond
    {
        get { lock (_lock) return _bytesPerSecond; }
        set { lock (_lock) { _bytesPerSecond = Math.Max(0, value); _tokens = 0; _lastRefill = _clock.Elapsed.TotalSeconds; } }
    }

    /// <summary>Tamanho de bloco sugerido para leituras suaves com o limite atual.</summary>
    public int SuggestedChunk
    {
        get
        {
            var bps = BytesPerSecond;
            return bps <= 0 ? 81920 : (int)Math.Clamp(bps / 10, 2048, 81920);
        }
    }

    public async ValueTask WaitAsync(int bytes, CancellationToken ct)
    {
        TimeSpan delay;
        lock (_lock)
        {
            if (_bytesPerSecond <= 0) return;
            var now = _clock.Elapsed.TotalSeconds;
            var burst = Math.Max(16384, _bytesPerSecond * 0.25);
            _tokens = Math.Min(burst, _tokens + (now - _lastRefill) * _bytesPerSecond);
            _lastRefill = now;
            _tokens -= bytes;
            if (_tokens >= 0) return;
            delay = TimeSpan.FromSeconds(-_tokens / _bytesPerSecond);
        }
        await Task.Delay(delay, ct).ConfigureAwait(false);
    }
}
