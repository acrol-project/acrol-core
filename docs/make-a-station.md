# Make your own station

> **There is an easier way.** The [ACROL app](https://github.com/acrol-project/acrol-app/releases/latest) has a station maker: drop in songs and a picture, and press **Build**. This guide is for making stations with commands and a text editor. Both work on the same kind of folder, so you can use either at any time.

This guide takes you from a folder of songs to a finished station file. You need `acrol` and [ffmpeg](https://ffmpeg.org/) 5.1 or newer. To play stations in GTA V, follow its [install guide](https://github.com/acrol-project/acrol-gta5-enhanced/blob/main/docs/install.md) first. ffmpeg is extra: `winget install Gyan.FFmpeg` installs it. Open a new PowerShell window afterwards.

Commands are for PowerShell on Windows.

## The short version

1. Make a folder with your songs, a logo and a file named `station.json`.
2. `acrol validate my-station` checks it.
3. `acrol build my-station` makes a `.radiopack` file.
4. Put that file in `Documents\ACROL\stations` and run `acrol gta5 sync`.

To see a complete station first, run `acrol example example-station`. It makes one to look through and learn from. It only plays test tones, so you won't want it in your game.

## 1. Make the folder

```
my-station\
  station.json
  logo.png
  logo-mono.png
  audio\
    first.mp3
    second.flac
```

Songs can be WAV, FLAC, MP3 or Ogg Vorbis. Simple file names without accents save you trouble. You don't have to even out the volume or cut silence at the start and end: `acrol build` does both, and never changes your own files. To choose yourself where a sound starts or ends, or to fade it in or out, give it `trimStartMs`, `trimEndMs`, `fadeInMs` or `fadeOutMs`; the ACROL app has a timeline for this.

Two or three songs are enough to try things out. For a station you will keep, more is better, since songs repeat.

## 2. Write station.json

Copy this into `station.json` with any text editor, and change it to match your files:

```json
{
  "specVersion": "1.0",
  "id": "my-first-station",
  "name": "My First Station",
  "logo": "logo.png",
  "logoMono": "logo-mono.png",
  "tracks": [
    { "id": "first-song", "file": "audio/first.mp3", "title": "First Song", "artist": "Some Band" },
    { "id": "second-song", "file": "audio/second.flac", "title": "Second Song", "artist": "Another Band" }
  ]
}
```

- **`id`** is the station's permanent identity: lower-case letters, digits and hyphens. Don't change it later, or the game side sees a different station. Every song needs an `id` of its own too.
- **`name`** is what the game shows, up to 40 characters.
- **`file`** uses forward slashes and the same capital letters as the file itself.
- Put a comma between entries, but not after the last one. This is the most common mistake.

## 3. Make the logos

| File | Size | Used for |
|---|---|---|
| `logo.png` | 512x512 | The station's logo. Required. |
| `logo-mono.png` | 128x128 | The icon on the radio wheel, in one colour. Optional. |

Without `logo-mono.png`, the wheel shows the logo. In GTA V it is drawn in a few flat colours, eight at most, so a drawing comes out well and a photograph comes out like a poster.

With `logo-mono.png`, the wheel shows that: its light parts become white, and everything else becomes black. The game's own stations are white on black, so this is what blends in best.

Either way the icon is round, so keep the corners empty. Bold, simple shapes work best; the icon is small.

Draw them in any image editor, or let ffmpeg make them from a picture:

```powershell
ffmpeg -i cover.jpg -vf "scale=512:512:force_original_aspect_ratio=increase,crop=512:512" -frames:v 1 -update 1 my-station\logo.png
```

```powershell
ffmpeg -i my-station\logo.png -vf "format=gray,lut=y='if(gt(val,128),255,0)',scale=128:128" -frames:v 1 -update 1 my-station\logo-mono.png
```

In the second command, `128` after `val,` decides what counts as light, from 0 to 255. Raise it for less white, lower it for more.

## 4. Check and build

```powershell
acrol validate my-station
```

Errors name the place in `station.json`. Fix them and run it again. Then:

```powershell
acrol build my-station
```

This writes `my-first-station.radiopack` to the current folder. It is named after the station's `id`.

## 5. Play it

Move the `.radiopack` file to `Documents\ACROL\stations`, close the game, and run:

```powershell
acrol gta5 sync
```

Then start the game in **Story Mode**. Never start GTA Online with mods installed.

After changing something, build again, replace the file, and run `sync` again.

## Add a host, jingles and adverts

All of these are optional lists in `station.json`, next to `tracks`:

```json
  "hosts": [ { "id": "sam", "name": "Sam" } ],
  "segments": [
    { "id": "hello", "kind": "chatter", "file": "audio/hello.mp3", "host": "sam" }
  ],
  "idents": [
    { "id": "jingle-one", "kind": "jingle", "file": "audio/jingle.mp3" }
  ],
  "ads": [
    { "id": "burger-ad", "file": "audio/burger.mp3" }
  ],
```

- **Segments** are clips of a host talking. Write them to fit between any two songs: in GTA V they play between songs, not over them. Clips tied to one song with `tracks` are left out there for now.
- **Idents** say or sing the station's name. Make them at least three seconds long, silence included.
- **Ads** are your own adverts.

To let the game play its own adverts and news on your station, add:

```json
  "gameContent": { "ads": true, "news": true },
```

## Change a station that is already built

You do not need the folder a station was made from to change it. In the ACROL app, press **Edit** next to a station: the app unpacks it into a folder in `Documents\ACROL\projects`, and you can take out songs, turn off adverts, rename it, change its picture or add songs of your own. The [app's guide](https://github.com/acrol-project/acrol-app#change-a-station-you-added) explains the buttons.

That folder is an ordinary station folder, so `acrol validate` and `acrol build` work on it too. Two things are different:

- **The sounds are finished already.** They were evened out and cut when the station was first built. A file named `.acrol-built.json` in the folder lists them, and `acrol build` copies each one as it is. Only sounds that you add or replace are converted, so nothing loses quality by being compressed twice. If nothing has to be converted, `acrol build` does not need ffmpeg.
- **Leave that file alone.** Without it, every sound is converted again. The same happens to one sound when you give it another `gainDb`.

A station that comes out different is marked as a changed version of the one you started from. The ACROL app uses that to keep the original for you.

## Good to know

- **One song too loud or quiet?** Give it a `gainDb`, for example `"gainDb": -2`, and build again.
- **The order is the game's choice.** GTA V currently ignores `weight` and `rotation`. `sync` tells you about everything it could not follow.
- **Everything else** you can write in `station.json` is in the [Station Pack Format](../spec/station-pack-v1.md).

## Sharing

A `.radiopack` contains your audio files. Share it only if you have the right to share everything in it: your own recordings, or music whose licence allows it. A bought song or a streaming subscription doesn't give you that right. The same goes for a station you changed: it is still its author's work, so ask before you pass it on.

Never share the files that `sync` writes to the game's folder.
