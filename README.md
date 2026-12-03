# Living Wilds

[简体中文](README.zh-CN.md)

Living Wilds adds hydration, food spoilage, cooking, and death mechanics to Survivalcraft Net.

## Features

- Hydration uses the original eating controls and has its own character multiplier. Raw water can cause sickness, and a furnace turns it into drinking water. Wooden buckets can scoop water without removing the source block.
- Meals can restore both food and hydration. Eggs can be boiled or fried. A furnace turns raw meat and a bucket of raw water into meat soup. It restores food and hydration and returns an empty bucket when consumed. Spoiled meat soup stays in its bucket. Put it by itself in the crafting grid to empty the bucket. Food spoils as time passes, and colder locations slow spoilage.
- Fill the 3×3 crafting grid with nine flowers of one color to make the corresponding red, purple, or white flower powder. Place one of each powder in a row to make three mixed flower powders. Fill the grid with nine mixed flower powders to make one compressed mixed flower powder.
- Food of the same kind and spoilage stage can share a stack while keeping its individual progress. The oldest food is used first. A full inventory shows a gray-and-brown icon for mixed stages until an empty slot lets the stack split.
- Sparrows and pigeons can drop small bird meat. Cook it in a furnace. Birds that die while burning can drop the cooked version. Both forms restore half as much food as regular bird meat.
- Melee and projectile hits use the impact location for armor, including either arm. Equip wooden, copper, iron, or diamond arm guards in the clothing panel's arm slot (or drop them onto any clothing slot). Animal attacks randomly hit the torso (40%), arms (20%), legs (20%), head (10%), or feet (10%). Armor absorbs damage and wears down before applying any body-part multiplier. Remaining health damage is standard for the torso, 1.5× for the head, and 0.75× for the arms, legs, and feet.
- Body injuries track the head, torso, right arm, left arm, left leg, and right leg separately. Leg and foot hits on each side apply to that side's leg region while leg and foot armor remain separate slots. A fall hits each leg with half of the original fall damage; each leg rolls separately for a wound using its pre-fall condition and tracks its own integrity loss and wound slot. Fall damage uses the original formula without a body-part multiplier. Damage that gets through armor reduces the integrity of the hit region. A damaged head reduces hit chance and maximum health. A damaged torso reduces maximum health and natural healing. Each damaged arm reduces melee power and digging speed by 25%. Each damaged leg reduces ground movement speed by 25% and prevents sprinting (50% slower if both legs are damaged). Injured regions recover independently using the original natural healing conditions and rates, including at full health. A damaged torso slows health recovery only. A region is damaged at zero integrity and cannot recover naturally until repaired with a medical kit.
- A hit that takes at least 10% of base maximum health has a 20% chance to open a wound in the hit region. The chance rises to 30% if the region was already damaged before the hit. Each region can have one open wound. Every 10 game seconds, each open wound costs 2% of base maximum health. Bleeding pauses while the player is offline. Open Body Status from the character stats panel to see each region’s integrity and bleeding. Equip a bandage and hold use for two game seconds. Bandages and both medical kits treat the first eligible region in this order: head, torso, right arm, left arm, left leg, right leg. Completing the action consumes one bandage and has a 75% chance to stop bleeding. Treatment reduces movement speed by 25 percentage points, and interrupting it has a 25% chance of consuming the bandage. Craft one bandage by placing cloth between two string in a row.
- Craft two medical kits with cloth in the four corners, string on the four edges, and one compressed mixed flower powder in the center. Craft two small medical kits with three mixed flower powders in the middle column and three string in each outer column. Both kits and bandages stack to 12. Hold use for three game seconds with a medical kit or six with a small medical kit to spend one kit and repair one damaged region. A medical kit restores the region to 60% integrity and a small medical kit restores it to 40%. Treatment adds a 25-percentage-point movement penalty. Interrupting a small medical kit has a 25% chance of consuming it.
- Player lateral movement input is scaled to 0.8× and backward input is scaled to 0.6× while forward stays 1.0× (per-axis scaling applies to speed as well as stamina, hunger, and hydration drain, replacing the native backward 0.6× speed-only multiplier in `NormalMovement`). Press `Ctrl` or tap the HUD sprint button next to the crouch button to toggle sprinting, similar to toggling sneak with `Shift`. Sprinting increases standing ground speed to 1.5×, scales the native stamina movement drain term to 1.5× (while keeping the fixed stamina recovery rate unchanged), and scales movement hunger and hydration costs proportionally by 1.5×. Sprinting is disabled while sneaking, with either leg damaged, in water, or when stamina drops below 15% (entering those states turns sprinting off without auto-resuming; stamina must exceed 30% to re-enable). Medical treatment slows movement without disabling sprinting. Clients sync active sprint state to the host in multiplayer.
- A corpse holds the player's inventory on death. It releases the items when broken or after its second decay stage.

## Compatibility and installation

This mod targets Survivalcraft Net build **Net_x26.06.19** with mod API **1.42**. Download `LivingWilds-<version>.netmod`, place it in the game's `NetMods` directory, enable mod loading, and restart. Use the same release on the host and clients for multiplayer. [Releases](https://github.com/CQMHV/SC-LivingWilds/releases)

## Build from source

Install PowerShell 7 and the .NET 10 SDK. Use `-SurvivalcraftDir` to point to a local copy of the matching game build.

~~~powershell
pwsh -File ./Build.ps1 -SurvivalcraftDir 'C:\Games\SurvivalcraftNet2.4'
~~~

You can also set `SURVIVALCRAFT_DIR`. By default, the build writes `bin/LivingWilds-<version>.netmod` and prints its path. `modinfo.json` sets the version used for the manifest, assembly, and package filename.

## License

The mod source is licensed under the GNU Affero General Public License, version 3 only (`AGPL-3.0-only`). [License text](LICENSE).

The package embeds Harmony 2.4.2 under its MIT license. Building requires the game assemblies from your local installation. [Third-party notices](THIRD-PARTY-NOTICES.md).
