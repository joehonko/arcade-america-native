using System.Globalization;
using ArcadeAmerica.Engine;

namespace ArcadeAmerica.Shell;

/// <summary>Where the player is and what the game's variables say, as far as the tips need it.</summary>
public sealed record TipPlace(string File, int Room, int Piece, Func<int, short> Global, int Lives)
{
    public const int RoomVariable = 5028, PieceVariable = 5103, LivesVariable = 5105;

    public static TipPlace Of(Machine m) =>
        new(m.File.Name.Replace(".BIN", "", StringComparison.OrdinalIgnoreCase).ToUpperInvariant(), m.Data.GetGlobal(RoomVariable), m.Data.GetGlobal(PieceVariable),
            Snapshot(m), m.Data.GetGlobal(LivesVariable));

    /// <summary>The variables as they are now: the machine goes on in its own thread.</summary>
    static Func<int, short> Snapshot(Machine m)
    {
        var copy = new short[6000];
        for (int i = 0; i < copy.Length; i++) copy[i] = m.Data.GetGlobal(i);
        return n => n >= 0 && n < copy.Length ? copy[n] : (short)0;
    }

    /// <summary>A side file (ARCOKL1, ARCMIA1, ARCNEW1) belongs to the location of its main file.</summary>
    public string Location => File.Length == 7 && char.IsDigit(File[6]) ? File[..6] : File;
}

/// <summary>A test on the game's state: a room, the piece, a variable, or how many of some bits are set.</summary>
public sealed record TipCondition(string Kind, int[] Values, int[] Bits, string Compare, int Number)
{
    public bool Holds(TipPlace p) => Kind switch
    {
        "room" => Values.Contains(p.Room),
        "piece" => p.Piece == Values[0],
        "global" => Test(p.Global(Values[0])),
        "bits" => Test(Bits.Count(b => (p.Global(b >> 4) >> (b & 15) & 1) != 0)),
        _ => false,
    };

    bool Test(int value) => Compare switch
    {
        "<" => value < Number, "<=" => value <= Number, "=" => value == Number, ">=" => value >= Number, ">" => value > Number, "!=" => value != Number, _ => false,
    };
}

/// <summary>Where a step leads: the thing that shows the player has done it.</summary>
public sealed record TipLead(string Kind, int[] Rooms, string File, TipCondition? Condition)
{
    /// <summary>The player has done the step: <paramref name="after"/> is the first state that differs from <paramref name="before"/>.</summary>
    public bool IsMet(TipPlace before, TipPlace after) => Kind switch
    {
        "room" => after.File == before.File && Rooms.Contains(after.Room),
        "piece" => after.Piece == 1 && before.Piece == 0,
        "file" => after.File == File,
        "end" => after.Location != before.Location,
        "if" => Condition!.Holds(after),
        _ => false,
    };

    /// <summary>Already done where the player stands, so the tip would be no use.</summary>
    public bool IsDone(TipPlace now) => Kind == "if" && Condition!.Holds(now);

    public override string ToString() => Kind switch { "room" => $"room {string.Join(",", Rooms)}", "file" => $"file {File}", "if" => "if ...", _ => Kind };
}

/// <summary>One step of a location and the three levels of help for it.</summary>
public sealed record TipStep(string File, int Line, IReadOnlyList<TipCondition> When, TipLead Leads, int[] Via)
{
    public string Nudge { get; set; } = "";
    public string Place { get; set; } = "";
    public string Action { get; set; } = "";
    public (int X, int Y)? Show { get; set; }

    public bool Holds(TipPlace p) => When.All(c => c.Holds(p));

    /// <summary>Level 1, 2 or 3.</summary>
    public string Text(int level) => level switch { 1 => Nudge, 2 => Place, _ => Action };
}

public sealed class TipLocation(string file, string name)
{
    public string File { get; } = file;
    public string Name { get; } = name;
    public List<TipStep> Steps { get; } = [];
    public List<string> Secrets { get; } = [];
    public List<string> Endings { get; } = [];
}

/// <summary>
/// The tips (M6): our own words in <c>tips.txt</c> (its first lines say how it is written), chosen by the file, the room and what the game's
/// variables say is done. The first step whose conditions hold is the one shown.
/// </summary>
public sealed class Tips
{
    public const string FileName = "tips.txt";

    public List<TipLocation> Locations { get; } = [];

    /// <summary>The tips next to the program, or none when the file is missing or wrong (then <paramref name="problem"/> says why).</summary>
    public static Tips Load(string folder, out string? problem)
    {
        string path = Path.Combine(folder, FileName);
        problem = null;
        try { return Parse(System.IO.File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { problem = e is FormatException ? e.Message : $"{FileName} is missing."; return new Tips(); }
    }

    public TipLocation? LocationOf(string file) => Locations.FirstOrDefault(l => l.File == file);

    public TipStep? Choose(TipPlace p) => LocationOf(p.File)?.Steps.FirstOrDefault(s => s.Holds(p) && !s.Leads.IsDone(p));

    /// <summary>The main locations in order, each with its side files, for the tips pages.</summary>
    public IEnumerable<(TipLocation Main, IReadOnlyList<TipLocation> Sides)> Pages() =>
        Locations.Where(l => l.File.Length == 6).Select(l => (l, (IReadOnlyList<TipLocation>)Locations.Where(s => s.File.Length == 7 && s.File.StartsWith(l.File, StringComparison.Ordinal)).ToList()));

    public static Tips Parse(string text)
    {
        var tips = new Tips();
        TipLocation? location = null;
        TipStep? step = null;
        int number = 0;
        foreach (var raw in text.Split('\n'))
        {
            number++;
            string line = raw.TrimEnd('\r');
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;
            FormatException Wrong(string why) => new($"{FileName}, line {number}: {why}");
            if (trimmed.StartsWith('['))
            {
                int close = trimmed.IndexOf(']');
                if (close < 2) throw Wrong("a location starts with [FILE] and its name.");
                location = new TipLocation(trimmed[1..close].Trim().ToUpperInvariant(), trimmed[(close + 1)..].Trim());
                tips.Locations.Add(location);
                step = null;
                continue;
            }
            if (location == null) throw Wrong("tips must follow a [FILE] line.");
            if (trimmed.StartsWith("when", StringComparison.Ordinal) && (trimmed.Length == 4 || trimmed[4] == ' '))
            {
                step = ParseStep(location.File, number, trimmed[4..], Wrong);
                location.Steps.Add(step);
                continue;
            }
            int colon = trimmed.IndexOf(':');
            if (colon < 0) throw Wrong("expected \"when ... => ...\" or \"name: text\".");
            string key = trimmed[..colon].Trim(), value = trimmed[(colon + 1)..].Trim();
            switch (key)
            {
                case "secret": location.Secrets.Add(value); break;
                case "ending": location.Endings.Add(value); break;
                case "nudge" or "place" or "action" or "show" when step == null: throw Wrong($"\"{key}\" belongs to a step (a \"when\" line).");
                case "nudge": step!.Nudge = value; break;
                case "place": step!.Place = value; break;
                case "action": step!.Action = value; break;
                case "show":
                    var xy = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (xy.Length != 2 || !int.TryParse(xy[0], CultureInfo.InvariantCulture, out int x) || !int.TryParse(xy[1], CultureInfo.InvariantCulture, out int y)) throw Wrong("show: x y");
                    step!.Show = (x, y);
                    break;
                default: throw Wrong($"unknown \"{key}\".");
            }
        }
        foreach (var s in tips.Locations.SelectMany(l => l.Steps))
            if (s.Nudge == "" || s.Place == "" || s.Action == "") throw new FormatException($"{FileName}, line {s.Line}: a step needs nudge, place and action.");
        return tips;
    }

    static TipStep ParseStep(string file, int number, string text, Func<string, FormatException> wrong)
    {
        int arrow = text.IndexOf("=>", StringComparison.Ordinal);
        if (arrow < 0) throw wrong("a step is \"when <conditions> => <leads>\".");
        var when = Conditions(Words(text[..arrow]), wrong);
        var right = Words(text[(arrow + 2)..]);
        int[] via = [];
        int v = right.IndexOf("via");
        if (v >= 0) { via = Numbers(right.ElementAtOrDefault(v + 1), wrong); right = right[..v]; }
        if (right.Count == 0) throw wrong("what does the step lead to?");
        TipLead lead = right[0] switch
        {
            "room" when right.Count == 2 => new TipLead("room", Numbers(right[1], wrong), "", null),
            "piece" when right.Count == 1 => new TipLead("piece", [], "", null),
            "end" when right.Count == 1 => new TipLead("end", [], "", null),
            "file" when right.Count == 2 => new TipLead("file", [], right[1].ToUpperInvariant(), null),
            "if" => new TipLead("if", [], "", Conditions(right[1..], wrong) is [var c] ? c : throw wrong("\"if\" takes one condition.")),
            _ => throw wrong("leads: room N, piece, file NAME, end, or if <condition>."),
        };
        return new TipStep(file, number, when, lead, via);
    }

    static List<string> Words(string text)
    {
        // "g4544<3" and "g4544 < 3" are the same
        text = System.Text.RegularExpressions.Regex.Replace(text, "(<=|>=|!=|<|>|=)", " $1 ");
        return text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.Trim()).ToList();
    }

    static readonly string[] Compares = ["<", "<=", "=", ">=", ">", "!="];

    static List<TipCondition> Conditions(List<string> words, Func<string, FormatException> wrong)
    {
        var all = new List<TipCondition>();
        for (int i = 0; i < words.Count;)
        {
            string w = words[i];
            if (w is "room" or "piece")
            {
                all.Add(new TipCondition(w, Numbers(words.ElementAtOrDefault(i + 1), wrong), [], "", 0));
                i += 2;
            }
            else if (w == "bits")
            {
                var bits = new List<int>();
                i++;
                while (i < words.Count && !Compares.Contains(words[i])) bits.Add(Bit(words[i++], wrong));
                if (i + 1 >= words.Count) throw wrong("bits ... <compare> <number>");
                all.Add(new TipCondition("bits", [], [.. bits], words[i], Number(words[i + 1], wrong)));
                i += 2;
            }
            else if (w.StartsWith('g') && i + 2 < words.Count && Compares.Contains(words[i + 1]))
            {
                all.Add(new TipCondition("global", [Number(w[1..], wrong)], [], words[i + 1], Number(words[i + 2], wrong)));
                i += 3;
            }
            else throw wrong($"unknown condition \"{w}\".");
        }
        return all;
    }

    static int Bit(string word, Func<string, FormatException> wrong)
    {
        var parts = word.TrimStart('g').Split('.');
        if (parts.Length != 2) throw wrong("a bit is written g5050.12");
        int bit = Number(parts[1], wrong);
        if (bit is < 0 or > 15) throw wrong("bits go from 0 to 15.");
        return Number(parts[0], wrong) << 4 | bit;
    }

    static int[] Numbers(string? word, Func<string, FormatException> wrong) =>
        word?.Split(',', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } all ? all.Select(n => Number(n, wrong)).ToArray() : throw wrong("a number is missing.");

    static int Number(string word, Func<string, FormatException> wrong) =>
        int.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : throw wrong($"\"{word}\" is not a number.");
}
