using ArcadeAmerica.Vm;

namespace ArcadeAmerica.Engine;

/// <summary>
/// Records the script variables of a running machine in the same form as the probe records the original (aaprobe record): time in
/// microseconds, address, value. tools/trace-values.js and tools/trace-diff.js read both.
/// </summary>
public sealed class TraceRecorder : IDisposable
{
    readonly BinaryWriter _out;
    readonly Machine _machine;
    readonly Dictionary<int, short> _last = [];

    public TraceRecorder(Machine machine, string file)
    {
        (_machine, _out) = (machine, new BinaryWriter(File.Create(file)));
        uint start = machine.Now;
        void Write(int address, short value)
        {
            if (_last.GetValueOrDefault(address) == value) return;
            _last[address] = value;
            _out.Write((int)(machine.Now - start) * 1000);
            _out.Write((ushort)address);
            _out.Write(value);
        }
        // What is set already comes first, at time 0
        for (int address = 0; address < DataSegment.Size; address += 2) Write(address, machine.Data[address]);
        machine.Data.Written = Write;
    }

    public void Dispose()
    {
        _machine.Data.Written = null;
        _out.Dispose();
    }
}
