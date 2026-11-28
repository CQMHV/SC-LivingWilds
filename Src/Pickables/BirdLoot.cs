// SPDX-License-Identifier: AGPL-3.0-only

using Game;
using System.Xml.Linq;

namespace LivingWilds;

internal static class BirdLoot
{
    internal static void UpdateSmallBirdDrops(XElement database)
    {
        const string rottenDrop = nameof(RottenBirdBlock) + ";";

        foreach (XElement bird in database.Descendants("EntityTemplate")
            .Where(node => (string?)node.Attribute("Name") is "Sparrow" or "Pigeon"))
        {
            foreach (XElement loot in bird.Elements("MemberComponentTemplate")
                .Where(node => (string?)node.Attribute("Name") == "Loot")
                .Elements("ParameterSet"))
            {
                string? meat = (string?)loot.Attribute("Name") switch
                {
                    "Loot" => nameof(RawSmallBirdMeatBlock),
                    "LootOnFire" => nameof(CookedSmallBirdMeatBlock),
                    _ => null
                };
                if (meat is null)
                    continue;

                foreach (XAttribute drop in loot.Elements("Parameter").Attributes("Value"))
                {
                    if (drop.Value.StartsWith(rottenDrop, StringComparison.Ordinal))
                        drop.Value = meat + drop.Value[(rottenDrop.Length - 1)..];
                }
            }
        }
    }
}
