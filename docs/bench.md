# Bench findings

On the bench, by a script, on Meitou 0.58.0 (code-mod API 11), from 2026-12-29. The frame rates and the bugs under "Fixed after that play test" are from a play test, and the beta checks ran on Meitou 0.60.0.

## Worked
- **Right here:** `PopulationSystem.SpawnPlatoon` with home site 0 placed 5 squads (105 paladins) 1000 to 1255 units off (10 units = 1 m). All loaded within 5 s, walked over on an `AttackOrder` and knocked the player out.
- **Size:** 989 people spawned in one go, 18 to 26 ticks/s with another game running (30 is full speed). No exceptions.
- **Mid-fight save:** both sides' squads and `Platoon.ModTags` came back. They fought on after a new order.
- **Own factions:** 0 relation changes in two runs.
- **Raid squads:** all 41 squad types behind the raids fought without a base.
- **Clean up:** `DespawnPlatoon` took 14 bodies to 0.

## Traps
- `SpawnPlatoon` returns -1 when none of its tried spots is walkable. From reading the code, an identical retry tries the same spots, so change the ring. 300 to 450 was refused on rough ground, 500 to 900 worked.
- A squad template's own faction wins over the one passed to `SpawnPlatoon`. `DefectSquad(world, squadId, faction)` switches it once loaded. It can return false at first: try again each tick.
- Our factions carry `not real` = 1, which makes `FactionRelations` ignore events for them. Default relation -100, both `run away ratio` fields 0.
- `DespawnPlatoon` refuses squads still loading: try again.
- Clean up left about 40 loose items.
- Most losers are knocked out, not killed, and some get up again.
- Bystanders got hurt.
- With vanilla factions, Shek and Western Hive went from 0 to -0.76 and -1.45 with each other in about 30 s. Holy Nation went from 0 to -0.41 with the player in about 22 s.
- A mid-fight save loaded without the mod kept all 245 fighters.
- From reading the code only: loose items are capped (1024 by default) and the oldest dropped go first, so a huge fight could push out things the player dropped.
- Some templates depend on world state (Black Dragon Squad needs Dimak alive), so they may come up empty.

## Battlefield
| Place | x, z | Height range over 3456 units | Nearest town |
|---|---|---|---|
| Skinner's Crawl (pick) | -12096, 4608 | 80 | 10,611 units |
| The Rift (backup) | 38592, -11520 | 42 | 9,142 units |
| BoneYard | 1152, 47808 | 50 | 16,421 units, wanderers about |

## The mod itself (Meitou 0.58.0, on the bench, by a script)
| Check | Result |
|---|---|
| 40 Holy Nation raiders, walled base, gate shut | Gate open within about 15 s, they fought inside, the squad won |
| The same, gate locked | Gate broken after about 90 s of bashing, then all went in |
| 4 powered turrets with gunners | A gunner knocked raiders out while the gate was still locked |
| 200 cannibals against 10 in the open | 170 down and 8 dead when stopped |
| 1,000 paladins against 10 | 30 ticks/s, full speed, with no picture drawn |
| Saved halfway, loaded | The fight went on |
| Saved halfway, loaded without the mod | No errors, the squad was as it was. The raiders come back after some seconds, as people of the Holy Nation (looked at again on 0.60.0 and 0.62.0). Saved after Clean up: nobody left |
| Rematch, Clean up | No raider, body, dropped item or cut-off limb left |
| No base, too near a town | Refused, with the reason in the window |
| 30 paladins against 6 beak things, squad watching | Paladins won in 64 s, the squad was left alone |
| 500 paladins against 500 cannibals | 30 ticks/s, full speed, with no picture drawn |
| 1,000 against 1,000 | 23 to 30 ticks/s, with no picture drawn |
| Squad beside army 2 | The squad and army 2 fought the same enemy, on one side of the count |
| Army fight saved halfway, loaded | It went on to a winner. Without the mod: no errors, both armies turn into people of the Holy Nation |
| A raid on the squad after a watched fight | They attacked as before |
| Both battlefield starts | In the New Game menu. They begin at Skinner's Crawl, and the window opens after character creation (seen for Watch, with real clicks) |
| Wrath Of God against Mighty Canhead on the battlefield | Seta, Valtena and Canhead fought, and were back for the rematch, also after a load |
| The same raids in a normal game | No named leader came |
| A finished fight saved and loaded | The counts are right from the first moment |
| Gauntlet, ten veterans | Won rounds 1 to 4 in turn. Saved halfway through a round and loaded: it went on to a win and round 5 |
| Gauntlet, losing | The same raid came again. With everyone down the next round waits until someone stands |
| Gauntlet at a base | Round 1 won, round 2 up next |
| Restart halfway through a round | It still counted, and the win went to round 3 |
| End of the Gauntlet (by skipping) | The end screen shows the score and the time |
| Tinfist and 14 of his people against ten veterans | They won with one down. Saved halfway and loaded: the fight went on |
| Gauntlet with only bosses | 63 rounds, begins with Mani at Scout Post |
| Co-op server, two players | One calls a raid: 20 against 20, both see the same numbers. The other cleans up and starts the Gauntlet |
| Two players 9,400 units apart | The raid goes to the one who called it, and only their people count |
| The caller leaves in the middle | The fight goes on. The other player can clean up |
| Players still making their characters | No fight, and the window says why |
| Clans server | No fight (until 0.3.0) |

The new window, clicked through by a script on a drawn 1920 by 1080 screen: the board, the card, two armies, the lists, the Gauntlet's first round to its results and on to the next, and a raid on a base with a rematch and a clean-up. A joined co-op player at 1280 by 720: picks a poster, starts the fight, and both players see the same numbers.

What it took:
- Faces of game records (`UiNode.Portrait`) stay empty for joined players in Meitou 0.58 and 0.60: joining sets `host.Population` to null, and `RecordPortraitLooks` takes its looks from there. Meitou 0.61.0 fixed it (#4636). Our window drew crossed swords for joined players on every version until 0.4.0, which does that on older ones only. `PortraitOf`, for people in the world, works.
- Two armies leave everybody else alone: 5 wild bulls between them came to no harm, and 3 were knocked out with the old relations. Raiders that come for you leave only the animals alone.
- After a watched or joined fight the winners stay on the field. Their goals, such as ransacking a town, are held at 0 (`IGoalDesireFilter`), and one who goes for a player's character is sent back.
- Meitou lets squads that wander far off go by itself. A save made after the clean-up had none of them.
- On a mid-range PC at 1080p: 50 people, 146 fps on average, 122 in the slowest second, with the limit at 150.
- 21 of the 63 bosses name a body file, which fixes the face. The bench has none of those files, so its pictures of them are wrong. 40 have none and are rolled from the seed of each spawn.
- A window's drag strip has to be drawn first. Drawn last, it lies over the buttons and takes their clicks.
- Pass `SpawnPlatoon` the town nearest the fight as home. Squads drift to their home whenever they have nothing to do.
- An attack order on someone far off is dropped after a moment. So they march to about 300 units away first and attack from within 600.
- Only some eight of a squad work on a gate. The rest gave up and strolled off. So they gather outside the gate, eight try it, and the rest wait for a way in.
- Our armies have `fundamental type` 8 (bandit). Bandits also break gates that are shut but not locked.
- Walls alone are not a base to the game. It takes one other building.
- Turrets need power, or nobody mans them.
- A cut-off limb is a new item, so it has to be marked where it falls.
- What each army thinks of the player is set at the start of each fight: enemies, neutral when watching, allies when joining. Both armies are the mod's own, so no real relation changes.
- One hive patrol squad holds King, a unique gorilla. Uniques are now left out of the squad copies, or a raid could take the world's only one.
- The leaders are copies of their records with `unique` off, without talk or bounties.

## How hard a raid is
The Gauntlet goes by difficulty, not size. The rating is in `PickAFight/Danger.cs`: for every fighter, the damage it does with the game's own formulas (weapon or fists) and what it can take, then the numbers. Three constants were fitted to 220 fights between raids and between kinds of fighter.

| The rating says | It had the winner |
|---|---|
| Less than 1.5 times as hard | 45 of 72 |
| 1.5 to 2 times | 39 of 52 |
| 2 to 3 times | 51 of 55 |
| Over 3 times | 40 of 41 |
| All | 175 of 220 (size alone: 78) |

On fights kept out of the fitting it had 174 of 219. Most pairs were picked to be close.

- Martial arts: 4 unarmed Anti-Slavers (martial arts 80) beat 40 Paladins and 8 Elite Hunters, and lost to 80 Paladins, 12 Elite Hunters and 16 Hundred Guardians. The rating needed no extra for fists.
- Easiest: Bandit Demands (Dust Bandits, 10). Hardest: Jonin Assault (Anti-Slavers, 20).
- The three Elite Hunters come late (round 50 of 62) but lost to some raids before them.
- `pickafight order` and `pickafight rate` in the console give the numbers.

Bosses, rated with the same three constants: 23 of 32 right, 8 of 10 when rated twice as hard or more. Tinfist won all six of his. In order with the raids: Tinfist 123rd to 124th of 125, Emperor Tengu with his garrison last, Cat-Lon 98th, the Bugmaster 74th to 78th. The Bugmaster lives alone in the data. On the bench 47 to 63 spiders were within 3,000 units of his throne, so he brings 57, the wild squads of Arach.

## Frame rate, on a real PC
A mid-range PC, 1920 by 1080, Medium preset, limit of 150, Meitou 0.60. Emperor Tengu against Tinfist, watched at 1x, from the log lines:

| People | Average | Slowest second |
|---|---|---|
| 50 | 146 | 122 |
| 100 | 147 | 137 |
| 200 | 143 | 119 |
| 400 | 127 | 83 |
| 800 | 89 | 63 |
| 1,862 | 40 and 43 | 8 and 22 |

The second 1,862 run had damage numbers off, so they cost little. The 8 in the first was Alt held down, which names every limb on the ground. The 800 and 1,862 fights were stopped before the end. On the bench this mod's own work in a fight of 2,000 took about 7 ms each half second (`own work:` in the log).

## Fixed after that play test
- An army of small squads stopped at 400 squads, so Tinfist got 862 of 1,000. Now 1,000 come, in 461 squads.
- Five Hungry bandits between two armies: untouched to the end of the fight. Before, the armies attacked bystanders.
- Results come up by themselves, also when the small window was closed.
- The Meitou interface draws only one display font (`Kenshi_BigText`, always centered), so big text uses that one there.

## Beta checks
On the bench, by a script, on Meitou 0.60.0, 2026-12-31.
- **Everybody called:** all 63 bosses and all 62 raids, three times each, and every ninth of the 452 kinds of fighter. All came in full and cleaned up, no errors.
- **Bosses at a base:** King Gorillo, Tinfist and Emperor Tengu with 73 people broke in and won.
- **Rough ground:** fights at five spots away from the battlefield. On a mountaintop it says there is no way to you. Next to two towns it refused to start.
- **Save and load:** the same fight goes on and ends. Without the mod, the squad is fine and no army is left.
- **Co-op:** three players, a save in the middle of a fight, the server stopped and started again. The fight went on to its end, all three saw the same and one of them cleaned up.
- **Button mashing:** 74 random presses, then a clean field and a new fight.
- **Gauntlet:** 21 bosses and 29 raids won with a maxed squad, none lost. Not run to the last round.
- **A long fight:** Emperor Tengu against Phoenix, 150 each, took 8 minutes. The last few paladins keep getting up again.

Found and fixed:
- Great White Gorillo at Mourn came up short in 24 of 40 calls. A squad can roll nobody. `SpawnPlatoon` rolls from the next platoon id, and a refusal doesn't use that id up, so the same squad rolls nobody again. Now `NextId()` is called after a refusal: 40 of 40 in full.
- Run far enough and you counted as down, and the army won. Now it says "You got away".
- An army that couldn't get to you was taken off the land by the game, and the fight never ended. Now it ends after a minute.
- In the Gauntlet winners chase, and after 23 rounds the squad stood in the hills 6,500 units away. An army landed on ground with no way down, and the fight never ended. Now each squad needs a route to you (`Walkability.FindPath`), or it lands somewhere else. With no route from 40 spots nothing starts. Three minutes without a blow end a fight. Placing 2,000 people still takes under 0.1 s.
- Gorillos and spiders had badly framed portraits in the results. They get the ones from their posters.

## Long saves and The Wasteland Remembers
On the bench, by a script, Meitou 0.60.0, 2026-12-31.
- **630 deaths:** all 63 bosses called in with 10 people each and everyone killed, in three games. The game's list of real leaders was the same before and after, and no relation moved but the two armies' own. Nothing of the armies was left.
- **The Wasteland Remembers (Workshop copy) with 0.2.0:** killing Phoenix's double gave Narko, Tengu's gave Emperor-Killer. A beaten double (High Inquisitor Seta) became a rival, which that mod keeps in the save.
- **With 0.2.1:** none of it, same fights. The doubles have their own name in the data, " (double)", as that mod goes by the name of the record. On the field they go by the leader's name. Everyone in the armies is named to its public `LeaveAlone`.
- Kills in these fights still count toward its other numbers, such as all kills.

## 2,000 on a side
Tengu against Tinfist, 2,000 each: all 4,000 came, in 1,125 squads. Without graphics the bench ran at 13 ticks a second, under half of normal speed. Clean up took a second.

## Is the order right at the top?
At their own sizes, watched. The Armour King (6 people, 123rd of 125):
| Against | Result |
|---|---|
| Emperor Tengu, 73 | won, nobody down |
| Holy Lord Phoenix, 88 | won twice |
| Arc, 82 | won |
| General Hat-12, 16 | won |
| Tinfist, 15 | lost twice |
| Esata, 35 | lost |
| King Gorillo, 6 | lost |

King Gorillo (115th) lost to Tinfist, Mukai and Esata.

## This repo's build
Built against the pinned engine, on the bench, by a script, Meitou 0.60.0, 2026-12-31. The code is 0.2.1 with private fields renamed.
- A joined fight and its rematch, a fight saved halfway and loaded, and three-player co-op with a server restart: as before.
- A fight saved halfway in the first 0.2.1 build goes on in this one.
- With The Wasteland Remembers: no titles, no rivals.
- `tools/refcheck.sh`: nothing missing on 0.58.0 and 0.60.0.

## 0.2.2: looted gear goes back
On the bench, by a script, Meitou 0.60.0, 2026-12-31. A script put a boss army's marked gear everywhere it can go, with the squad's own things beside it, then pressed Clean up.
- **Gone:** a worn weapon and armour, a worn backpack, things in bags, on the mouse, on the ground, in a town chest, in four storage buildings, with a passer-by, and on two dead squad members.
- **Kept:** the squad's own trousers, backpack and food, also the food inside the looted backpack and the storage building. A fitted robotic arm stays. A hat that an army fighter had stolen lies on the ground (0.2.1 took it away with the thief).
- **Nothing else touched:** of 431 to 447 things in the world without the mark, none were gone after the clean-up (three runs).
- **The same** after a save and load, and with Rematch. A fight saved halfway in the first 0.2.1 build goes on and cleans up.
- `tools/refcheck.sh`: nothing missing on 0.58.0 and 0.60.0.
- A joined fight and its rematch, and three-player co-op with a server restart: as before.

## 0.3.0: clans servers
On the bench, by a script, Meitou 0.60.0, 2026-12-31. A server with `--player-mode clans` and three players, a clan each, on one machine.
- **Off:** nobody can start anything. Turned off during a fight, the fight is cleaned up.
- **Own base only (how it starts out):** a raid on a squad is refused, also with no base yet. A raid on the caller's base comes with 200 people at most (asked for 500).
- **Everything:** raids on a squad and two armies, cut down to the owner's limit (60 of 500). Refused beside another clan's base.
- **Only the caller's clan is attacked.** Two other squads stood beside a fight of 60: every blow went between the army and the caller's clan. Two armies fought each other with three clans near and hit none of them.
- Another clan sees whose fight it is. It can't clean it up or start its own.
- Each clan's Gauntlet is its own. A fight saved halfway goes on after a server restart, still against the same clan only.
- A clan that left during its fight: cleaned up after 189 seconds, and the next clan could start.
- The setting changed by an admin in the game's settings while the server ran: everyone had it at once.
- `tools/refcheck.sh`: nothing missing on 0.58.0 and 0.60.0.
- In the Faithful interface the game's own panel of your base covered the FIGHT button while you look at your base, in every version before. It stands beside that panel now, and goes back to its place when the panel closes (1280x720 and 1920x1080, interface scale 100%).
- Three-player co-op with a server restart: as before.

## 0.3.1: What's new, and more on clans servers
On the bench, by a script, Meitou 0.60.0, 2026-12-31.
- **The What's new window** opened under ours, which opens by itself on the battlefield, so nobody would have seen it. Ours waits now until it is closed. It opens once, in single player and for a player on a clans server, stays away after a load, and comes back for someone who last saw 0.3.0.
- **Beaten people kept a fight going.** A raid of 60 on ten people who still lay there from the fight before took 260 seconds: they came round about 190 times, mostly for less than half a second, and each time the five seconds nobody stands began again. Coming round only holds that count now, until someone keeps their feet for five seconds. The same raid called right after a loss: 32 seconds on a server, 9 to 24 seconds for five in a row in single player.
- **Five players, four clans, two of them in one clan.** A fight and the Gauntlet belong to both, whoever calls it. Either can clean up. Someone thrown out in the middle of a fight sees it as another clan's.
- **Joined by invitation, with their people:** 20 people of two players on one side.
- **An ally** was not attacked, and neither were the neutral clans. An outsider can attack the army and help. It hits back at them, and they don't become its enemy.
- **Clean-up:** one member leaves and one stays, so the fight stays, until five minutes after it ended (302 seconds). A clan that is gone because its only player joined another: cleaned up after 180 seconds.
- `tools/refcheck.sh`: nothing missing on 0.58.0 and 0.60.0.

## Meitou 0.62.0
On the bench, by a script, 2027-01-01, with the 0.3.1 beta from GitHub. Meitou 0.61.0 and 0.62.0 changed how groups fight, how raids treat gates and how groups travel.
- A raid on a walled base: through a shut gate (over after 46 seconds) and through a locked one (87 seconds).
- Four rematches in a row after a loss, 500 against 500, a fight saved halfway and loaded, random presses for over a minute.
- After that load everybody counts as standing until their squads are there, about six seconds.
- The clans server set for own base only, and three-player co-op, both with a server restart.
- `tools/refcheck.sh`: nothing missing on 0.58.0, 0.61.0 and 0.62.0.

- **Looted gear goes back,** every case of 0.2.2 again: everywhere gear can go, at a base with four storage buildings, beside a town with dead squad members, with Rematch, after a save and load. Also between two Gauntlet rounds, which was new. All of theirs gone, all of the squad's own things kept, nothing else in the world touched.

## 0.4.0: saved fights
On the bench, by a script, Meitou 0.62.0, 2027-01-02.
- **Saved fights,** clicked through on a drawn screen: saved from the card, from two armies and from the list, started with one click, changed and saved again, removed after asking. They were there in a new game. One of a mod that is off can only be removed, 2,000 people ask twice, and one against a base can't start without a base.
- **An army that never came.** The game only brings people in near a camera or within about 340 units of your own people. With the camera left behind, 6,800 units from the squad, every army stayed out, the fight ended after a minute with "They lost your trail", and the Gauntlet counted a loss. Now it says "They never got here" and where to look, and the round doesn't count. Looking back while they wait brings them in.
- **The Gauntlet, first round to last,** all 125 in one game, 37 minutes at up to 5x speed: none skipped, no errors, nothing left behind at the end. Eight of ten veterans had every stat at 100 and were healed before each round, so this says the rounds work and nothing about how hard they are.
- **A standoff, not explained.** From the middle of round 98 (Retribution Of God) to the start of the second try at round 99 (High Inquisitor Seta), about 7 minutes of game time, both sides kept starting attacks and nobody landed a hit. Then it cleared by itself on the same spot. The three minute rule ended both rounds: 98 counted as a win with 24 of 30 still up, 99 as a loss with nobody hurt. The same two armies on the same spots in new games fought normally, 13 times out of 13.
- **A joined player on a clans server** sees the faces on the board, and their saved fight is kept on their own PC and starts on the server.
## Not tested
- A clans server over the internet, or with more than five players. An outsider who attacks an army that came for a base
- Co-op over the internet, a game hosted from the title screen, more than three players
- The Gauntlet with an ordinary squad all the way. The order comes from raids fighting each other, not a player's squad
- A watched fight that spills over the squad: only seen with the squad 700 units to the side
- Real raids through `RequestCampaign`
- A base with several gates, a base on a hill, walls with no gate
- Bounties near towns (none seen away from them)
- The real named leaders (the battlefield has doubles)
- How long the battlefield squad's food lasts
- `--battle-map -12096,4608`
- A Raid Commander raid followed to its very end beside one of ours
