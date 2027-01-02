# Design

What each mode does and why. What was tested is in [bench.md](bench.md).

## In every mode
- A window: side A, side B (custom army or vanilla raid), numbers, Fight.
- Both armies move to the mod's own two factions, so the fight doesn't change real relations.
- Each fighter goes for the nearest enemy still standing and picks a new one when that one drops.
- A side loses when nobody on it has stood for five seconds. Coming round holds that count, and five seconds on their feet starts it again. Down and dead are counted separately.
- Results: winner, down, dead, top killers (knockdowns count too), Rematch, Clean up.

## Modes
1. **Raid my base (built).** The player has a base, picks a raid, and it shows up when and where they want. From AdNoctem's request: "how many turrets do you need to defeat every raid".
2. **Battlefield (built).** Two game starts at Skinner's Crawl, so a real save is never touched: alone to watch, or with ten veterans to join in. Named leaders come with their raids, as doubles with no bounty, so a death counts for nothing.
3. **Right here (built).** In the current game, away from towns. One army comes for the player, or two fight nearby, and the player watches or joins army 2. Injuries and deaths are real. Raids leave their named leaders at home here.
4. **Gauntlet (built).** Every raid and boss in turn (or only one of the two) against the player's squad or base, easiest first. The player starts each round. Losing keeps the round, and a raid can be skipped. Progress is kept in the save.
5. **Bosses (built).** Read from the game's towns: every place where a unique fighter with skill 40 or more lives, with the guards who live there. Shops, bars and civilians stay out. Always doubles, in a normal game too.
6. **Co-op (built).** See below.
7. **Saved fights (built).** Up to 24, kept as text in a hidden setting (`SavedFights.cs`), so they belong to the player and not to a save or a server. Armies go by record id: one whose mod is off stays in the list and can only be removed. A saved fight goes through the same checks as a new one.
8. **Later:** betting.

### Two ways to send a raid at a base
| | Placed raid (default) | Real raid (option) |
|---|---|---|
| How | Our spawning and our factions | `PopulationSystem.RequestCampaign` |
| Arrives | Right away, where the player chooses | Marches from the faction's nearest town |
| Size | Set by us, the same squads every run | At least the campaign's number, varies |
| Can fail | Bad ground | Too few men, a dead leader, world state |
| Named leaders | Left out | The real ones, deaths are permanent |
| Relations | Untouched | Change as normal |

The placed raid is built. The real raid isn't, and its column comes from reading Meitou 0.58.0's code, not from a run.

## Co-op
Built with Meitou 0.58.0's own hooks for mods (`RegisterCommand`, `RegisterSnapshotExtra`).
- All players are one side. Everyone near the fight counts, and everyone sees the same window.
- Every button is a command to the server. A single player game goes the same way.
- Any player can start, stop, skip or clean up. There is no vote.
- The fight comes to the player who asked: to whoever they have selected, else to their side's nearest to their camera. The window says who called it.
- Everyone needs the same version of the mod. The server refuses the rest.
- Raids don't grow with the number of players. The + button does that for a single fight, not for the Gauntlet.

## Clans servers
Every player leads a faction of their own there, so a fight belongs to the clan of whoever called it.
- The server's owner decides with two server-wide settings (`Settings.cs`): off, own base only, or everything, and the most fighters on a side. Own base only and 200 until then. The world checks both for every command, not just the window.
- The army is that clan's enemy and neutral to every other clan. The game makes a new clan everybody's enemy, so this is looked at again every half second during a fight.
- Only that clan's people count, and only its members can stop, rematch or clean up. The others see whose fight it is.
- One fight at a time on the whole server. It is cleaned up by itself once its clan has been away for three minutes, five minutes after it ended, or when the owner turns fights off.
- Each clan has its own Gauntlet. They are all kept in the save, by the clan's id.
- With everything allowed, a fight still doesn't start within 3,000 units of another clan's base.
- Allied clans don't count on your side, and the army leaves them alone. Anybody can still attack the army, and it hits back.
- A player who is taken into a clan is part of its fight and its Gauntlet from then on. One who is thrown out isn't.

## Save safety
| Risk | What the mod does |
|---|---|
| Relations | Own factions |
| Bounties, bystanders | Refuse to start near towns, except the player's own base |
| Bodies and dropped loot | Clean up removes both, and takes looted gear back from people, bags, storage and the ground. Rematch and the next Gauntlet round do too. Your own things in a looted backpack stay. Sold gear, eaten food and a fitted robotic limb are not taken back. What the army stole is laid on the ground |
| Saving mid-fight | Save the fight's state and give the orders again after a load |
| Mod removed mid-fight | Clean up first, with a clear warning |
| Named leaders | Doubles only, never the real ones |
