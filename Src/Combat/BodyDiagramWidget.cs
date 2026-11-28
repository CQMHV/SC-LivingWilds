// SPDX-License-Identifier: AGPL-3.0-only

using Engine;
using Engine.Graphics;
using Game;

namespace LivingWilds;

internal sealed class BodyDiagramWidget : Widget
{
    private const float CenterX = 214f;
    private static readonly Color Border = new(30, 37, 36);
    private static readonly Color Guide = new(61, 77, 72);

    // The player faces the viewer, so the player's right is on the left of the diagram.
    private static readonly Vector2[] Head =
    [
        new(201, 79), new(227, 79), new(235, 89), new(234, 106),
        new(226, 118), new(202, 118), new(194, 106), new(193, 89)
    ];
    private static readonly Vector2[] Torso =
    [
        new(204, 121), new(224, 121), new(226, 128), new(244, 135), new(240, 158),
        new(231, 181), new(235, 209), new(224, 218), new(204, 218),
        new(193, 209), new(197, 181), new(188, 158), new(184, 135), new(202, 128)
    ];
    private static readonly Vector2[] RightArm =
    [
        new(180, 137), new(188, 155), new(180, 177), new(176, 196), new(168, 207),
        new(157, 202), new(155, 194), new(162, 175), new(165, 153), new(171, 142)
    ];
    private static readonly Vector2[] RightLeg =
    [
        new(192, 214), new(206, 222), new(212, 225), new(208, 244), new(203, 265),
        new(201, 288), new(195, 297), new(178, 297), new(174, 292),
        new(183, 278), new(182, 258), new(185, 232)
    ];
    private static readonly Vector2[] LeftArm = Mirror(RightArm);
    private static readonly Vector2[] LeftLeg = Mirror(RightLeg);

    private InjurySnapshot _snapshot = InjurySnapshot.Healthy;

    internal BodyDiagramWidget(Vector2 size)
    {
        DesiredSize = size;
        IsDrawRequired = true;
        IsHitTestVisible = false;
    }

    internal void Refresh(InjurySnapshot snapshot) => _snapshot = snapshot;

    internal static Color StatusColor(InjurySnapshot snapshot, InjuryRegion region) =>
        snapshot.HasWound(region) ? new Color(242, 112, 102)
        : snapshot.IsDamaged(region) ? new Color(191, 83, 81)
        : snapshot.Integrity(region) <= 50f ? new Color(232, 157, 80)
        : snapshot.Integrity(region) < InjurySnapshot.FullIntegrity ? new Color(214, 181, 113)
        : new Color(142, 183, 163);

    public override void Draw(DrawContext dc)
    {
        // The standard rectangle widget draws on layer 1, including the panel background.
        FlatBatch2D batch = dc.PrimitivesRenderer2D.FlatBatch(2, DepthStencilState.None, RasterizerState.CullNoneScissor);
        int triangles = batch.TriangleVertices.Count;
        int lines = batch.LineVertices.Count;
        Color transformColor = GlobalColorTransform;

        batch.QueueLine(new Vector2(20, 66), new Vector2(408, 66), 0f, Guide * transformColor);
        batch.QueueLine(new Vector2(20, 310), new Vector2(408, 310), 0f, Guide * transformColor);

        Shape(RightLeg, new Vector2(194, 251), InjuryRegion.LowerBody);
        Shape(LeftLeg, new Vector2(234, 251), InjuryRegion.LowerBody);
        Shape(RightArm, new Vector2(173, 171), InjuryRegion.RightArm);
        Shape(LeftArm, new Vector2(255, 171), InjuryRegion.LeftArm);
        Shape(Torso, new Vector2(214, 165), InjuryRegion.Torso);
        Shape(Head, new Vector2(214, 98), InjuryRegion.Head);

        Leader(new Vector2(132, 98), new Vector2(200, 98), InjuryRegion.Head);
        Leader(new Vector2(296, 133), new Vector2(236, 133), InjuryRegion.Torso);
        Leader(new Vector2(132, 184), new Vector2(171, 184), InjuryRegion.RightArm);
        Leader(new Vector2(296, 184), new Vector2(257, 184), InjuryRegion.LeftArm);
        Leader(new Vector2(132, 261), new Vector2(193, 261), InjuryRegion.LowerBody);

        batch.TransformTriangles(GlobalTransform, triangles);
        batch.TransformLines(GlobalTransform, lines);

        void Shape(Vector2[] points, Vector2 center, InjuryRegion region)
        {
            Color color = StatusColor(_snapshot, region) * transformColor;
            Color shade = color * new Color(175, 182, 177);
            for (int i = 0; i < points.Length; i++)
            {
                Vector2 from = points[i];
                Vector2 to = points[(i + 1) % points.Length];
                batch.QueueTriangle(from, to, center, 0f, shade, shade, color);
                batch.QueueLine(from, to, 0f, Border * transformColor);
            }
        }

        void Leader(Vector2 from, Vector2 to, InjuryRegion region)
        {
            Color color = StatusColor(_snapshot, region) * transformColor;
            batch.QueueLine(from, to, 0f, color);
            batch.QueueDisc(to, new Vector2(2.5f), 0f, color, 12);
        }
    }

    private static Vector2[] Mirror(Vector2[] points) =>
        Array.ConvertAll(points, point => new Vector2(CenterX * 2f - point.X, point.Y));
}
