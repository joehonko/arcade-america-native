namespace ArcadeAmerica.Vm;

/// <summary>The script timers (exe E5D4, E560, E75A, E86E): at most 20, in the order they were started.</summary>
public sealed class TimerList(Func<uint> now)
{
    const int Max = 20;

    sealed record Timer(ushort Id, ushort Script, uint Interval, bool Repeats) { public uint Due; }

    readonly List<Timer> _timers = [];
    uint _pausedAt;
    bool _paused;

    public int Count => _timers.Count;
    public bool IsPaused => _paused;

    /// <summary>The main loop starts each round at the first timer; a script may start and stop timers while the round runs.</summary>
    public void Run(Action<ushort> run)
    {
        if (_paused) return;
        for (int i = 0; i < _timers.Count; i++)
        {
            var t = _timers[i];
            if (now() < t.Due) continue;
            if (t.Repeats) t.Due = now() + t.Interval;
            // The original moves on to the next number even so: the timer that takes this one's place waits for the next round.
            else _timers.RemoveAt(i);
            run(t.Script);
        }
    }

    /// <summary>Starting a timer that runs already replaces it.</summary>
    public void Start(ushort id, ushort script, uint interval, bool repeats)
    {
        var timer = new Timer(id, script, interval, repeats) { Due = now() + interval };
        int at = _timers.FindIndex(t => t.Id == id);
        if (at >= 0) { _timers[at] = timer; return; }
        if (_timers.Count >= Max) throw new ScriptErrorException("too many timers");
        _timers.Add(timer);
    }

    public void Stop(ushort id)
    {
        int at = _timers.FindIndex(t => t.Id == id);
        if (at >= 0) _timers.RemoveAt(at);
    }

    public void Clear() { _timers.Clear(); _paused = false; }

    /// <summary>While paused no timer runs; afterwards each one still has the time it had left. Returns how long it was.</summary>
    public uint Pause(bool on)
    {
        _paused = on;
        if (on) { _pausedAt = now(); return 0; }
        uint waited = now() - _pausedAt;
        foreach (var t in _timers) t.Due += waited;
        return waited;
    }

    internal void Sync(StateArchive a)
    {
        a.Mark("timers");
        a.SyncList(_timers, t => new Timer(a.Sync(t.Id), a.Sync(t.Script), a.Sync(t.Interval), a.Sync(t.Repeats)) { Due = a.Sync(t.Due) }, () => new Timer(0, 0, 0, false));
        a.Sync(ref _paused);
        a.Sync(ref _pausedAt);
    }
}

/// <summary>Script calls that wait for the main loop (exe F29C, 3960).</summary>
public sealed class PostedCalls
{
    const int Max = 40;
    readonly List<(ushort Script, ushort A, ushort B)> _calls = [];

    public int Count => _calls.Count;
    public void Clear() => _calls.Clear();

    /// <summary>All three are operands. 0 as an argument means "none", which is not the same as the number 0.</summary>
    public void Add(ushort script, ushort a, ushort b)
    {
        if (_calls.Count >= Max) throw new ScriptErrorException("too many posted calls");
        _calls.Add((script, a, b));
    }

    /// <summary>Calls posted meanwhile still run in the same round.</summary>
    public void Run(Action<(ushort Script, ushort A, ushort B)> run)
    {
        for (int i = 0; i < _calls.Count; i++) run(_calls[i]);
        _calls.Clear();
    }

    internal void Sync(StateArchive a)
    {
        a.Mark("posted calls");
        a.SyncList(_calls, c => (a.Sync(c.Script), a.Sync(c.A), a.Sync(c.B)), () => default);
    }
}

/// <summary>The random numbers of the C library the original was built with.</summary>
public sealed class MsRandom(uint seed)
{
    uint _state = seed;
    public int Next() => (int)((_state = _state * 214013 + 2531011) >> 16 & 0x7FFF);
    internal void Sync(StateArchive a) => a.Sync(ref _state);
}
