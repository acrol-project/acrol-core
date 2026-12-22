# Station Pack Format 1.0

A station pack describes one radio station: its songs, host clips, idents, adverts and logos. It knows nothing about any particular game. A game backend turns it into that game's own radio data.

Status: draft. It may still change while ACROL is at version 0.x.

## The pack

A pack is a folder with `station.json` at its top, or that folder zipped with the extension `.radiopack` (`station.json` at the top of the zip, not inside a subfolder).

| | Source pack | Built pack |
|---|---|---|
| Made by | you | `acrol build` |
| Audio | WAV, FLAC, MP3 or Ogg Vorbis | Ogg Vorbis, 48 kHz, stereo, loudness adjusted |
| Computed fields | optional | required |
| `build` field | absent | present |

Game backends accept built packs only.

`station.json` is UTF-8 JSON. Field names and values are case-sensitive.

- **Ids** are 2 to 63 lower-case letters, digits or hyphens, starting with a letter or digit. They are unique within their list.
- **Paths** are relative to the pack folder, use forward slashes, and cannot contain `..`. Spell them with the same capital letters as the file.
- **Unknown fields** are ignored with a warning. Fields starting with `x-` are free for other tools and never cause one. `x-gta5` is reserved for settings that only make sense for GTA V, and `x-acrol-edit` for stations that were changed after they were built (see below).

### Changing a built pack

A built pack can be unpacked into a folder, changed there, and built again. The ACROL app does this when a player edits a station. Such a folder is a source pack with one more file, `.acrol-built.json`, which lists the sounds that came out of the first build.

`acrol build` copies each of these sounds as it is, with the values that were measured for it, as long as its file and its `gainDb` are unchanged and it has none of `trimStartMs`, `trimEndMs`, `fadeInMs` and `fadeOutMs`. It encodes only what is new or changed, so nothing is compressed twice. A folder in which nothing has to be encoded is built without ffmpeg. Without the file, every sound is encoded again. The file is not part of the format, and no pack contains it.

When the result differs from the pack that was unpacked, `acrol build` adds `"x-acrol-edit": { "original": "sha256:..." }` to it: the `contentHash` of the pack as it was before. A station that is changed several times keeps naming the first one. Tools may use this to tell a changed station from its author's version. Unpacked and built again without a change, a pack keeps its `contentHash`.

## Station

| Field | Required | Meaning |
|---|---|---|
| `specVersion` | yes | `"1.0"` |
| `id` | yes | Permanent identity of the station. Keep it when you release a new version. |
| `name` | yes | Up to 40 characters. Shown in the game. |
| `shortName` | | Up to 16 characters, for places with little room. |
| `version` | | Version of your pack, such as `"1.2.0"`. |
| `tagline` | | Up to 120 characters. |
| `frequency` | | For example `"98.4 FM"`. |
| `genre` | | Free text. A backend may use it to choose which vehicles play the station. |
| `language` | | Language code such as `"en"` or `"fr-CA"`. |
| `authors` | | List of names. |
| `logo` | yes | PNG, 512x512. |
| `logoSmall` | | PNG, 128x128. The logo for small places, such as a radio wheel. Made from `logo` by `acrol build` when missing. |
| `logoMono` | | PNG, 128x128, white on transparent. A game whose own stations have one-colour icons shows this one, so that the station blends in. Without it, such a game shows `logoSmall`, as well as it can draw it. |
| `source` | | Where the music comes from: `{ "type": "local" }`, which is also the default. No other value exists in version 1. |
| `hosts` | | See below. |
| `tracks` | yes | At least one. |
| `segments` | | Clips of a host talking. |
| `idents` | | Station identification, jingles, sweepers. |
| `ads` | | Your own adverts. |
| `gameContent` | | What the player's game may add. |
| `rotation` | | Wishes about scheduling. |
| `build` | built packs | Written by `acrol build`. |

## Fields shared by every audio entry

Tracks, segments, idents and ads all have these.

| Field | Required | Meaning |
|---|---|---|
| `id` | yes | |
| `file` | yes | |
| `gainDb` | | Louder or quieter than the automatic level, from -24 to 24. Default 0. |
| `weight` | | How often it is picked compared with the others in its list. Default 1. |
| `trimStartMs`, `trimEndMs` | | Where the sound starts and ends, as positions in your own file. Source packs only. Without one, `acrol build` cuts the silence at that end. |
| `fadeInMs`, `fadeOutMs` | | How long the sound takes to come up from nothing at its start, and to go down to nothing at its end: 0 to 60000. Default 0. Source packs only. |
| `durationMs`, `loudnessLufs`, `truePeakDb` | built packs | Computed by `acrol build`. |

`acrol build` brings every file to -16 LUFS plus its `gainDb`, with a true peak of at most -1 dBTP. Files with room for it are only turned up or down. A limiter holds back peaks that would not fit, and sound with very strong peaks may stay a little quieter.

It also cuts silence at the start and end of every file: whatever stays more than 40 dB below the file's own loudness. A little is kept (0.05 s before, 0.25 s after), pauses inside a file are not touched, and no file is cut to less than three seconds, so a padded ident keeps its padding up to there. `introEndMs` and `outroStartMs` are moved to match, so always give them as positions in your own file.

`trimStartMs` and `trimEndMs` say where a sound starts and ends instead. Each replaces the automatic cut at its own end only, and is taken as it is: nothing is kept before or after it, and the three seconds do not apply. `"trimStartMs": 0` keeps a file from its very first moment. At least 0.4 s must be left. The loudness is then that of the part that plays.

`fadeInMs` and `fadeOutMs` fade the sound in and out evenly: the level rises or falls in a straight line. Fades that are longer than the sound are shortened, the fade-out first. `loudnessLufs` is measured before the fades, so that a sound with long fades is as loud between them as the others.

All four are applied by `acrol build` and are not part of a built pack: there they are in the sound itself.

In a built pack `gainDb` is already part of the audio. A backend must not apply it again. It may bring the whole pack to the level of its game, keeping the differences that `gainDb` asks for. The measured values describe the file in the pack.

## Hosts

`id` and `name` (up to 60 characters), both required.

## Tracks

| Field | Required | Meaning |
|---|---|---|
| `title`, `artist` | yes | Shown in the game. Up to 120 characters. |
| `album`, `year` | | |
| `artistKey` | | Give the same value to tracks whose `artist` is written differently but counts as the same one. |
| `introEndMs` | | Where the instrumental opening ends: a host may talk until then. |
| `outroStartMs` | | Where a host may start talking at the end. |

## Segments

| Field | Required | Meaning |
|---|---|---|
| `kind` | yes | `intro` (before or over the start of a track), `outro` (after or over the end), `chatter` (anywhere). |
| `host` | | Id of a host. |
| `tracks` | | Ids of the tracks this intro or outro is about. Without it, it fits any track. Not used for chatter. |
| `overlay` | | Whether the clip may be played over music. Default true. |

`overlay` is a permission, not a promise. Where a game cannot play a host over music, the backend plays the clip between songs. Record clips so that they also work on their own. A backend that cannot keep a clip with the tracks in its `tracks` list leaves it out and says so, rather than announce the wrong song.

## Idents

`kind` is `id` (default), `jingle` or `sweeper`.

Make idents at least three seconds long, counting silence. A game may start the next item before the current one ends, so a very short ident lets the two songs around it overlap.

## Ads

Only the shared fields.

## Game content

Both are false unless you say otherwise. Nothing from a game is ever stored in a pack: the player's own game plays it.

| Field | Meaning |
|---|---|
| `ads` | The game may play its own adverts on this station. |
| `news` | The game may play its own news on this station. |

## Rotation

In a game, the game's own scheduler decides what plays. These fields are wishes. A backend follows each as far as its game allows and reports what it did with them. Leave a field out to accept the game's normal behaviour.

| Field | Meaning |
|---|---|
| `noRepeatWindow` | Number of other tracks before one may repeat. |
| `artistSeparation` | Number of other tracks before an artist may repeat. |
| `crossfadeMs` | Overlap between items. |
| `break.everyTracks` | `{ "min": 2, "max": 4 }`: tracks between two breaks. |
| `break.maxAds` | Most adverts in one break. |
| `probabilities` | `intro`, `outro`, `chatter`, `sweeper`: from 0 to 1. |

## Build

Present in built packs only: `tool`, `toolVersion`, `date`, `contentHash` (`sha256:` and 64 hexadecimal digits) and `loudnessTargetLufs`.

`contentHash` changes whenever the audio, the images or the manifest change, so a backend can tell whether a station needs compiling again. Treat it as an opaque value: how it is computed is not part of the format.

## What `acrol validate` reports

The codes are stable. The wording of messages is not.

| Code | Level | Meaning |
|---|---|---|
| `unreadable-pack` | error | The folder or zip cannot be opened. |
| `missing-manifest` | error | No `station.json` at the top. |
| `invalid-json` | error | Not valid JSON, not UTF-8, or a field appears twice. |
| `unsupported-version` | error | Another major version of this format. |
| `missing-field` | error | A required field or entry is absent. |
| `wrong-type` | error | For example text where a number is expected. |
| `invalid-value` | error | Right type, wrong content. |
| `out-of-range` | error | A number or a position outside its limits. |
| `duplicate-id` | error | Two entries of a list share an id. |
| `unknown-reference` | error | A host or track id that does not exist. |
| `unsafe-path` | error | A path that leaves the pack or cannot exist on Windows. |
| `missing-file` | error | A named file is not in the pack. |
| `unsupported-audio` | error | An audio type this kind of pack does not accept. |
| `invalid-image` | error | Not a PNG, or the wrong size. |
| `unsupported-source` | error | A `source` type this version does not know. |
| `unknown-field` | warning | Probably a typing mistake. |
| `newer-version` | warning | A later minor version: newer fields are ignored. |
| `file-name-case` | warning | Capital letters differ between the manifest and the file. |
| `unused-field` | warning | A field that has no effect there. |
| `short-ident` | warning | An ident under three seconds. |

Audio files are checked by extension only. `acrol build` is what decodes them.

## See also

- [JSON schema](station-pack-v1.schema.json), for completion and checks in an editor.
- [Example manifest](examples/synthetic-fm.station.json). `acrol example <folder>` writes it with matching audio and logos.
- [Versioning](VERSIONING.md).
