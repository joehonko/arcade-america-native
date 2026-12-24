using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ArcadeAmerica.Probe;

/// <summary>
/// Takes the clock of the running original into our hands (M8), so that it can be played step by step next to the engine. Only for the
/// process the probe itself started from the private copy in tools/out/probe; the player's files and otvdm's files stay as they are.
/// <para>
/// The original's main loop begins every round with PeekMessage and takes every time from timeGetTime (exe seg 2 at 0). otvdm hands both on to
/// Windows through its import tables (user.exe16, mmsystem.dll16). Those two entries are pointed at a few lines of our own in the process:
/// timeGetTime answers with a number of ours, and PeekMessage first waits for the probe. So one round takes one millisecond, as in the
/// engine, however long the computer takes. Loops that wait for the time without PeekMessage (fades) are held as well, after
/// <see cref="PatientCalls"/> questions about the time.
/// </para>
/// </summary>
sealed class Steering
{
    /// <summary>What the original is waiting for: the start of a round, or the time in a loop of its own.</summary>
    public enum Hold { Round = 1, Time = 2 }

    /// <summary>Loading a room and its box fade ask for the time thousands of times without waiting for it.</summary>
    public const int PatientCalls = 200_000;
    const int Now = 0, Waiting = 4, Kind = 8, Calls = 12, Thread = 16, On = 20, Rounds = 24, Limit = 28, From = 32, Stack = 36, Keys = 0x100, Data = 0x800;
    readonly nint _process;
    readonly nint _block;

    public uint Clock { get; private set; }

    public Steering(int pid)
    {
        const uint Rights = 0x0400 | 0x0010 | 0x0020 | 0x0008 | 0x0800; // ask, read, write, change memory, suspend
        _process = Native.OpenProcess(Rights, false, pid);
        if (_process == 0) throw new InvalidOperationException("the process cannot be opened for steering");
        var modules = Modules();
        nint peek = Entry(modules, "user.exe16", "USER32.dll", "PeekMessageA"), peekWide = Entry(modules, "user.exe16", "USER32.dll", "PeekMessageW"),
            time = Entry(modules, "mmsystem.dll16", "WINMM.dll", "timeGetTime"),
            state = Entry(modules, "user.exe16", "USER32.dll", "GetKeyState");
        _block = Native.VirtualAllocEx(_process, 0, 0x1000, 0x3000, 0x40);
        if (_block == 0) throw new InvalidOperationException("no memory in the process");
        int realPeek = Int(peek), realPeekWide = Int(peekWide), realTime = Int(time), realState = Int(state);
        var code = new Assembler((int)_block, (int)_block + Data);
        code.Time(realTime);
        code.Peek("peek", realPeek);
        code.Peek("wide", realPeekWide);
        code.Gate();
        code.KeyState(realState);
        Write(_block, code.Finish());
        Point(time, code.At("time"));
        Point(state, code.At("state"));
        Point(peek, code.At("peek"));
        Point(peekWide, code.At("wide"));
    }

    /// <summary>
    /// Takes the clock of a process that was only just started, before the game asks for the time: it begins its random numbers with it.
    /// Returns when the main loop is reached, with the start script done in no time at all, as in the engine.
    /// </summary>
    public static Steering FromTheStart(int pid, uint clock = 0)
    {
        for (var since = Stopwatch.StartNew(); since.ElapsedMilliseconds < 20_000;)
        {
            nint process = Native.OpenProcess(0x0400 | 0x0010 | 0x0800, false, pid);
            Native.NtSuspendProcess(process);
            try
            {
                var steering = new Steering(pid);
                Native.NtResumeProcess(process);
                steering.Begin(clock);
                return steering;
            }
            catch (InvalidOperationException) { }
            Native.NtResumeProcess(process);
            System.Threading.Thread.Sleep(1);
        }
        throw new TimeoutException("the game does not start");
    }

    /// <summary>From now on the clock stands still until <see cref="Step"/>.</summary>
    public void Begin(uint clock = 0)
    {
        if (Clock != 0) return;
        Clock = clock != 0 ? clock : Native.timeGetTime();
        Set(Now, (int)Clock);
        Set(Limit, PatientCalls);
        Set(On, 1);
        Wait();
    }

    /// <summary>Lets the original go on with real time.</summary>
    public void End() { Set(On, 0); Set(Waiting, 0); }

    /// <summary>One round without time going on.</summary>
    public Hold Again() { Set(Waiting, 0); return Wait(); }

    /// <summary>One millisecond later. Returns at the next hold.</summary>
    /// <param name="by">More than one millisecond is what a slow computer does: the clock has gone on further when the next round begins.</param>
    public Hold Step(uint by = 1)
    {
        Set(Now, (int)(Clock += by));
        Set(Waiting, 0);
        return Wait();
    }

    /// <summary>What the original hears when it asks Windows whether a key is held (it does so when a script switches the keyboard on): posted keys are not held for Windows.</summary>
    public void Holds(int key, bool down) => Write(_block + Data + Keys + (key & 0xFF), [(byte)(down ? 0x80 : 0)]);

    public Hold Wait()
    {
        var since = Stopwatch.StartNew();
        for (int i = 0; Get(Waiting) == 0; i++)
            if (i > 2000 && since.ElapsedMilliseconds > 60_000) throw new TimeoutException("the original does not come back to its main loop");
        return (Hold)Get(Kind);
    }

    /// <summary>Where the last question for a message came from: the return address and the stack pointer.</summary>
    public (int From, int Stack) Asked => (Get(From), Get(Stack));

    int Get(int at) => Int(_block + Data + at);
    void Set(int at, int value) => Write(_block + Data + at, BitConverter.GetBytes(value));
    int Int(nint at) => BitConverter.ToInt32(Read(at, 4));

    public unsafe byte[] Read(nint at, int size)
    {
        var b = new byte[size];
        fixed (byte* p = b) if (!Native.ReadProcessMemory(_process, at, p, size, out nint got) || got != size) throw new InvalidOperationException($"cannot read {at:x}");
        return b;
    }

    public unsafe void Write(nint at, byte[] bytes)
    {
        fixed (byte* p = bytes) if (!Native.WriteProcessMemory(_process, at, p, bytes.Length, out _)) throw new InvalidOperationException($"cannot write {at:x}");
    }

    void Point(nint entry, int to)
    {
        Native.VirtualProtectEx(_process, entry, 4, 0x04, out uint before);
        Write(entry, BitConverter.GetBytes(to));
        Native.VirtualProtectEx(_process, entry, 4, before, out _);
    }

    Dictionary<string, nint> Modules()
    {
        const uint Only32Bit = 1;
        var handles = new nint[1024];
        if (!Native.EnumProcessModulesEx(_process, handles, handles.Length * nint.Size, out int needed, Only32Bit)) throw new InvalidOperationException("the process's modules cannot be listed");
        var found = new Dictionary<string, nint>(StringComparer.OrdinalIgnoreCase);
        foreach (nint h in handles.Take(needed / nint.Size))
        {
            var name = new StringBuilder(260);
            Native.GetModuleBaseNameW(_process, h, name, name.Capacity);
            found.TryAdd(name.ToString(), h);
        }
        return found;
    }

    /// <summary>The place in a module's import table that holds the address of a function.</summary>
    nint Entry(Dictionary<string, nint> modules, string module, string from, string function)
    {
        if (!modules.TryGetValue(module, out nint at)) throw new InvalidOperationException($"{module} is not loaded; there are {string.Join(", ", modules.Keys)}");
        nint head = at + Int(at + 60);
        string Text(nint a) { var b = new StringBuilder(); for (byte c; (c = Read(a++, 1)[0]) != 0;) b.Append((char)c); return b.ToString(); }
        for (nint d = at + Int(head + 24 + 104); Int(d + 12) != 0; d += 20)
        {
            if (!Text(at + Int(d + 12)).Equals(from, StringComparison.OrdinalIgnoreCase)) continue;
            nint names = at + (Int(d) != 0 ? Int(d) : Int(d + 16)), places = at + Int(d + 16);
            for (int i = 0; Int(names + 4 * i) is not 0 and var n; i++) if (n > 0 && Text(at + n + 2) == function) return Int(places + 4 * i) != n ? places + 4 * i : throw new InvalidOperationException($"{module} is still being loaded");
        }
        throw new InvalidOperationException($"{module} does not import {function}");
    }

    /// <summary>Just enough 32-bit machine code for the three pieces.</summary>
    sealed class Assembler(int at, int data)
    {
        readonly List<byte> _code = [];
        readonly Dictionary<string, int> _labels = [];
        readonly List<(int At, string To)> _open = [];

        public int At(string label) => at + _labels[label];
        void B(params byte[] bytes) => _code.AddRange(bytes);
        void D(int value) => _code.AddRange(BitConverter.GetBytes(value));
        void Label(string name) => _labels[name] = _code.Count;
        void Jump(byte[] op, string to) { B(op); _open.Add((_code.Count, to)); D(0); }
        void JumpOut(int address) { B(0xE9); D(address - (at + _code.Count + 4)); }

        public void Time(int real)
        {
            Label("time");
            B(0x83, 0x3D); D(data + On); B(0); // cmp [on], 0
            Jump([0x0F, 0x85], "ours"); // jne
            JumpOut(real);
            Label("ours");
            B(0x64, 0xA1); D(0x24); // eax = this thread
            B(0x3B, 0x05); D(data + Thread); // cmp eax, [thread]
            Jump([0x0F, 0x85], "answer");
            B(0xFF, 0x05); D(data + Calls); // inc [calls]
            B(0xA1); D(data + Limit); // eax = [limit]
            B(0x39, 0x05); D(data + Calls); // cmp [calls], eax
            Jump([0x0F, 0x82], "answer"); // jb
            B(0xB8); D((int)Hold.Time); // eax = 2
            Jump([0xE8], "gate");
            Label("answer");
            B(0xA1); D(data + Now); // eax = [now]
            B(0x31, 0xD2, 0xC3); // edx = 0, ret
        }

        /// <summary>Only the main loop's question, PeekMessage(&amp;message, 0, 0, 0, 1), begins a round.</summary>
        public void Peek(string name, int real)
        {
            string past = name + "-past";
            Label(name);
            B(0x83, 0x3D); D(data + On); B(0);
            Jump([0x0F, 0x84], past);
            foreach (byte argument in (byte[])[8, 12, 16]) { B(0x83, 0x7C, 0x24, argument, 0); Jump([0x0F, 0x85], past); } // cmp [esp+n], 0
            B(0x83, 0x7C, 0x24, 20, 1);
            Jump([0x0F, 0x85], past);
            B(0x64, 0xA1); D(0x24);
            B(0xA3); D(data + Thread); // [thread] = eax
            B(0x8B, 0x04, 0x24, 0xA3); D(data + From); // [from] = [esp]
            B(0x89, 0x25); D(data + Stack); // [stack] = esp
            B(0xB8); D((int)Hold.Round);
            Jump([0xE8], "gate");
            Label(past);
            JumpOut(real);
        }

        /// <summary>GetKeyState answers from our own table.</summary>
        public void KeyState(int real)
        {
            Label("state");
            B(0x83, 0x3D); D(data + On); B(0);
            Jump([0x0F, 0x85], "table");
            JumpOut(real);
            Label("table");
            B(0x0F, 0xB6, 0x44, 0x24, 4); // eax = the key
            B(0x0F, 0xBE, 0x80); D(data + Keys); // eax = its state, with the sign
            B(0xC2, 4, 0); // ret 4
        }

        /// <summary>Says that the original waits, and why, and spins until the probe has taken that back.</summary>
        public void Gate()
        {
            Label("gate");
            B(0xA3); D(data + Kind); // [kind] = eax
            B(0xC7, 0x05); D(data + Calls); D(0); // [calls] = 0
            B(0xFF, 0x05); D(data + Rounds);
            B(0xB8); D(1);
            B(0x87, 0x05); D(data + Waiting); // xchg [waiting], 1
            Label("spin");
            B(0xF3, 0x90); // pause
            B(0x83, 0x3D); D(data + Waiting); B(0);
            Jump([0x0F, 0x85], "spin");
            B(0xC3);
        }

        public byte[] Finish()
        {
            var code = _code.ToArray();
            foreach (var (from, to) in _open) BitConverter.GetBytes(_labels[to] - (from + 4)).CopyTo(code, from);
            return code;
        }
    }
}
