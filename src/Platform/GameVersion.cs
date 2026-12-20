using System.Security.Cryptography;

namespace ArcadeAmerica.Platform;

/// <summary>What a chosen folder holds, compared with the copy of the game this engine was made with.</summary>
public enum GameState { Fine, Missing, Different }

public sealed record GameCheck(GameState State, IReadOnlyList<string> Files)
{
    /// <summary>The words shown to the player.</summary>
    public string Message => State switch
    {
        GameState.Missing => (Files.Count == GameVersion.Files.Count(k => k.Needed) ? "Arcade America's files are not in this folder."
            : $"This folder does not hold the whole game. Missing: {string.Join(", ", Files)}.")
            + "\n\nChoose the ARCADE folder of your installed game, or your Arcade America CD (or the folder you unpacked its ISO into). If you played from the CD before, put it back in the drive.",
        GameState.Different => $"These files are not the same as in the version of Arcade America this program knows (the 1996 Windows CD): {string.Join(", ", Files)}.\n\nThe game may still play, but it may also stop or behave strangely.",
        _ => "",
    };
}

/// <summary>
/// The files the engine reads from the player's game, with the size and SHA-256 they have in the copy it was made with (measured with
/// sha256sum on 2026-12-20; the only copy examined, see ROADMAP "Risks"). A list of sizes and hashes holds nothing of the game.
/// </summary>
public static class GameVersion
{
    public sealed record Known(string Name, long Size, string Sha256, bool Needed);

    public static readonly Known[] Files =
    [
        new("ARCADE.BIN", 6804081, "ec12f2e8c2e64b2e8b8114ce36dfeac55c521e8f28bfcb3f11a960386ae5f983", true),
        new("ARCALA.BIN", 8773736, "dd8ac58c671a4baa7d82b4db76a1b5ca279b9da30aa22eb2817f75d4971f1ef4", true),
        new("ARCALC.BIN", 10388237, "0458ae5241526374e1e854fd66824e443c6fd147f432400fae8f37c72e627d7b", true),
        new("ARCCAN.BIN", 7704527, "d010cac46deebc49982209b920af37b718ff2fba8f1d46e21557d3ad74eb8b1b", true),
        new("ARCMAP.BIN", 12176298, "9fd6f651521663829c41a5eb245c492f1cf95658632c80f6512c10ca61e058df", true),
        new("ARCMAR.BIN", 8239812, "184903dc5c75118f17357d60b2f22019d1d190becce1131022a2d817acf61a8d", true),
        new("ARCMIA.BIN", 8000921, "c1caf120b3358142f52f3be5faa97b1381e2e95a8f05c5350972d5d9b210c2d9", true),
        new("ARCMIA1.BIN", 3926259, "f1914a9ab3865bd5155d94c58688eaeea6adec12b363585b8e3203ac5759403b", true),
        new("ARCNEW.BIN", 8051417, "e55d04996dff58b18f7f94ae1723b619c0a4d560dca62389c4e04dd1f5096ff7", true),
        new("ARCNEW1.BIN", 4274210, "609014ea4a24748cb99f79b94c17f1e16cbe5c7d8f95e88402e4624d1d61f616", true),
        new("ARCOKL.BIN", 8123840, "c0886a15a64431a4c974dc0760b312024b8259781a937370d7f798791808bbbd", true),
        new("ARCOKL1.BIN", 4127849, "0b2a6f1f8ef13171a323eda57d15f12bacc77a8100fde255dfae5cb7f296f92f", true),
        new("ARCRUS.BIN", 8000970, "4ebe3b1c1e99b1e1ce9790a7994a1e35e8b57d432dc424f8ffee9d7fa37749f5", true),
        new("ARCSETUP.BIN", 2208265, "435495a5f684ac8b367b939d99815a4dc250cee3f34b2adde9d6ad0977e57373", true),
        new("ARCVEG.BIN", 10536452, "7670a8062136994cf051dadda83631a2ec71a48d826687ce9a14fcf8a6ee9e3a", true),
        new("ARCWAS.BIN", 7446962, "22adb48c4d9e227aef0878eb31b512dc8fb4b568a3f9b14b6bb8fd356c315e4a", true),
        new("ARCWOO.BIN", 4479442, "431663bcf2ee81e8597f57e629340d9a3df557b2c783eb4a6ff07392a83b5f4c", true),
        // read for the mouse cursors and the fonts; without them Windows' arrow and font stand in
        new("ARCADE.EXE", 107008, "f825ba90c43e88f71c08bc65310e95ded13215d853e667549d8abf69d38754c4", false),
        new("ARA_____.TTF", 41348, "b55a06d954c742302a3f67480a68000349d3daf7e49de8a96ca8d096556824ad", false),
        new("BATTBB__.TTF", 67680, "e6bbb3c2f25ae7a2131974d847d7aafa1d8df24cc96dd35d1e7b255ed6b821e0", false),
    ];

    /// <summary>
    /// Missing needed files come first; then any file whose size or SHA-256 differs. <paramref name="remembered"/> is a stamp of a folder
    /// found fine before (each file's size and time): when it is unchanged the hashes are not read again.
    /// </summary>
    public static GameCheck Check(string folder, string? remembered, out string stamp)
    {
        var present = Files.Select(k => (k, Info: new FileInfo(Path.Combine(folder, k.Name)))).ToList();
        stamp = string.Join(";", present.Where(p => p.Info.Exists).Select(p => $"{p.k.Name}:{p.Info.Length}:{p.Info.LastWriteTimeUtc.Ticks}"));
        var missing = present.Where(p => p.k.Needed && !p.Info.Exists).Select(p => p.k.Name).ToList();
        if (missing.Count > 0) return new(GameState.Missing, missing);
        if (remembered == stamp) return new(GameState.Fine, []);
        var different = present.Where(p => p.Info.Exists && (p.Info.Length != p.k.Size || Hash(p.Info.FullName) != p.k.Sha256)).Select(p => p.k.Name).ToList();
        return different.Count > 0 ? new(GameState.Different, different) : new(GameState.Fine, []);
    }

    static string Hash(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            return Convert.ToHexStringLower(SHA256.HashData(stream));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }
}
