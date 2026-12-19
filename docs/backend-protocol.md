# How a program talks to a game backend

A backend is the program that puts stations into a game, or into several closely related ones, such as `acrol-gta5`. With `--json` it prints JSON for programs instead of text for people. The ACROL app uses this; any other program may too. This is protocol **1**.

Backends written in .NET get all of this from the library `Acrol.Backends`. One in another language only has to print the same.

- A backend is named `acrol-<game>` and sits next to the program that uses it.
- Output is one JSON object per line, in ASCII. Ignore fields and message types you do not know.
- Every command takes `--stations <folder>`: where the `.radiopack` files are, when not in the usual place. It also takes the options that the checks below name.
- Never read the text output: its wording changes freely.
- Exit code: 0 done, 1 not done, 2 wrong usage.

## `games --json`

Changes nothing. Prints one object with `protocol` (1) and `games`: every game this backend can handle, the most usual one first. Each has an `id`, a `name` to show, and a `folder`, which is null when the game was not found on this computer.

All other commands take `--edition <id>` to say which of these games is meant.

## `status --json`

Changes nothing. Prints one object:

| Field | Meaning |
|---|---|
| `protocol` | 1 |
| `gameName` | Name to show |
| `warning` | Text that must always be visible to the player |
| `gameFolder` | Null when the game was not found |
| `stationsFolder` | Where the `.radiopack` files belong |
| `installed` | Whether ACROL is in the game |
| `needsSync` | Whether `sync` has something to do |
| `stations` | Each with `id`, `name`, `state`, `place` on the wheel (or null) and `file` (or null) |
| `brokenPacks` | Packs that cannot be used: `file` and `message`. `sync` refuses to run while there are any |
| `checks` | What the game needs, see below |
| `problems` | What is wrong with the installation: `code`, `message`, and `syncOption`: the option with which `sync` solves it, or null when plain `sync` does |

`state` is `current`, `changed`, `new`, `removed` (its pack is gone; `sync` takes it out of the game) or `unknown` (installed by a version that did not record enough).

A check has:

| Field | Meaning |
|---|---|
| `code`, `title`, `message` | For the program, and to show. The message is one short sentence: what the thing is for, or what was found |
| `detail` | Null, or how to do it, in as many sentences as it takes. The app shows it folded, and unfolds it while the check is not met. Backends of before 0.5 send none |
| `ok` | True, false, or null when only the player can tell |
| `blocksSync` | Whether `sync` cannot work without it. The others matter only for playing |
| `choose` | Null, or something the player can point to: `label`, the `option` to pass it with from then on, the `file` name to look for (null for a folder), and `shared`: whether the choice holds for all games of this backend |
| `links` | Pages that help: `text` and `url` |

## `sync --json` and `uninstall --json`

Print a series of messages. `type` tells them apart:

| `type` | Other fields |
|---|---|
| `log` | `text`: for a log, not for decisions |
| `progress` | `done` and `total` steps, and `text`: what is happening now |
| `question` | `question` (`install` or `remove`), `changes` (each with `path` and `text`) and `warnings` (texts). The backend now waits: write `yes` and a line end to go ahead. Anything else, or the end of input, means no. Show the changes to the player and let them decide. `permission` is null, or a list of arguments, see below |
| `result` | `done`: false when the answer was no |
| `error` | `code` and `message`. Always the last message |

`permission` is there when Windows keeps the player's account from writing in the game's `mods` folder. Tell the player that Windows will ask. When they agree to the changes, start the same backend as administrator (the `runas` verb) with exactly these arguments, wait until it ends, and then write `yes`. If Windows does not allow it, write `no`. This gives the account the right to write in that folder, so it is asked only once for each game. The program itself, and the backend that does the work, never need to run as administrator.

Nothing in the game is changed before the answer. Afterwards, do not stop the backend until it ends.

Error codes: `game-not-found`, `game-running`, `tool-missing`, `outdated-copy`, `no-stations`, `broken-packs`, `disk-full`, `access-denied`, `file-error`, and `failed` for everything else.
