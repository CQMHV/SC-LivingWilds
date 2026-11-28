// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Game;
using Game.NetWork;
using System.Xml.Linq;

namespace LivingWilds;

public sealed class WoodenBucketBehavior : SubsystemBlockBehavior
{
    private const string SubsystemName = "LivingWildsWoodenBucketBehavior";
    private const string TemplateGuid = "e6b49b9a-5802-4475-b217-a03f2d9cca91";
    private const string ClassGuid = "4d40e5ac-a302-41de-9646-298f2b37f84d";
    private const string MemberGuid = "842ac154-8467-43ec-bf09-a32578e2618f";

    public override int[] HandledBlocks => [WoodenBucketBlock.Index];

    internal static void Register(XElement database)
    {
        XElement? stockTemplate = database.Descendants("SubsystemTemplate")
            .SingleOrDefault(node => (string?)node.Attribute("Name") == "BucketBlockBehavior");
        string? stockGuid = (string?)stockTemplate?.Attribute("Guid");
        string? parentGuid = (string?)stockTemplate?.Attribute("InheritanceParent");
        XElement? stockMember = database.Descendants("MemberSubsystemTemplate").SingleOrDefault(node =>
            (string?)node.Attribute("Name") == "BucketBlockBehavior" &&
            (string?)node.Attribute("InheritanceParent") == stockGuid);
        if (stockTemplate is null || stockMember is null || stockGuid is null || parentGuid is null)
            throw new InvalidOperationException("LivingWilds could not find the API 1.42 bucket subsystem templates.");

        var template = new XElement("SubsystemTemplate",
            new XAttribute("Name", SubsystemName),
            new XAttribute("Guid", TemplateGuid),
            new XAttribute("InheritanceParent", parentGuid),
            new XElement("Parameter", new XAttribute("Name", "Class"), new XAttribute("Guid", ClassGuid),
                new XAttribute("Value", typeof(WoodenBucketBehavior).FullName!), new XAttribute("Type", "string")));
        var member = new XElement("MemberSubsystemTemplate",
            new XAttribute("Name", SubsystemName),
            new XAttribute("Guid", MemberGuid),
            new XAttribute("InheritanceParent", TemplateGuid));

        XElement? existingTemplate = stockTemplate.Parent!.Elements("SubsystemTemplate")
            .SingleOrDefault(node => (string?)node.Attribute("Name") == SubsystemName);
        XElement? existingMember = stockMember.Parent!.Elements("MemberSubsystemTemplate")
            .SingleOrDefault(node => (string?)node.Attribute("Name") == SubsystemName);
        if (XNode.DeepEquals(existingTemplate, template) && XNode.DeepEquals(existingMember, member))
            return;

        if (existingTemplate is not null || existingMember is not null || database.Descendants().Any(node =>
            (string?)node.Attribute("Guid") is TemplateGuid or ClassGuid or MemberGuid))
            throw new InvalidOperationException("LivingWilds wooden bucket subsystem templates conflict with the loaded database.");

        stockTemplate.AddAfterSelf(template);
        stockMember.AddAfterSelf(member);
    }

    public override bool OnUse(Ray3 ray, ComponentMiner miner)
    {
        int emptyValue = miner.ActiveBlockValue;
        if (Terrain.ExtractContents(emptyValue) != WoodenBucketBlock.Index ||
            miner.Raycast(ray, RaycastMode.Gathering, true, true, true) is not TerrainRaycastResult hit)
            return false;

        CellFace face = hit.CellFace;
        int source = SubsystemTerrain.Terrain.GetCellValue(face.X, face.Y, face.Z);
        if (BlocksManager.Blocks[Terrain.ExtractContents(source)] is not WaterBlock ||
            FluidBlock.GetLevel(Terrain.ExtractData(source)) != 0)
            return false;

        IInventory inventory = miner.Inventory;
        int slot = inventory.ActiveSlotIndex;
        int fullValue = Terrain.ReplaceContents(emptyValue, WoodenWaterBucketBlock.Index);
        if (slot < 0 || slot >= inventory.SlotsCount || inventory.GetSlotCapacity(slot, fullValue) < 1 ||
            (inventory is not ComponentCreativeInventory && inventory.GetSlotCount(slot) != 1))
            return false;

        // The original Interact event replays Use on the host. Only the host exchanges the item.
        if (CommonLib.WorkType == WorkType.Client)
            return true;

        inventory.SetSlotValue(slot, new ComponentInventoryBase.Slot { Count = 1, Value = fullValue });
        if (CommonLib.WorkType == WorkType.Server && inventory is ComponentCreativeInventory)
            inventory.OnSlotChange(slot);
        return true;
    }
}
