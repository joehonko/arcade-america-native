using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Engine;

/// <summary>
/// Plays the picture steps of a sprite path, for the viewer. This is not the game's own stepping, which comes with the script
/// interpreter: steps that run scripts or move at a speed are counted in <see cref="Skipped"/> and passed over.
/// </summary>
public sealed class PathPlayer(SpriteImages sprite, IReadOnlyList<PathStep> path)
{
    const int DefaultFrameTime = 83, MaxStepsPerUpdate = 1000;

    int _step = -1, _frame, _left;
    public int X { get; private set; }
    public int Y { get; private set; }
    public bool MirrorX { get; private set; }
    public bool MirrorY { get; private set; }
    public int Skipped { get; private set; }
    /// <summary>Frames shown together at the moment.</summary>
    public IReadOnlyList<int> Showing { get; private set; } = [];

    /// <summary>Frames shown at the very start of a path.</summary>
    public static IReadOnlyList<int> FirstFrames(SpriteImages sprite, IReadOnlyList<PathStep> path)
    {
        var p = new PathPlayer(sprite, path);
        p.Update(0);
        return p.Showing;
    }

    public void Update(int milliseconds)
    {
        _left -= milliseconds;
        for (int i = 0; _left <= 0 && i < MaxStepsPerUpdate; i++) Advance();
    }

    void Advance()
    {
        if (path.Count == 0) { _left = int.MaxValue; return; }
        if (_step >= 0 && path[_step] is { Kind: StepKind.Animate } running && _frame != Number(running.Words[1]))
        {
            _frame += Math.Sign(Number(running.Words[1]) - _frame);
            Show([_frame], running.Words[3]);
            return;
        }
        _step = (_step + 1) % path.Count;
        if (_step == 0) (X, Y) = (0, 0);
        var w = path[_step].Words;
        switch (path[_step].Kind)
        {
            case StepKind.Animate: _frame = Number(w[0]); Show([_frame], w[3]); break;
            case StepKind.ShowTogether: Show([.. w.Take(Math.Min((int)w[6].Raw, 4)).Select(Number)], w[4]); break;
            case StepKind.ShowFrame when w[0].Raw != Operand.None: Show([w[0].Raw], w[0]); break;
            case StepKind.Wait: _left += Math.Max(1, Number(w[0])); break;
            case StepKind.Hide: Showing = []; _left += DefaultFrameTime; break;
            case StepKind.Mirror: (MirrorX, MirrorY) = (Number(w[0]) != 0, Number(w[1]) != 0); break;
            case StepKind.SetPosition when w[2].Raw != 0: X += Number(w[0]); Y += Number(w[1]); break;
            default: Skipped++; break;
        }
    }

    // Variables have no value here: they read as 0.
    static int Number(Operand o) => o.Kind == OperandKind.Literal ? o.Value : 0;

    void Show(IReadOnlyList<int> frames, Operand time)
    {
        Showing = [.. frames.Where(f => (uint)f < (uint)sprite.Frames.Count)];
        _left += time.Raw == Operand.None || time.Kind != OperandKind.Literal || time.Value <= 0 ? DefaultFrameTime : time.Value;
    }
}
