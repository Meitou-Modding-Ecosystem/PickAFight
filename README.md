# Pick a Fight

A [Meitou](https://github.com/VlcekM/MeitouClient) mod for Kenshi. Call a raid on your base or your squad, or set two armies on each other, when and where you want it.

Get it on the [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3866984889).

**Beta.** One person has play tested it, alone, up to 1,862 people in one fight. The rest is from the bench, by a script.

## What works now
- **Raid my base** and **Raid my squad:** pick one of 62 raids, a boss or one of 452 kinds of fighter, up to 2,000 people, and the side they come from. The list is read from your own game when it loads, other mods included.
- **Two armies:** pick both sides, up to 2,000 people each. Over 1,000 on a side it warns you and asks twice. Watch from beside the field, or fight beside either one.
- **Battlefield:** two game starts at Skinner's Crawl, apart from your real saves. *Battlefield: Watch* is you alone, *Battlefield: Join In* is ten veterans. Raids bring their named leaders there, as doubles that come back for every fight.
- **Bosses:** 63 of them, each with the people who guard them at home: Tinfist and his Anti-Slavers, the Bugmaster and his spiders, Cat-Lon and 120 Stormthralls. They come as doubles, so the real ones stay alive at home.
- **Saved fights:** press Save beside the FIGHT button or in the results, and start that fight again with one click under Saved. They are kept with your settings on your own PC, up to 24, so they are there in every save and on every server.
- **Gauntlet:** every raid and every boss in turn, or only one of the two, easiest first, against your squad or your base. You start each round yourself. Lose, and the same fight comes again. Fights are rated from your own game's data: skills, weapons or martial arts, armor, health and numbers.
- They break shut and locked gates. Your turrets shoot them.
- Results: standing, down, dead, the winner and the top fighters. Then Rematch or Clean up. Both take back what you looted from the armies.
- Real relations don't change: they fight for an army of the mod's own.
- With The Wasteland Remembers: a boss's double gives no title, and nobody in the armies becomes a rival.
- Outrun them and the fight ends with "You got away". If they can't get to you, it ends with "They lost your trail". People only arrive where you are looking, so an army you call and leave behind "never got here", and that doesn't count in the Gauntlet. If nobody can walk to you where you stand, it says so and starts nothing.
- A fight can be saved and loaded halfway, also on a server.
- **Co-op:** on a Meitou co-op server any player can call a fight, and everyone fights it as one side and sees the same results. Everyone needs the same version of the mod.
- **Clans servers:** a clan can call a raid on its own base. The army is after that clan only and leaves the others alone. One fight at a time on the whole server, and each clan has its own Gauntlet. The server's owner decides what is allowed, see below.

Open it with the FIGHT button (under WIKI in the Meitou interface, above the build button in the Faithful one, or beside the panel of your base while that shows) or Ctrl+F.

- **Bosses** are a board of wanted posters. Pick one and the fight card opens: you against them, who shows up, and the boss's stats.
- **Raids and fighters** are lists, with the same details beside them.
- **One to five swords** say how hard a fight is among all the raids and bosses. They don't look at your squad.
- **While you fight** the window is a small scoreboard. "Who does what" opens the big one.

**For the owner of a clans server:** two settings under Settings, Mods, PickAFight. The host or an admin changes them in game, also while the server runs. They change nothing in single player or co-op.

| Setting | Choices | At first |
|---|---|---|
| Fights on a clans server | *Off*, *Own base only*, or *Everything* (also raids on a squad, and two armies) | Own base only |
| Most fighters on a side on a clans server | 10 to 2,000 | 200 |

On a dedicated server they are in `meitou.user.json` in its data folder: `"modSettings": { "PickAFight": { "ClansFights": "Everything", "ClansMost": "300" } }`.

After each fight `log.txt` gets a line that starts with `PickAFight: fps:`, with the number of people, the average frame rate, the slowest second and the frame rate before the fight. It doesn't count the time the game is paused.

The faces, the paintings and the fonts are the game's own, read from your install. Some bosses have one fixed face (Phoenix, Tengu, Esata). The game rolls the rest when they are made, so their poster can differ from the one who shows up. During the fight and in the results you see the real ones.

If you join somebody's server on Meitou 0.60 or older, the board shows crossed swords where the faces go, because that Meitou can't draw them for joined players. The host and single player see them all, and in a fight you see the faces of whoever is there.

## Build
`dotnet build` in the repo's folder, after `git submodule update --init --recursive`. To build it, put it in the game and start: [docs/play.md](docs/play.md).

## Docs
- [Design](docs/design.md): the modes, co-op and save safety
- [Bench findings](docs/bench.md): what was tried, what worked, what wasn't tested
- [Raids](docs/raids.md): the vanilla raids
- [Gauntlet order](docs/gauntlet.md): all 125 fights, easiest first
- [Publishing](docs/steam-workshop.md) and the [Workshop page's text](docs/workshop/description.txt)
- [Agent rules](CLAUDE.md) for the engine pin, versions, CI and releases

## Numbers

The mod claims no task types or dialogue codes.

## Layout

- `engine/`: MeitouClient as a git submodule, pinned to the engine commit the mod builds against. `git pull` does not move it: after
  every pull run `powershell -ExecutionPolicy Bypass -File tools\Update-Local.ps1 -Clean -Build`
  ([keep clones current](docs/local-development.md#keep-clones-current)).
- `PickAFight/`: the mod's project and `meitou.json`. `PickAFight.Tests/`: its tests (no game install needed).
- `meitou.lock.json`: the framework releases the mods build against
  ([framework lock](https://github.com/TheIvoryDisaster/GutenStructure/blob/beta/docs/framework-lock.md)); the Framework update workflow moves it
  to new releases and merges when CI passes ([framework update](https://github.com/TheIvoryDisaster/GutenStructure/blob/beta/docs/framework-update.md)).
- `Play/`: one-click build, deploy and run.
- `tools/`: `Update-Local.ps1`, the local pull and engine-pin check ([keep clones current](docs/local-development.md#keep-clones-current));
  `Install-KenshiCommands.ps1`, the shared PowerShell commands ([kenshi commands](docs/local-development.md#kenshi-commands));
  `Switch-Engine.ps1` and `Use-ForkEngine.ps1`, local engine switching ([play every mod on the fork](docs/local-development.md#play-every-mod-on-the-fork));
  `refcheck.sh` and `RefCheck/`, the engine-reference check ([docs/refcheck.md](docs/refcheck.md)); `StructureImport/`, the model import ([docs/structures.md](docs/structures.md)); `model-info.py` and `prepare-model.py`,
  model checks and texture shrinking ([docs/model-prep.md](docs/model-prep.md)).
- `Directory.Build.props` imports the engine's, so mods build with the game's settings (warnings are errors).
- `Directory.Build.rsp` stamps the engine references as the oldest Meitou release the mods support, equal to each `gameVersion` floor: the
  game refuses a mod referencing a newer engine stamp, and the submodule builds `1.0.0.0`
  ([versioning](https://github.com/TheIvoryDisaster/GutenStructure/blob/beta/docs/versioning.md)). The Meitou compatibility workflow checks the
  mods daily against new Meitou releases ([meitou compat](https://github.com/TheIvoryDisaster/GutenStructure/blob/beta/docs/meitou-compat.md)).

## Branches

PRs into `beta`; CI (build and tests) must pass. `beta` is promoted to `main` once tested in play, and production goes through a PR to
`release`. Each merge into `release` tags it `<slug>-v<version>` and publishes the mod's zip (`.github/workflows/release.yml`) unless that
tag exists; `tools\Tag-Release.ps1` is the manual fallback.

- A new repo gets only `beta` from the template; its first push runs `.github/workflows/branches.yml`, which creates `main` and `release`
  from `beta` (without publishing anything). Run it by hand (Actions > Permanent branches) if a branch is ever missing.
- New-repository branch protections and permanent beta/main/release reviews: [docs/branch-policy.md](docs/branch-policy.md). Templates copy source; GutenStructure applies settings through reconciliation.

## Credits
The raid idea (call any raid on yourself, and one character against every raid) is AdNoctem's. Made largely with Claude Code.

GPL-3.0-or-later, see [LICENSE](LICENSE).
