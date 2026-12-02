using System.Diagnostics;

namespace Padm.Core.Services;

/// <summary>
/// A small token bucket used to cap a download's bandwidth without blocking a thread.
/// </summary>
public sealed class TokenBucket
{
    private readonly object _gate = new();
    private double _tokens;
    private long _lastTimestamp;
    private long _bytesPerSecond;

    public TokenBucket(long bytesPerSecond)
    {
        _bytesPerSecond = Math.Max(0, bytesPerSecond);
        _lastTimestamp = Stopwatch.GetTimestamp();
        _tokens = _bytesPerSecond;
    }

    public long BytesPerSecond
    {
        get
        {
            lock (_gate)
            {
                return _bytesPerSecond;
            }
        }
        set
        {
            lock (_gate)
            {
                Refill();
                _bytesPerSecond = Math.Max(0, value);
                _tokens = Math.Min(_tokens, _bytesPerSecond);
            }
        }
    }

    public async ValueTask WaitAsync(int bytes, CancellationToken cancellationToken)
    {
        if (bytes <= 0)
        {
            return;
        }

        while (true)
        {
            TimeSpan delay;
            lock (_gate)
            {
                if (_bytesPerSecond <= 0)
                {
                    return;
                }

                Refill();
                if (_tokens >= bytes)
                {
                    _tokens -= bytes;
                    return;
                }

                var missing = bytes - _tokens;
                delay = TimeSpan.FromSeconds(missing / _bytesPerSecond);
                if (delay < TimeSpan.FromMilliseconds(4))
                {
                    delay = TimeSpan.FromMilliseconds(4);
                }
                else if (delay > TimeSpan.FromMilliseconds(500))
                {
                    delay = TimeSpan.FromMilliseconds(500);
                }
            }

            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
    }

    private void Refill()
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = (now - _lastTimestamp) / (double)Stopwatch.Frequency;
        _lastTimestamp = now;

        if (_bytesPerSecond <= 0)
        {
            _tokens = 0;
            return;
        }

        _tokens = Math.Min(_bytesPerSecond, _tokens + elapsed * _bytesPerSecond);
    }
}
