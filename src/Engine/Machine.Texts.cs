using System.Globalization;
using System.Text;
using ArcadeAmerica.Formats;
using ArcadeAmerica.Vm;

namespace ArcadeAmerica.Engine;

/// <summary>Texts: string slots, text sprites, typing, and the settings file.</summary>
public sealed partial class Machine
{
    const int Centre = 1, Right = 2, Middle = 4, Bottom = 8, LongestText = 127;
    const char TypingMark = '_';

    /// <summary>A text resource while it is in use: scripts change its contents and colour.</summary>
    sealed class LiveText(int id, TextItem item, Func<LiveText, TextLook> look) : ITextPicture
    {
        public int Id => id;
        public TextLook Look => look(this);
        public TextItem Item => item;
        public string Text = "";
        public byte Colour = (byte)item.Colour;
        public SpritePicture Picture = null!;
    }

    readonly Dictionary<int, LiveText> _texts = [];
    readonly Dictionary<string, StringStore> _savedStrings = new(StringComparer.OrdinalIgnoreCase);
    StringStore _strings = null!;
    // Typing: the text it happens in (an operand, 0 = none), where the result goes, and the script that follows
    ushort _textInput, _typedTarget, _typedScript;
    int _typedLength;
    bool _typedDigits;
    string _typedBefore = "";

    void RegisterTexts()
    {
        Scripts.Register(0x29, op => { if (_strings.Get(op.U16(4)) is { } f) SetText(Text(op.U16(2)), TextFormat.Format(f, Scripts.Value(op.U16(6)))); return true; });
        Scripts.Register(0x36, StartTyping);
        Scripts.Register(0x38, PrintText);
        Scripts.Register(0x39, op => { CompareTexts(op, StringComparison.Ordinal); return true; });
        Scripts.Register(0x3A, op => { CompareTexts(op, StringComparison.OrdinalIgnoreCase); return true; });
        Scripts.Register(0x3B, ReadSetting);
        Scripts.Register(0x3C, WriteSetting);
        Scripts.Register(0x5E, op =>
        {
            var t = Text(op.U16(2));
            t.Colour = (byte)op.U16(4);
            Renew(t);
            return true;
        });
        Scripts.RegisterBuiltIn(57, a => Compare(_strings.Get((ushort)a[0]), _strings.Get((ushort)a[1]), StringComparison.Ordinal));
        Scripts.RegisterBuiltIn(58, a => Compare(_strings.Get((ushort)a[0]), _strings.Get((ushort)a[1]), StringComparison.OrdinalIgnoreCase));
        Scripts.RegisterBuiltIn(99, a => (short)(_strings.Get((ushort)a[0])?.Length ?? 0));
        Scripts.RegisterBuiltIn(116, a => _strings.Get((ushort)a[0]) is { } s && a[1] >= 0 && a[1] < s.Length ? (short)s[a[1]] : (short)0);
        Scripts.RegisterBuiltIn(117, a =>
        {
            ushort slot = (ushort)a[0];
            if (slot == 0 || StringStore.IsStored(slot) || (uint)a[1] >= LongestText) return null;
            // Behind the end the original writes into memory that no text reaches: nothing to see, so nothing is done.
            string s = _strings.Get(slot)!;
            if (a[1] > s.Length) return null;
            char c = (char)(a[2] & 0xFF);
            _strings.Set(slot, c == 0 ? s[..a[1]] : a[1] == s.Length ? s + c : s[..a[1]] + c + s[(a[1] + 1)..]);
            return null;
        });
    }

    static short Compare(string? a, string? b, StringComparison how) => a == null || b == null ? (short)0 : (short)Math.Sign(string.Compare(a, b, how));

    void CompareTexts(Op op, StringComparison how)
    {
        if (_strings.Get(op.U16(4)) is { } a && _strings.Get(op.U16(6)) is { } b) Store(op.U16(2), Compare(a, b, how));
    }

    bool PrintText(Op op) // A368
    {
        if (StringStore.IsStored(op.U16(2)) || op.U16(2) == 0 || _strings.Get(op.U16(4)) is not { } format) return true;
        if (op.U16(6) == 0) { _strings.Set(op.U16(2), format); return true; }
        var values = new object[op.U16(6)];
        for (int i = 0; i < values.Length; i++)
            values[i] = op.Byte(10 + 4 * i) != 0 ? Scripts.Value(op.U16(8 + 4 * i)) : _strings.Get(op.U16(8 + 4 * i)) ?? "";
        _strings.Set(op.U16(2), TextFormat.Format(format, values));
        return true;
    }

    // ---- Texts that sprites show (DE60, DFA4, DA60) ----

    LiveText Text(ushort raw)
    {
        int id = Scripts.ResourceId(raw);
        if (_texts.TryGetValue(id, out var t)) return t;
        t = NewText(id);
        t.Text = _strings.Get(t.Item.Text) ?? "";
        return _texts[id] = t;
    }

    LiveText NewText(int id)
    {
        var t = new LiveText(id, File.ReadText(id), LookOf);
        t.Picture = new SpritePicture(0, () => DrawText(t)) { Part = id, Text = t };
        return t;
    }

    TextLook LookOf(LiveText t) => new(_strings.Get(t.Item.Font) ?? "", Scripts.Value(t.Item.PointSize.Raw), t.Text, t.Colour, t.Item.MaxWidth, t.Item.MaxHeight, t.Item.Flags);

    void ForgetText(int id) { if (_texts.TryGetValue(id, out var t) && !_sprites.Values.Any(s => s.Frames.Contains(t.Picture))) _texts.Remove(id); }

    void SetText(LiveText t, string text)
    {
        t.Text = text.Length <= LongestText ? text : text[..LongestText];
        Renew(t);
    }

    void Renew(LiveText t)
    {
        t.Picture.Renew();
        Layer.PictureChanged(t.Picture);
    }

    (Bitmap8, int, int) DrawText(LiveText t)
    {
        var i = t.Item;
        var look = LookOf(t);
        var b = _settings.Text.Draw(look.Font, look.Size, look.Text, look.Colour, look.MaxWidth, look.MaxHeight, look.Flags);
        // The hotspot puts the sprite's place at the left, the middle or the right of the text, and the same from top to bottom.
        int x = i.OffsetX + ((i.Flags & Right) != 0 ? -(b.Width / 2) : (i.Flags & Centre) != 0 ? 0 : (b.Width - 1) / 2);
        int y = i.OffsetY + ((i.Flags & Bottom) != 0 ? -(b.Height / 2) : (i.Flags & Middle) != 0 ? 0 : (b.Height - 1) / 2);
        return (b, x, y);
    }

    // ---- Typing (E3D0 to E436) ----

    bool StartTyping(Op op)
    {
        if (_textInput != 0) EndTyping(cancel: false);
        if (op.U16(2) == 0) return true;
        (_textInput, _typedTarget, _typedScript) = (op.U16(2), op.U16(4), op.U16(6));
        _typedLength = op.Byte(0xA) == 0 ? LongestText : op.Byte(0xA);
        _typedDigits = op.Byte(0xB) != 0;
        var t = Text(_textInput);
        _typedBefore = t.Text;
        SetText(t, t.Text + TypingMark);
        return true;
    }

    void TypeCharacter(char c)
    {
        const char Escape = '\x1B', Enter = '\r', Backspace = '\b';
        if (_textInput == 0) return;
        var t = Text(_textInput);
        string typed = t.Text.TrimEnd(TypingMark);
        if (c is Escape or Enter) EndTyping(cancel: c == Escape);
        else if (c == Backspace) { if (typed.Length > 0) SetText(t, typed[..^1] + TypingMark); }
        else if (c >= ' ' && c != '@' && typed.Length < _typedLength && (!_typedDigits || char.IsAsciiDigit(c))) SetText(t, typed + c + TypingMark);
    }

    void EndTyping(bool cancel)
    {
        var t = Text(_textInput);
        SetText(t, cancel ? _typedBefore : t.Text[..^1]);
        if (_typedTarget != 0 && !StringStore.IsStored(_typedTarget)) _strings.Set(_typedTarget, t.Text);
        if (_typedScript != 0) Scripts.Posted.Add(_typedScript, 0, 0);
        _textInput = 0;
    }

    // ---- Settings (B282): the original keeps them in 7THLEVEL.INI in the Windows folder ----

    string Section(Op op) => op.U16(6) != 0 && _strings.Get(op.U16(6)) is { } s ? s : "ArcadeAmerica";

    bool ReadSetting(Op op)
    {
        if (_strings.Get(op.U16(4)) is not { } key) return true;
        string section = Section(op);
        // A setting that is not there changes nothing: the scripts set their own starting values first.
        if (_settings.Saved.Read(section, key) is not { Length: > 0 } value) return true;
        bool text = op.Byte(9) != 0;
        if (text) value = TextFormat.Unescape(value);
        if (op.Byte(8) != 0) value = TextFormat.Decode(value, section[0]);
        if (!text) Store(op.U16(2), TextFormat.ToNumber(value));
        else if (op.U16(2) != 0 && !StringStore.IsStored(op.U16(2))) _strings.Set(op.U16(2), value);
        return true;
    }

    bool WriteSetting(Op op)
    {
        if (_strings.Get(op.U16(4)) is not { } key) return true;
        string section = Section(op);
        bool text = op.Byte(9) != 0;
        string value = text ? _strings.Get(op.U16(2)) ?? "" : Data[Data.Address(op.U16(2))].ToString(CultureInfo.InvariantCulture);
        if (op.Byte(8) != 0) value = TextFormat.Encode(value, section[0]);
        if (text) value = TextFormat.Escape(value);
        _settings.Saved.Write(section, key, value);
        return true;
    }
}

/// <summary>The small text functions of Windows and the C library that the scripts count on.</summary>
public static class TextFormat
{
    /// <summary>The formats of wsprintf that the game uses: %d %i %u %x %c %s with width, zeros and left alignment.</summary>
    public static string Format(string format, params object[] values)
    {
        var result = new StringBuilder();
        int next = 0;
        for (int i = 0; i < format.Length; i++)
        {
            if (format[i] != '%') { result.Append(format[i]); continue; }
            if (++i >= format.Length) break;
            if (format[i] == '%') { result.Append('%'); continue; }
            bool left = false, zeros = false;
            for (; i < format.Length && format[i] is '-' or '0' or '#'; i++) (left, zeros) = (left || format[i] == '-', zeros || format[i] == '0');
            int width = 0;
            for (; i < format.Length && char.IsAsciiDigit(format[i]); i++) width = width * 10 + format[i] - '0';
            if (i >= format.Length) break;
            object value = next < values.Length ? values[next++] : (short)0;
            string text = (format[i], value) switch
            {
                ('s', string s) => s,
                ('d' or 'i', short n) => n.ToString(CultureInfo.InvariantCulture),
                ('u', short n) => ((ushort)n).ToString(CultureInfo.InvariantCulture),
                ('x', short n) => ((ushort)n).ToString("x", CultureInfo.InvariantCulture),
                ('X', short n) => ((ushort)n).ToString("X", CultureInfo.InvariantCulture),
                ('c', short n) => ((char)(n & 0xFF)).ToString(),
                _ => throw new ScriptErrorException($"text format '{format}' does not fit {value}"),
            };
            result.Append(left ? text.PadRight(width) : zeros && text.StartsWith('-') ? "-" + text[1..].PadLeft(width - 1, '0') : text.PadLeft(width, zeros ? '0' : ' '));
        }
        return result.ToString();
    }

    /// <summary>atoi: the number a text starts with, or 0.</summary>
    public static short ToNumber(string text)
    {
        text = text.TrimStart();
        int at = text is ['-' or '+', ..] ? 1 : 0, n = 0;
        for (; at < text.Length && char.IsAsciiDigit(text[at]); at++) n = unchecked(n * 10 + text[at] - '0');
        return unchecked((short)(text is ['-', ..] ? -n : n));
    }

    public static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\"", "\\\"");

    public static string Unescape(string s)
    {
        var result = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] != '\\') { result.Append(s[i]); continue; }
            if (++i >= s.Length) break;
            result.Append(s[i] switch { 'n' or 'N' => '\n', 'r' or 'R' => '\r', 't' or 'T' => '\t', var c => c });
        }
        return result.ToString();
    }

    /// <summary>The original hides high scores and saved games this way: each character plus a key, as two characters (exe AF62, AF02).</summary>
    public static string Encode(string s, char key)
    {
        var result = new StringBuilder();
        foreach (char c in s) { int v = c + key & 0xFF; result.Append((char)('0' + (v & 15))).Append((char)('0' + (v >> 4))); }
        return result.ToString();
    }

    public static string Decode(string s, char key)
    {
        var result = new StringBuilder();
        for (int i = 0; i + 1 < s.Length; i += 2) result.Append((char)((s[i] - '0' | (s[i + 1] - '0') << 4) - key & 0xFF));
        return result.ToString();
    }
}
