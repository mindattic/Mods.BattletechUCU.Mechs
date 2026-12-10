# Mods.BattletechUCU.Mechs

Shared code of Mods.BattletechUCU.ISMechs and .ClanMechs (compiled into each through `build/Mechs.targets`, like Shared's `build/Mod.targets`), and MechImport. Read README.md and Mods.BattletechUCU.Shared's CLAUDE.md (naming, versions, build, deploy, NEWS).

- Owner's goal (2026-12-10): every Mech from the big packs (RogueTech, BEX, BTA, Hyades Rim, ...) standardized so new Mechs integrate one way; IS and Clan in two mods sharing this code; they "just work" and are found like any other Mech (enemies, salvage, stores).
- Hard rule (owner chose the local import, 2026-12-10): nothing from a pack is ever committed, zipped or published. Imports run on the player's PC from their own downloads into `<Mods>\<mod>\imported\`, which deploy keeps.
- The CAB license forbids taking anything out of a bundle: link CAB folders whole, never copy or extract from them.
- Every import rule is decided in src/Import (testable without the game). The in-game code only reads `imported\credits.json`.
- Co-op: every player needs the same import (same downloads), like any data mod.
- Tests run only on the owner's /test.