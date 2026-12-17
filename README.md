# ACROL Core

**Arkan's Custom Radio Open Loader** lets players add their own radio stations to a game: music, a logo, DJ host segments, station IDs, jingles and ads.

This repository is the game-agnostic half of the project:

- **`spec/`**: the Station Pack Format, the contract between pack authors and game backends.
- **`Acrol.Core`**: models, pack loading and validation.
- **`Acrol.Authoring`**: turning a folder of songs into a finished pack, shared by `acrol` and the [ACROL app](https://github.com/acrol-project/acrol-app).
- **`Acrol.Backends`**: what every game backend needs, whatever the game: finding it, asking before changes, the permission from Windows, the record of what is installed, status and the command line.
- **`acrol`**: the command-line authoring tool (`example`, `validate`, `build`).

Game support lives in separate backend repositories. The first one is [acrol-gta5-enhanced](https://github.com/acrol-project/acrol-gta5-enhanced), for both editions of GTA V.

## Status

Early development. The [Station Pack Format](spec/station-pack-v1.md) is drafted, and `acrol` can create an example pack, check packs and build them. The GTA V backend plays them in the game, Enhanced and Legacy.

## Guides

- [Make your own station](docs/make-a-station.md)
- [Install ACROL for GTA V](https://github.com/acrol-project/acrol-gta5-enhanced/blob/main/docs/install.md)

## How it works

1. An author writes a **station pack**: a folder with a `station.json` manifest and audio files.
2. `acrol build` normalizes loudness, cuts silence at both ends of each file, transcodes the audio and writes a **built pack** that can be shared.
3. A game backend compiles built packs into that game's own radio data, so the stations behave like the game's own.

## Supporting another game

A backend is a small program named `acrol-<game>` that derives from `GameBackend` and `GameTarget` in `Acrol.Backends`. It says where the game is, what a station becomes in it, and which files have to change. The library does the rest, and refuses any change outside the game's `mods` folder. [MadeUpGame.cs](tests/Acrol.Core.Tests/MadeUpGame.cs) is a complete example. The app finds the program by its name and talks to it as described in the [backend protocol](docs/backend-protocol.md), so it needs no changes.

## Requirements

- .NET 10 SDK to build.
- [ffmpeg](https://ffmpeg.org/) 5.1 or newer on your `PATH` to run `acrol build`. It is not bundled. Players who only install built packs don't need it.

## Building

```
dotnet build
dotnet test
```

## Trying it

```
dotnet run --project src/Acrol.Cli -- example my-station
dotnet run --project src/Acrol.Cli -- validate my-station
dotnet run --project src/Acrol.Cli -- build my-station
```

## Content policy

This repository contains no copyrighted audio and no game assets. Examples and test data use audio generated in code. Only make and share packs with audio you have the right to use.

## Licence

[MIT](LICENSE). Credit is appreciated.

ACROL is not affiliated with or endorsed by any game publisher.
