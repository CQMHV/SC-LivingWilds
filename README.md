# Living Wilds

[简体中文](README.zh-CN.md)

Living Wilds adds hydration, food spoilage, cooking, and death mechanics to Survivalcraft Net.

## Features

- Hydration uses the original eating controls and has its own character multiplier. Raw water can cause sickness, and a furnace turns it into drinking water. Wooden buckets can scoop water without removing the source block.
- Meals can restore both food and hydration. Eggs can be boiled or fried. A furnace turns raw meat and a bucket of raw water into meat soup. It restores food and hydration and returns an empty bucket when consumed. Spoiled meat soup stays in its bucket. Put it by itself in the crafting grid to empty the bucket. Food spoils as time passes, and colder locations slow spoilage.
- Food of the same kind and spoilage stage can share a stack while keeping its individual progress. The oldest food is used first. A full inventory shows a gray-and-brown icon for mixed stages until an empty slot lets the stack split.
- Sparrows and pigeons can drop small bird meat. Cook it in a furnace. Birds that die while burning can drop the cooked version. Both forms restore half as much food as regular bird meat.
- Melee and projectile hits use the impact location for armor, including either arm. Equip wooden, copper, iron, or diamond arm guards in the arm slot. Animal attacks randomly hit the torso (40%), arms (20%), legs (20%), head (10%), or feet (10%). Armor absorbs damage and wears down before applying any body-part multiplier. Remaining health damage is standard for the torso, 1.5× for the head, and 0.75× for the arms, legs, and feet.
- Body injuries track the head, torso, each arm, and the legs and feet together. Damage that gets through armor reduces the integrity of the hit region. A damaged head reduces hit chance and maximum health. A damaged torso reduces maximum health and natural healing. Each damaged arm reduces melee power and digging speed. Damaged legs or feet reduce ground movement speed. Injured regions recover independently using the original natural healing conditions and rates, including at full health. A damaged torso slows health recovery only. Damaged regions remain damaged until respawn or treatment with a future medical item.
- A corpse holds the player's inventory on death. It releases the items when broken or after its second decay stage.

## Compatibility and installation

This mod targets Survivalcraft Net build **Net_x26.06.19** with mod API **1.42**. Download `LivingWilds-<version>.netmod`, place it in the game's `NetMods` directory, enable mod loading, and restart. Use the same release on the host and clients for multiplayer. [Releases](https://github.com/CQMHV/sc-living-wilds/releases)

## Build from source

Install PowerShell 7 and the .NET 10 SDK. Use `-SurvivalcraftDir` to point to a local copy of the matching game build.

~~~powershell
pwsh -File ./Build.ps1 -SurvivalcraftDir 'C:\Games\SurvivalcraftNet2.4'
~~~

You can also set `SURVIVALCRAFT_DIR`. By default, the build writes `bin/LivingWilds-<version>.netmod` and prints its path. `modinfo.json` sets the version used for the manifest, assembly, and package filename.

## License

The mod source is licensed under the GNU Affero General Public License, version 3 only (`AGPL-3.0-only`). [License text](LICENSE).

The package embeds Harmony 2.4.2 under its MIT license. Building requires the game assemblies from your local installation. [Third-party notices](THIRD-PARTY-NOTICES.md).
