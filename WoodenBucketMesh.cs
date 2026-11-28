// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Game;

namespace LivingWilds;

internal static class WoodenBucketMesh
{
    private const int SideCount = 8;
    private const int AtlasSize = 16;
    private const float Bottom = -0.20f;
    private const float Rim = 0.09f;
    private const float Floor = Bottom + 0.042f;
    private const float BottomRadius = 0.235f;
    private const float RimRadius = 0.285f;
    private const float WallThickness = 0.028f;

    private static readonly Color LightStave = new(255, 232, 197);
    private static readonly Color DarkStave = new(223, 191, 153);
    private static readonly Color Seam = new(116, 92, 69);
    private static readonly Color Interior = new(206, 181, 143);
    private static readonly Color Hoop = new(101, 86, 70);

    internal static BlockMesh Create(bool containsWater, Color waterColor)
    {
        var mesh = new BlockMesh();
        int woodTile = BlocksManager.Blocks[PlanksBlock.Index].DefaultTextureSlot;
        for (int side = 0; side < SideCount; side++)
        {
            int next = side + 1;
            Vector3 outerBottom = Ring(side, Bottom, BottomRadius);
            Vector3 outerBottomNext = Ring(next, Bottom, BottomRadius);
            Vector3 outerRim = Ring(side, Rim, RimRadius);
            Vector3 outerRimNext = Ring(next, Rim, RimRadius);
            Vector3 innerRim = Ring(side, Rim, RimRadius - WallThickness);
            Vector3 innerRimNext = Ring(next, Rim, RimRadius - WallThickness);
            Vector3 innerFloor = Ring(side, Floor, RadiusAt(Floor) - WallThickness);
            Vector3 innerFloorNext = Ring(next, Floor, RadiusAt(Floor) - WallThickness);

            Vector3 bottomEdge = Vector3.Lerp(outerBottom, outerBottomNext, 0.035f);
            Vector3 rimEdge = Vector3.Lerp(outerRim, outerRimNext, 0.035f);
            AddQuad(mesh, outerBottom, outerRim, rimEdge, bottomEdge, woodTile, Seam);
            AddQuad(mesh, bottomEdge, rimEdge, outerRimNext, outerBottomNext, woodTile,
                side % 2 == 0 ? LightStave : DarkStave);
            AddQuad(mesh, innerFloorNext, innerRimNext, innerRim, innerFloor, woodTile, Interior);
            AddQuad(mesh, outerRim, innerRim, innerRimNext, outerRimNext, woodTile, LightStave);

            AddHoop(mesh, side, Bottom + 0.034f, Bottom + 0.064f, woodTile);
            AddHoop(mesh, side, Rim - 0.072f, Rim - 0.044f, woodTile);
        }

        AddDisc(mesh, Bottom, BottomRadius, woodTile, DarkStave, false);
        AddDisc(mesh, Floor, RadiusAt(Floor) - WallThickness, woodTile, Interior, true);
        if (containsWater)
        {
            const float waterHeight = Rim - 0.037f;
            AddDisc(mesh, waterHeight, RadiusAt(waterHeight) - WallThickness, Boiling.WaterTextureSlot, waterColor, true);
        }
        return mesh;
    }

    private static void AddHoop(BlockMesh mesh, int side, float lower, float upper, int texture)
    {
        const float protrusion = 0.009f;
        int next = side + 1;
        float lowerRadius = RadiusAt(lower);
        float upperRadius = RadiusAt(upper);
        Vector3 lowerOuter = Ring(side, lower, lowerRadius + protrusion);
        Vector3 lowerOuterNext = Ring(next, lower, lowerRadius + protrusion);
        Vector3 upperOuter = Ring(side, upper, upperRadius + protrusion);
        Vector3 upperOuterNext = Ring(next, upper, upperRadius + protrusion);
        AddQuad(mesh, lowerOuter, upperOuter, upperOuterNext, lowerOuterNext, texture, Hoop);
        AddQuad(mesh, upperOuter, Ring(side, upper, upperRadius), Ring(next, upper, upperRadius),
            upperOuterNext, texture, Hoop);
        AddQuad(mesh, lowerOuterNext, Ring(next, lower, lowerRadius), Ring(side, lower, lowerRadius),
            lowerOuter, texture, Hoop);
    }

    private static void AddDisc(BlockMesh mesh, float height, float radius, int texture, Color tint, bool top)
    {
        Vector3 normal = top ? Vector3.UnitY : -Vector3.UnitY;
        Color color = Color.MultiplyColorOnly(tint, LightingManager.CalculateLighting(normal));
        byte face = (byte)CellFace.Vector3ToFace(normal, 5);
        int center = mesh.Vertices.Count;
        AddVertex(mesh, new Vector3(0f, height, 0f), Uv(texture, 0.5f, 0.5f), color, face);
        for (int side = 0; side < SideCount; side++)
        {
            Vector3 point = Ring(side, height, radius);
            AddVertex(mesh, point, Uv(texture, 0.5f + point.X / (2f * radius), 0.5f + point.Z / (2f * radius)),
                color, face);
        }
        for (int side = 0; side < SideCount; side++)
        {
            int first = center + side + 1;
            int next = center + (side + 1) % SideCount + 1;
            AddTriangle(mesh, center, top ? next : first, top ? first : next);
        }
    }

    private static void AddQuad(BlockMesh mesh, Vector3 a, Vector3 b, Vector3 c, Vector3 d, int texture, Color tint)
    {
        Vector3 normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
        Color color = Color.MultiplyColorOnly(tint, LightingManager.CalculateLighting(normal));
        byte face = (byte)CellFace.Vector3ToFace(normal, 5);
        int start = mesh.Vertices.Count;
        // The plank tile shows four boards. Sample the interior of one and turn its grain vertically.
        const float grainMin = 2f / 32f;
        const float grainMax = 6f / 32f;
        AddVertex(mesh, a, Uv(texture, 1f, grainMin), color, face);
        AddVertex(mesh, b, Uv(texture, 0f, grainMin), color, face);
        AddVertex(mesh, c, Uv(texture, 0f, grainMax), color, face);
        AddVertex(mesh, d, Uv(texture, 1f, grainMax), color, face);
        AddTriangle(mesh, start, start + 1, start + 2);
        AddTriangle(mesh, start, start + 2, start + 3);
    }

    private static void AddVertex(BlockMesh mesh, Vector3 point, Vector2 uv, Color color, byte face)
        => mesh.Vertices.Add(new BlockMeshVertex { Position = point, TextureCoordinates = uv, Color = color, Face = face });

    private static void AddTriangle(BlockMesh mesh, int a, int b, int c)
    {
        // The native mesh renderer culls counterclockwise triangles.
        mesh.Indices.Add((ushort)a);
        mesh.Indices.Add((ushort)c);
        mesh.Indices.Add((ushort)b);
    }

    private static Vector2 Uv(int tile, float u, float v)
    {
        const float inset = 0.04f;
        return new Vector2((tile % AtlasSize + Math.Clamp(u, inset, 1f - inset)) / AtlasSize,
            (tile / AtlasSize + Math.Clamp(v, inset, 1f - inset)) / AtlasSize);
    }

    private static float RadiusAt(float height)
        => MathUtils.Lerp(BottomRadius, RimRadius, (height - Bottom) / (Rim - Bottom));

    private static Vector3 Ring(int side, float height, float radius)
    {
        float angle = (side % SideCount + 0.5f) * (2f * MathF.PI / SideCount);
        return new Vector3(MathF.Cos(angle) * radius, height, MathF.Sin(angle) * radius);
    }
}
