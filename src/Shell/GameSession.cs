using System.Collections.Concurrent;
using System.Diagnostics;
using ArcadeAmerica.Engine;
using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Shell;

/// <summary>What the window shows: the picture, and what it needs to know about the moment.</summary>
public sealed record Moment(FrameView View, int Cursor, ClickTarget? PointedAt, bool IsTyping, bool IsPlaying);

/// <summary>
/// Runs the machine on a thread of its own, one millisecond of its clock for each real one. The window sends what the player does and
/// takes pictures. A thread is needed because the original's fades and scene changes hold its scripts until they are over.
/// While the session is held, the machine's time stands still, wherever its scripts are.
/// </summary>
/// <param name="create">Makes a machine; called again when a saved game is loaded.</param>
/// <param name="silence">Silences everything, or lets it go on where it was.</param>
public sealed class GameSession(Func<Machine> create, Func<string, GameFile> open, string firstFile, GameInput input, Action<bool> silence)
{
    /// <summary>When the computer was busy for longer than this, the game goes on from now instead of hurrying after the clock.</summary>
    const double MostBehindMs = 250;
    const int HeldSleepMs = 4;
    /// <summary>The longest fade lasts about 1.4 seconds.</summary>
    const int MostWaitForSaveMs = 3000;

    readonly ConcurrentQueue<Action<GameInput>> _input = new();
    readonly ConcurrentQueue<Action> _orders = new();
    readonly Stopwatch _clock = new();
    Machine _machine = null!;
    Machine? _next; // a restored one that takes over
    readonly List<Action<SavedGame?, string?>> _savesWait = [];
    int _savesAsked; // and not answered yet
    uint _start;
    double _skipped;
    volatile bool _closing, _held, _wantsPicture = true;
    volatile Moment? _moment;
    Thread? _thread;

    public bool HasEnded { get; private set; }
    public Exception? Error { get; private set; }
    public bool IsHeld => _held;
    /// <summary>The file of the game that is playing; empty before the first one. Not that of a saved game that could not be used.</summary>
    public string FileName => _machine is { } m && m.Scripts.HasFile ? m.File.Name : "";
    /// <summary>The pictures show figures on their way from one place to the next. The game itself does not know of it.</summary>
    public bool SmoothMovement { get => _smooth; set => _smooth = value; }
    volatile bool _smooth;
    /// <summary>The relaxed rules of M6; the original's by default.</summary>
    public GameRules Rules { get => _rules; set => _rules = value; }
    volatile GameRules _rules = GameRules.Original;
    /// <summary>How fast the game's time goes, in percent of the real time (M6). Sounds and music keep their own speed.</summary>
    public int Speed { get => _speed; set => _speed = Math.Clamp(value, 10, 100); }
    volatile int _speed = 100;
    /// <summary>Gentler jumping (M6): buffered presses, the grace at edges, and air control in percent.</summary>
    public (bool Buffer, bool Grace, int AirControl) Jumping { get => _jumps; set => _jumps = value; }
    (bool Buffer, bool Grace, int AirControl) _jumps = (false, false, 100), _jumpsUsed = (false, false, 100);
    bool _rewound;
    JumpHelp? NewJumpHelp() { var j = new JumpHelp { Buffer = _jumps.Buffer, Grace = _jumps.Grace, AirControl = _jumps.AirControl }; return j.IsOn ? j : null; }
    int _speedUsed = 100;

    /// <summary>What to show now; the next one is made while this one is drawn.</summary>
    public Moment? Moment { get { var m = _moment; _wantsPicture = true; return m; } }

    /// <summary>What the player does. It is carried out on the game's thread before the next round.</summary>
    public void Send(Action<GameInput> what) => _input.Enqueue(what);

    /// <summary>Stops the game's time, its music and sounds, or lets them go on.</summary>
    public void Hold(bool on)
    {
        if (_held == on) return;
        _held = on;
        silence(on);
    }

    /// <summary>
    /// Takes the state at once, or as soon as the scripts' fade is over; that needs the game to go on. The answer, the game or what went
    /// wrong, comes on the game's thread.
    /// </summary>
    public void Save(Action<SavedGame?, string?> answer)
    {
        Interlocked.Increment(ref _savesAsked);
        _orders.Enqueue(() => _savesWait.Add((game, problem) => { try { answer(game, problem); } finally { Interlocked.Decrement(ref _savesAsked); } }));
    }

    void AnswerSaves(SavedGame? game, string? problem)
    {
        var all = _savesWait.ToList();
        _savesWait.Clear();
        foreach (var answer in all) answer(game, problem);
    }

    /// <summary>Does something to the running machine on the game's thread, before its next round; also while it is held.</summary>
    public void Do(Action<Machine> what) => _orders.Enqueue(() => what(_machine));

    /// <summary>Goes on with a saved game. When it cannot be used, the running one stays as it is. The answer is null or what went wrong.</summary>
    public void Load(SavedGame game, Action<string?> answer) => _orders.Enqueue(() =>
    {
        try
        {
            var m = create();
            game.Restore(m, open);
            m.FollowRules(_rules);
            _next = m;
            AnswerSaves(null, "Not saved: another game was loaded before the change of scene was over.");
            answer(null);
        }
        catch (SaveProblemException e) { answer(e.Message); }
    });

    public void Start()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "game" };
        _thread.Start();
    }

    void Run()
    {
        try
        {
            _clock.Start();
            Use(create(), restored: false);
            _machine.Start(firstFile);
            while (!_closing)
            {
                while (!_machine.HasEnded && !_closing) _machine.RunMillisecond();
                if (_next is not { } next) break;
                _next = null;
                _machine.AfterMillisecond = null;
                _machine.StopAudio();
                Use(next, restored: !_rewound);
                if (_rewound) input.TakeOver(next, next.StickKeyOf(0, 2));
                _rewound = false;
                next.ResumeAudio();
            }
        }
        catch (Exception e) { Error = e; }
        HasEnded = true;
    }

    void Use(Machine m, bool restored)
    {
        _machine = m;
        m.Jumps = NewJumpHelp();
        m.AfterMillisecond = KeepTime;
        (_start, _skipped, _speedUsed) = (m.Now, _clock.Elapsed.TotalMilliseconds, _speed);
        input.Attach(m, restored);
    }

    void KeepTime()
    {
        double held = _clock.Elapsed.TotalMilliseconds;
        while (true)
        {
            if (_closing) { _machine.Stop(); return; }
            while (_orders.TryDequeue(out var order)) order();
            if (_next == null && _machine.Jumps?.TakeRewind() is { } back)
            {
                // Gentler jumping: a jump just after an edge goes back to the last moment on the ground (JumpHelp)
                var m = create();
                m.RestoreState(new MemoryStream(back));
                (_next, _rewound) = (m, true);
            }
            if (_next != null) { _machine.Stop(); return; } // its scripts end as fast as they can, then the other one takes over
            if (_jumps != _jumpsUsed) { _jumpsUsed = _jumps; _machine.Jumps = NewJumpHelp(); }
            if (_savesWait.Count > 0 && _machine.CanSave) AnswerSaves(SavedGame.Of(_machine, open), null);
            if (!ReferenceEquals(_machine.Rules, _rules) && _machine.Rules != _rules) _machine.Rules = _rules;
            if (_smooth != (_machine.Movement != null)) _machine.Movement = _smooth ? new SmoothMovement() : null;
            if (_wantsPicture)
            {
                _wantsPicture = false;
                var (x, y) = _machine.Pointer;
                _moment = new Moment(_machine.View(), _machine.Cursor, _machine.TargetAt(x, y), _machine.IsTyping, _machine.UsesSticks);
            }
            if (!_held) break;
            Thread.Sleep(HeldSleepMs);
            _skipped += _clock.Elapsed.TotalMilliseconds - held;
            held = _clock.Elapsed.TotalMilliseconds;
        }
        while (_input.TryDequeue(out var what)) what(input);
        // A new speed counts from now on
        if (_speedUsed != _speed) (_start, _skipped, _speedUsed) = (_machine.Now, _clock.Elapsed.TotalMilliseconds, _speed);
        double rate = _speedUsed / 100.0;
        double Ahead() => _machine.Now - _start - (_clock.Elapsed.TotalMilliseconds - _skipped) * rate;
        double ahead = Ahead();
        if (ahead < -MostBehindMs) _skipped += -ahead / rate;
        for (; ahead > 0 && !_held; ahead = Ahead()) Thread.Sleep(1);
    }

    /// <summary>Ends the game. A save that waits for the end of a fade is still made: the game goes on until then.</summary>
    public void Stop()
    {
        if (Volatile.Read(ref _savesAsked) > 0 && _thread is { IsAlive: true })
        {
            _held = false;
            for (long end = Environment.TickCount64 + MostWaitForSaveMs; Volatile.Read(ref _savesAsked) > 0 && !HasEnded && Environment.TickCount64 < end;) Thread.Sleep(5);
        }
        _closing = true;
        _thread?.Join(2000);
    }
}
