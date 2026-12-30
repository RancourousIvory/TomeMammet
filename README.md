# Tome Mammet

> [!NOTE]
> **AI disclosure:** This plugin was created with the use of AI (Anthropic's Claude).

A Dalamud plugin that plans what to buy with **Allagan Tomestones of Poetics** so every job you're leveling has gear at levels 50, 60, 70, 80, 90 (and 100 when Poetics sells it).

- **Read from the game data, no item lists to keep up to date.**
  - Which tomestone is Poetics comes from `TomestonesItem`.
  - The shops are tomestone `SpecialShop`s that an NPC actually opens.
  - The vendors and their map positions come from `ENpcBase`, `Level` and the zone layout files.
  - Each item's equip level, item level, slot and jobs come from `Item` and `ClassJobCategory`.
- **Planned per role group, not per job:**
  - Armor: Fending, Maiming, Striking, Scouting, Aiming, Casting, Healing.
  - Accessories: Fending, Slaying, Aiming, Casting, Healing.
  - Weapons are per job, behind a toggle that is off by default.
  - Earrings are left out by default: Halone's Earring (level 1, every job, scales with your level, +30% EXP up to 100) fills that slot. A toggle plans them anyway, and the settings tell you if the earring wasn't found in your gear.
- **Anything you own that is as good counts:** same slot, a job that can wear it, matching main stat, an equip level the job can wear in that band, and item level ≥ the band's Poetics floor.
  - A level 96 job already in level 95 dungeon gear isn't told to buy level 90 pieces.
  - Read from: equipped, armoury chest, bags, saddlebags, and retainers (through Allagan Tools, or as last seen open).
  - Glamour dresser and armoire don't count.
- **Buy queue:** 90 → 80 → 70 → 60/50, most job-levels of use per Poetic first. A setting buys what your jobs can wear soonest first instead. Shows cost per level, a "buy next with what you have" line against the 2,000 cap, and the armoury chest space the queue needs.
- **50/60 pieces that a raid drop matches** are flagged "farm raid instead?".

## Use

- `/tomemammet` opens the window. It has four tabs:
  - Checklist: by level, then group.
  - Buy queue.
  - Jobs & settings: tick the jobs you're leveling.
  - Check gear.
- `/tomemammet recommend PLD 90` prints what the game's Recommend Gear should pick for that job at that level once the queue is bought.

## Language support

English game clients only, for now. Want another language? [Open an issue](https://github.com/RancourousIvory/TomeMammet/issues/new) and say which one you play in.

## Install

Tome Mammet isn't in the official Dalamud plugin list. Add the Mammet plugins' custom repository instead. One URL covers all of them:

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this URL into an empty row, click **+**, tick **Enabled**, and **Save**:
   ```
   https://raw.githubusercontent.com/RancourousIvory/MammetPlugins/main/repo.json
   ```
3. Type `/xlplugins`, search for **Tome Mammet** and install it. Updates arrive through the plugin installer like any other plugin.

Custom repositories aren't reviewed by the Dalamud team. Only add repositories you trust.

## Building from source

1. Build, from the repository root: `dotnet build -c Release TomeMammet/TomeMammet.csproj` (needs the .NET 10 SDK and XIVLauncher installed).
2. In game: `/xlsettings` → **Experimental** → **Dev Plugin Locations** → add
   the full path to `TomeMammet\bin\Release\TomeMammet.dll` in your clone → Save.
3. `/xlplugins` → **Dev Tools** → **Installed Dev Plugins** → enable **Tome Mammet**.

After a rebuild, disable and re-enable the plugin (or turn on auto-reload in the dev plugin list).

## Releasing

First add a `## <version>` section to [CHANGELOG.md](CHANGELOG.md) saying what changed for players. They see it in Dalamud's plugin installer, and a release without one fails.

Push a version tag such as `v0.1.0.0`. The Release workflow builds the plugin with that version, attaches `latest.zip` to a GitHub release, and updates `repo.json` on `main`. [MammetPlugins](https://github.com/RancourousIvory/MammetPlugins), the repository players install from, picks that up within the hour.

## Tests

```
dotnet build -c Release TomeMammet/TomeMammet.csproj     # dev DLL: TomeMammet/bin/Release/TomeMammet.dll
dotnet run -c Release --project tests/TomeHarness         # tests on tests/snapshot/gear.json
dotnet run -c Release --project tests/TomeHarness -- live # same tests against the installed game
python tests/spotcheck/spotcheck.py > tests/spotcheck/results.md   # compare with Garland Tools
```

See [VERIFY.md](VERIFY.md) for the test and spot-check results.

## License

Tome Mammet is licensed under the [GNU Affero General Public License v3.0](LICENSE).
