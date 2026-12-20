using System.Diagnostics;

namespace ArcadeAmerica.Probe;

/// <summary>
/// Records every changed word of the game's variables and engine state (data segment 10D4 to 6064, so without the machine stack)
/// while other commands run. Same records as "fulltrace": int microseconds,
/// ushort offset, short value. The recording starts from an empty segment, so the first values are there too. The segment moves in
/// memory: each time it is found again, a record with offset FFFE is written, followed by whatever changed meanwhile.
/// </summary>
sealed class Recorder(nint process, string path)
{
    const ushort FoundMark = 0xFFFE;
    const int CheckEvery = 64, First = 0x10D4, Last = 0x6064;

    readonly CancellationTokenSource _stop = new();
    Task? _task;

    public void Start() => _task = Task.Factory.StartNew(Run, TaskCreationOptions.LongRunning);

    public void Stop()
    {
        if (_task == null) return;
        _stop.Cancel();
        _task.Wait();
        _task = null;
    }

    void Run()
    {
        using var file = new BinaryWriter(File.Create(path));
        var memory = new GameMemory(process);
        var last = new byte[0x10000];
        var clock = Stopwatch.StartNew();
        long reads = 0, changes = 0, found = 0;
        while (!_stop.IsCancellationRequested)
        {
            if (!memory.Found || reads % CheckEvery == 0 && !memory.StillLive())
            {
                memory.Rescan();
                if (!memory.Found) { Thread.Sleep(5); continue; }
                Write(file, clock, FoundMark, (short)++found);
            }
            int us = Microseconds(clock);
            var now = memory.Segment();
            reads++;
            if (now.Length == 0 || now.AsSpan(First, Last - First).SequenceEqual(last.AsSpan(First, Last - First))) continue;
            for (int i = First; i < Last && i + 1 < now.Length; i += 2)
            {
                if (now[i] == last[i] && now[i + 1] == last[i + 1]) continue;
                file.Write(us); file.Write((ushort)i); file.Write(BitConverter.ToInt16(now, i));
                changes++;
            }
            now.CopyTo(last, 0);
        }
        Console.WriteLine($"recorded {Path.GetFileName(path)}: {changes} changes, {reads} reads, segment found {found} times, {clock.ElapsedMilliseconds} ms");
    }

    static int Microseconds(Stopwatch s) => (int)(s.ElapsedTicks * 1000000 / Stopwatch.Frequency);
    static void Write(BinaryWriter file, Stopwatch s, ushort offset, short value) { file.Write(Microseconds(s)); file.Write(offset); file.Write(value); }
}
