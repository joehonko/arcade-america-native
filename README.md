# Arcade America Native

A native Windows engine for **Arcade America** (7th Level, 1996) in C# and MonoGame. It reads your own copy of the game
and runs the game's own scripts, so the game plays as it always did, on today's Windows, without DOSBox, otvdm or other
helpers. Modern extras (any window size, gamepads, save anywhere, HD art, captions, easier play, accessibility) are
options, all off at first.

> **This repository contains no game files.** No art, sound, music, text, scripts or disassembly of the original. You
> need your own Arcade America CD (or its ISO, or the installed game); the engine reads it and never changes it.

An unofficial fan project, made with AI coding agents. Code only: the code is MIT-licensed, and the game itself stays
its owners' (see Legal).

## Status

| Part | State |
|---|---|
| Game | The whole game: every location, the hidden bonuses, the map, passwords, saves and the three endings, by running the original scripts; the tests play it through to the good ending, and it was played through by hand for 1.0 |
| Faithfulness | Compared with the original running under otvdm, millisecond by millisecond: script variables, sprites and pictures, in every location; with every option off the picture is pinned by a test |
| Modern basics | Any window size and full screen, Xbox-style gamepads, rebindable keys and buttons, save anywhere (F5/F9, eight slots), the original's saves brought in |
| HD art | Pictures at twice the size, made on your computer from your files by waifu2x; smooth movement between the original's steps |
| Easier play and accessibility | Countdown, lives, ammunition, health, villains off, any location, game speed, gentler jumping; colour-blind filters, reduced flashing, louder speech, tips, captions made on your computer by whisper.cpp |
| Tests | About 630; `dotnet test ArcadeAmerica.slnx -c Release`. Without the game most of them skip, none fail |

Only the 1996 Windows CD version has been examined; others get a warning (the files are recognised by size and
SHA-256). Known gaps are listed at the end of the player's guide, `release/README.txt`, and in `ROADMAP.md`.

## Download and play

Ready-made builds are on the repository's **Releases** page: `ArcadeAmerica-Native-<version>-win-x64.zip` for 64-bit
Windows 10 or 11, no .NET install needed, no game data inside.

1. Unzip it anywhere and start `arcadeamerica.exe`. Windows may warn about an unknown program: choose "More info",
   then "Run anyway".
2. On the first start, choose your game: the installed `ARCADE` folder, the CD, or the folder you unpacked the ISO into.
   The choice is remembered (`--choose-game` asks again).
3. F10 opens the engine options. Everything else is in `README.txt` inside the zip.

## Building from source

Requirements: Windows, the [.NET 10 SDK](https://dotnet.microsoft.com/), and your own copy of the game.

```
dotnet build ArcadeAmerica.slnx -c Release
dotnet run --project src/Game -c Release -- --game "D:\"
```

`--game` takes the CD, the `ARCADE` folder or the folder above it; without it the first start asks. Tests:
`dotnet test ArcadeAmerica.slnx -c Release` (tests that need the game look for an `ARCADE` folder above the build output
or in `ARCADE_AMERICA_DIR`, and skip without it). The release zip: `dotnet run --project src/Release -c Release` builds
it into `dist/` and runs the release check, which fails if the zip holds anything of the game, secrets, or anything
not on its list; `-- check <zip>` checks a zip again. Pushing a tag `v*` does the same on GitHub and publishes the
release (`.github/workflows/release.yml`).

Optional tools, never part of this repository or a release: [waifu2x-ncnn-vulkan](https://github.com/nihui/waifu2x-ncnn-vulkan)
for HD art and [whisper.cpp](https://github.com/ggml-org/whisper.cpp) with a Whisper model for captions. Put each in a
folder named `waifu2x...` or `whisper...` next to the program, next to the game, or in an `art-tools` folder.

## How it works

```
your game's files (read only) ──> Formats (7LB files, pictures, sounds, scripts)
                                      │
                                      ▼
                    Vm (the original's script interpreter) ──> Engine (Machine: sprites, input, sound, text; 1 ms steps)
                                                                   │
                                     Shell (options, saves, tips, captions) ──> Game (MonoGame window)
```

- **Scripts are run, not rewritten.** If a level misbehaves, the engine is fixed, not the level.
- **Facts are labelled.** Every claim about the original is marked Verified (with how) or Hypothesis; every script
  operation has its status and evidence in `OPERATIONS.md`. An unknown operation fails the tests and is logged by name
  in play.
- **Deterministic.** `Machine` takes one millisecond at a time and knows no clock, so a test runs minutes of the game in
  a second with the same result every time; recorded runs through the whole game (`tests/Runs`) are replayed by the
  tests.
- **Your files are never written to.** Changes are made in memory as files load.

## Project layout

| Folder | Contents |
|---|---|
| `src/Formats` | Reading the game's files: resources, pictures, palettes, sounds, music, scripts |
| `src/Vm` | The script interpreter |
| `src/Engine` | `Machine`: sprites, collisions, input, sound and text by the scripts' orders; no window, no clock |
| `src/Platform` | Windows text, sound and music, the settings file, finding and checking the game |
| `src/Hd`, `src/Convert` | Making, keeping and loading HD pictures (and the same as a command-line program) |
| `src/Shell` | Engine options and their screen, bindings, saves, tips, captions (no window, so all of it is tested) |
| `src/Game`, `src/Viewer` | The MonoGame window; a sprite viewer |
| `src/Probe` | Runs the original on a hidden desktop to compare with it (research tool) |
| `src/Release` | Makes and checks the release zip |
| `tools` | Research scripts and `FORMAT.md`, the file format as far as it is known |
| `ROADMAP.md` | Milestones M1 to M8 and every decision |

## Legal

Arcade America is © 1996 7th Level, Inc. This is an unofficial fan project, not affiliated with or endorsed by 7th
Level or the game's present owners. No game files are included or distributed; you need a legally obtained copy of the
game.

The code in this repository is released under the [MIT License](LICENSE). The licence covers this project's own code
and documentation only; it grants no rights to Arcade America or to anything made from your copy of it. Other people's
software in the release (the .NET runtime, MonoGame, SDL2, OpenAL Soft) is listed with its licence in
`release/THIRD-PARTY-NOTICES.txt`.
