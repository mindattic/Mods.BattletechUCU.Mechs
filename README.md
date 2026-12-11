# Mods.BattletechUCU.Mechs

The code of **BattleMechs** for BATTLETECH UCU, and **MechImport**, the tool that fills it.

MechImport reads the Mech packs you downloaded (RogueTech, BTA 3062, BEX, Hyades Rim, JK_Variants, ...). It converts every two-legged Mech to one standard that runs on the plain game, marks each Inner Sphere or Clan, and writes them into the BattleMechs mod in your game. They then turn up as random enemies, in salvage and in stores, like the game's own Mechs.

Nothing from the packs is in this repo, in the mod zips or anywhere online. The import happens on your PC, from your downloads.

## Use
1. Download the packs, one folder each, into `D:\Games\BattletechMechSources` (any folder works with `--sources`).
   - RogueTech, JK_Variants and the Community Asset Bundle (the Mech models) are on GitHub (BattletechModders).
   - BTA, BEX and Hyades Rim come from their own sites and Nexus.
   - For the year each Mech was first built: MegaMek's open unit data, as `MegaMek-data` (`git clone --depth 1 --filter=blob:none --sparse https://github.com/MegaMek/mm-data.git MegaMek-data`, then `git sparse-checkout set data/mekfiles/meks` inside it). Optional: without it Mechs get no year.
2. Install BattleMechs (its `build.ps1`). The import removes the old ISMechs and ClanMechs folders.
3. Run `dotnet run --project tools\MechImport` (options: `--sources DIR --game DIR --packs A,B --no-bundles --dry-run`).
4. Read the report: `import-report.txt` beside the downloads, and `imported\report.txt` in BattleMechs.

Run it again after updating a pack: it replaces what it wrote before. Co-op players must run the same import from the same downloads, so every game has the same Mechs.

## The standard (src/Import/MechConverter.cs, ItemMap.cs)
- **Models:** a Mech is kept only when its model is in the plain game or in a Community Asset Bundle folder you downloaded. The CAB license allows its folders only whole and unchanged, so they are linked into the game's Mods folder as they are; nothing is taken out of them.
- **Items:**
  - Every weapon becomes the closest plain-game weapon of its family and size (ER PPC to ER PPC, Streak SRM6 to SRM6, UAC/20 to AC/20).
  - Engines, gyros, cockpits, armor and structure types and quirks are part of the plain game's chassis, so they are left out.
  - Support gear with no counterpart (AMS, TAG, NARC, artillery, melee weapons) is left out and listed in the report.
  - Ammo is rebuilt from the weapons.
- **Speed:** from the engine rating (rating / tonnage = walk), else from the pack's movement def.
- **Weight:** structure and engine weigh what the plain game's closest chassis does. If a variant doesn't fit, the chassis gives up some of that weight, down to 10% of its tonnage. After that, heat sinks go first, then armor evenly.
- **Hardpoints:** fixed mounts from what every variant of the chassis carries; OmniMech slots become the mounts their stock loadouts use.
- **Tags:** only those the plain game's lances and stores know, plus the weight class, `bucu_clan` / `bucu_innersphere` and `bucu_pack_<pack>`. A Mech its author blacklisted stays blacklisted.
- **Stores, always in addition, never instead:** each planet's own market sells one imported Inner Sphere Mech and two imported Mechs' parts on top of its usual stock; each black market one Clan Mech and one Clan Mech's parts on top of its usual stock. Their weapons are plain-game weapons, and every shop that sells a weapon sells its ammo (Shared's ShopAmmo).
- **Left out, with the reason in the report:** squads, quads, vehicles, battle armor and LAMs (they need CustomUnits); Mechs whose model isn't installed; Mechs that already exist in the plain game.

## Layout
- `src/Import` is the import, plain .NET, also unit-tested: Json, Sources (packs and bundles), GameCatalog, ItemMap, MechConverter, Importer, Credits.
- `src/Runtime` is compiled into BattleMechs (`build/Mechs.targets`). It logs what was imported and puts the credits in NEWS.
- `tools/MechImport` is the command-line tool. `tests/` holds the unit tests (`dotnet test tests`).

## The tell
Every imported Mech says it is one: its name ends in " (IS)" or " (Clan)" wherever the game shows a Mech name (Mech Bay, stores, salvage, lance screen, combat), and its description starts with its era stamp, the BattleTech era and the year it was first built (MegaMek data; a variant MegaMek doesn't list gets its chassis' first year), and its pack: "Unofficial (BattleMechs, Clan Invasion, 3050): imported from RogueTech." With no known year it is a marked best guess from the era of its model collection, "(Star League, ~2750)", or "(Jihad, ~3070)" when the collection has no era. Eras (BattleTech's official ones): Age of War, Star League (2571), Early Succession Wars (2781), Late Succession Wars (2901), Clan Invasion (3050), Civil War (3062), Jihad (3068), Early Republic (3081), Late Republic (3101), Dark Age (3131), ilClan (3151). An odd Mech is a pack's Mech, never a mystery.
