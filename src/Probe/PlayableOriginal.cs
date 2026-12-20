using ArcadeAmerica.Engine;
using System.Diagnostics;

namespace ArcadeAmerica.Probe;

/// <summary>The running original for the automatic player. Times are milliseconds since launch.</summary>
sealed class PlayableOriginal(GameMemory memory, Action<int, bool> key, Stopwatch clock, Func<Layout> layout) : IPlayable
{
    public int this[int global] => memory.Find() ? memory.Var(global) : 0;
    public void Key(int which, bool down) => key(which, down);
    public void Wait(int milliseconds) => Thread.Sleep(milliseconds);
    public (int X, int Y)? Place(int sprite) => null;
    public long Time => clock.ElapsedMilliseconds;
    public Layout Layout => layout();
}
