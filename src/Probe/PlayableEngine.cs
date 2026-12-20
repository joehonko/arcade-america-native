using ArcadeAmerica.Engine;

namespace ArcadeAmerica.Probe;

/// <summary>The engine for the automatic player. Times are milliseconds since the given start.</summary>
sealed class PlayableEngine(Machine machine, uint start) : IPlayable
{
    public int this[int global] => machine.Data.GetGlobal(global);
    public void Key(int key, bool down) => machine.Send(new InputEvent(down ? InputKind.KeyDown : InputKind.KeyUp, key));
    public void Wait(int milliseconds) => machine.RunFor((uint)milliseconds);
    public (int X, int Y)? Place(int sprite) => machine.Layer.Sprites.FirstOrDefault(s => s.Id == sprite && s.Shown) is { } s ? (s.X, s.Y) : null;
    public (int Left, int Right)? Width(int sprite) => machine.WidthOf(sprite);
    public long Time => machine.Now - start;
    public Layout Layout => Layout.Of(machine.File.Name);
}
