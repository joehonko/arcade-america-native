using System.Text;

namespace ArcadeAmerica.Vm;

/// <summary>
/// The state of the running game as bytes. Each part of the engine has one method that names its fields in order, and the same method
/// writes and reads: so the two cannot get out of step.
/// </summary>
public sealed class StateArchive
{
    readonly BinaryWriter? _out;
    readonly BinaryReader? _in;

    StateArchive(BinaryWriter? output, BinaryReader? input) => (_out, _in) = (output, input);

    public static StateArchive Writer(Stream stream) => new(new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true), null);
    public static StateArchive Reader(Stream stream) => new(null, new BinaryReader(stream, Encoding.UTF8, leaveOpen: true));

    public bool IsReading => _in != null;
    /// <summary>False when a state that is read has nothing after this place: it was saved before a part was added at the end.</summary>
    public bool GoesOn => _in == null || _in.BaseStream.Position < _in.BaseStream.Length;

    public void Sync(ref int v) { if (_in != null) v = _in.ReadInt32(); else _out!.Write(v); }
    public void Sync(ref uint v) { if (_in != null) v = _in.ReadUInt32(); else _out!.Write(v); }
    public void Sync(ref ushort v) { if (_in != null) v = _in.ReadUInt16(); else _out!.Write(v); }
    public void Sync(ref short v) { if (_in != null) v = _in.ReadInt16(); else _out!.Write(v); }
    public void Sync(ref byte v) { if (_in != null) v = _in.ReadByte(); else _out!.Write(v); }
    public void Sync(ref bool v) { if (_in != null) v = _in.ReadBoolean(); else _out!.Write(v); }
    public void Sync(ref double v) { if (_in != null) v = _in.ReadDouble(); else _out!.Write(v); }
    public void Sync(ref string v) { if (_in != null) v = _in.ReadString(); else _out!.Write(v); }

    public void Sync(ref byte[] v)
    {
        int length = v.Length;
        Sync(ref length);
        if (_in == null) { _out!.Write(v); return; }
        v = _in.ReadBytes(length);
        if (v.Length != length) throw new EndOfStreamException();
    }

    /// <summary>For properties: gives the value now, or the one that was kept, which the caller puts back.</summary>
    public int Sync(int v) { Sync(ref v); return v; }
    public uint Sync(uint v) { Sync(ref v); return v; }
    public ushort Sync(ushort v) { Sync(ref v); return v; }
    public bool Sync(bool v) { Sync(ref v); return v; }
    public double Sync(double v) { Sync(ref v); return v; }
    public string Sync(string v) { Sync(ref v); return v; }

    /// <summary>A list whose entries are made anew when reading.</summary>
    public void SyncList<T>(ICollection<T> list, Func<T, T> entry, Func<T> empty)
    {
        int count = Sync(list.Count);
        if (_in == null) { foreach (var e in list.ToArray()) entry(e); return; }
        list.Clear();
        for (int i = 0; i < count; i++) list.Add(entry(empty()));
    }

    /// <summary>A word that marks where a part begins: a mistake in one part is found there and not much later.</summary>
    public void Mark(string part)
    {
        if (Sync(part) != part) throw new InvalidDataException($"the saved state has no '{part}' where it should be");
    }
}
