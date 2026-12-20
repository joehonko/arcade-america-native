using System.Globalization;
using ArcadeAmerica.Formats;
using Xunit;

namespace ArcadeAmerica.Tests;

/// <summary>Rule 4 of the roadmap: one table lists every operation with its status, and an operation without a row is a failure.</summary>
public class OperationTableTests
{
    static readonly Dictionary<int, string> Status = File.ReadLines("OPERATIONS.md").Where(l => l.StartsWith("| 0x"))
        .Select(l => l.Split('|', StringSplitOptions.TrimEntries)).ToDictionary(c => int.Parse(c[1][2..], NumberStyles.HexNumber), c => c[5]);

    [Fact]
    public void EveryRowHasAStatus()
    {
        Assert.Equal(70, Status.Count);
        Assert.All(Status.Values, s => Assert.Contains(s, new[] { "Hypothesis", "Verified" }));
    }

    [SkippableFact]
    public void EveryOperationUsedByTheGameHasARow()
    {
        var used = FileReference.All.Keys.Select(GameFiles.Open).SelectMany(g => g.Resources.SelectMany(r => r.Type switch
        {
            ResourceType.Script => g.ReadScript(r.Id),
            ResourceType.OperationList => g.ReadOperationList(r.Id),
            ResourceType.Path => g.ReadPath(r.Id).Where(s => s.Kind == StepKind.RunOperation).SelectMany(Embedded),
            _ => [],
        })).Select(i => i.Operation).ToHashSet();
        Assert.Empty(used.Except(Status.Keys));
    }

    static IReadOnlyList<Instruction> Embedded(PathStep s) =>
        Instruction.ReadAll(s.Words.Skip(1).SelectMany(w => BitConverter.GetBytes(w.Raw)).ToArray());
}
