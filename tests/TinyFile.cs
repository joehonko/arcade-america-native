using System.Buffers.Binary;
using System.Text;
using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Tests;

/// <summary>Builds a small game file in memory, so that the interpreter can be tested without the player's files.</summary>
sealed class TinyFile
{
    readonly List<(ResourceType Type, byte[] Data)> _resources = [(ResourceType.Script, Words(0x2C))]; // number 0 is the start script
    readonly List<(int Variable, int Value)> _variables = [];
    readonly MemoryStream _strings = new();

    public TinyFile() { _strings.WriteByte(0); }

    /// <summary>The operand for a number, and for variables: G(n) global, L(n) local.</summary>
    public static int N(int number) => number - 0x7531 & 0xFFFF;
    public static int G(int variable) => variable;
    public static int L(int variable) => 0x13FE + variable;

    public static byte[] Words(params int[] words)
    {
        var b = new byte[words.Length * 2];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2 * i), (ushort)words[i]);
        return b;
    }

    public int Add(ResourceType type, byte[] data) { _resources.Add((type, data)); return _resources.Count - 1; }
    /// <summary>Adds a script made of operations, each given as words, and returns its number.</summary>
    public int Script(params int[][] operations) => Add(ResourceType.Script, [.. operations.SelectMany(Words)]);
    public int List(params int[][] operations) => Add(ResourceType.OperationList, [.. operations.SelectMany(Words)]);
    public void Replace(int id, params int[][] operations) => _resources[id] = (_resources[id].Type, [.. operations.SelectMany(Words)]);
    public void ReplaceData(int id, byte[] data) => _resources[id] = (_resources[id].Type, data);
    public void Variable(int number, int value) => _variables.Add((number, value));
    /// <summary>Returns the text's string number: its place in the table with the top bit set.</summary>
    public int Text(string text)
    {
        int at = (int)_strings.Length;
        _strings.Write([.. Encoding.Latin1.GetBytes(text), 0]);
        return at | 0x8000;
    }

    /// <summary>Assignment and expressions: operation 0x4C with ready-made tokens.</summary>
    public static int[] Expression(params byte[] tokens) => Sized(0x4C, 2, [], tokens);
    /// <summary>Returns the value of an expression: operation 0x59.</summary>
    public static int[] Return(params byte[] tokens) => Sized(0x59, 2, [], tokens);

    static int[] Sized(int operation, int header, int[] words, byte[] tokens)
    {
        byte[] t = [.. tokens, 0];
        if (t.Length % 2 != 0) t = [.. t, 0];
        return [operation, 2 * header + 2 * words.Length + t.Length, .. words, .. Enumerable.Range(0, t.Length / 2).Select(i => t[2 * i] | t[2 * i + 1] << 8)];
    }

    /// <summary>Tokens for "variable = number".</summary>
    public static byte[] Set(int variable, int number) => [0x04, (byte)variable, (byte)(variable >> 8), 0x01, (byte)number, (byte)(number >> 8), 0x08];

    /// <summary>Calls a built-in function with numbers.</summary>
    public static int[] Call(int function, params int[] arguments) =>
        Expression([.. arguments.Prepend(function).SelectMany(n => new byte[] { 0x01, (byte)n, (byte)(n >> 8) }), 0x0C, 0, 0, (byte)arguments.Length, 0]);

    /// <param name="start">A script for the start script to call; 0 = it does nothing.</param>
    public GameFile Build(int start = 0, string name = "TINY.BIN")
    {
        if (start != 0) Replace(0, [0x01, N(start), 0]);
        var index = new MemoryStream();
        var body = new MemoryStream();
        int bodyAt = 0x11A + 10 * _resources.Count + 4 * _variables.Count + (int)_strings.Length + GamePalette.Count * 4;
        foreach (var (type, data) in _resources)
        {
            // Pictures, music and sounds are found from the start of the file, everything else from the start of its section
            int at = (int)body.Length + (type is ResourceType.Bitmap or ResourceType.Music or ResourceType.Sound ? bodyAt : 0);
            index.Write(Words((int)type, at & 0xFFFF, at >> 16, data.Length & 0xFFFF, data.Length >> 16));
            body.Write(data);
        }
        byte[] variables = [.. _variables.SelectMany(v => Words(v.Variable, v.Value))];
        var file = new byte[0x11A].ToList();
        "7LB"u8.ToArray().CopyTo(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(file));
        void Section(int at, byte[] data)
        {
            Words(file.Count & 0xFFFF, file.Count >> 16, data.Length & 0xFFFF, data.Length >> 16).CopyTo(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(file)[at..]);
            file.AddRange(data);
        }
        Section(0xE2, index.ToArray());
        Section(0xFA, variables);
        Section(0x102, _strings.ToArray());
        Section(0x112, new byte[GamePalette.Count * 4]);
        Section(0x10A, body.ToArray());
        return new GameFile(name, [.. file]);
    }
}
