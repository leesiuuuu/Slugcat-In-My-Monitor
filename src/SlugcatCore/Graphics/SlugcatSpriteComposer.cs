using System;
using System.Drawing;
using RainWorldDesktopPet.Core;
using RainWorldDesktopPet.Creature;
using RainWorldDesktopPet.Workshop;

namespace RainWorldDesktopPet.Graphics
{
    /// <summary>
    /// Receives the character's draw calls in back-to-front order. Coordinates
    /// are character-space simulation units (before CharacterRenderScale and
    /// CharacterRenderOffset are applied); angles are degrees, clockwise, y-down.
    /// </summary>
    public interface ISlugcatSpriteSink
    {
        /// <summary>
        /// Draws an atlas element: translate to position, rotate, scale, then place
        /// the element's trimmed rectangle (AtlasElement.GetLocalRectangle) at the
        /// given anchor. The tint multiplies the sprite's RGB.
        /// </summary>
        void DrawSprite(string element, Vec2 position, double rotation, double scaleX, double scaleY,
            double anchorX, double anchorY, Color tint, DmsSpriteSide side);

        /// <summary>
        /// Draws the tail mesh. SlugcatSpriteComposer.BuildOriginalTailMeshVertices
        /// gives the 15 vertices, TailTriangles the 13 triangles.
        /// </summary>
        void DrawTail(SlugcatPose pose, Color color);

        // Procedural fallback primitives, used only when the atlas is missing.
        void FillPolygon(Color color, Vec2[] points);
        void DrawPolyline(Color color, double width, Vec2[] points);
        void FillCircle(Vec2 center, double radius, Color color);
    }

    /// <summary>
    /// Decides what to draw for one Slugcat pose: sprite names, order, transforms
    /// and tints, following PlayerGraphics.DrawSprites (with the Dress My Slugcat
    /// node order). Renderer-independent: the desktop draws through GDI+/Direct2D,
    /// the browser through canvas 2D. Spears and ability effects are drawn by the
    /// host renderer around this call.
    /// </summary>
    public static class SlugcatSpriteComposer
    {
        public static readonly Color OutlineColor = Color.FromArgb(255, 28, 39, 51);
        public const int OriginalTailMeshVertexCount = 15;
        public const int OriginalTailMeshTriangleCount = 13;

        /// <summary>PlayerGraphics' TriangleMesh: 13 triangles over the 15 tail vertices.</summary>
        public static readonly int[,] TailTriangles =
        {
            { 0, 1, 2 }, { 1, 2, 3 }, { 4, 5, 6 }, { 5, 6, 7 },
            { 8, 9, 10 }, { 9, 10, 11 }, { 12, 13, 14 },
            { 2, 3, 4 }, { 3, 4, 5 }, { 6, 7, 8 }, { 7, 8, 9 },
            { 10, 11, 12 }, { 11, 12, 13 }
        };

        /// <param name="atlasAvailable">False draws the procedural fallback body.</param>
        public static void ComposeCharacter(SlugcatPose pose, bool atlasAvailable, ISlugcatSpriteSink sink)
        {
            if (pose == null) throw new ArgumentNullException("pose");
            if (sink == null) throw new ArgumentNullException("sink");
            if (atlasAvailable)
            {
                // Dress My Slugcat reorders PlayerGraphics' Futile nodes
                // after AddToContainer: tail(2) behind legs(4) behind
                // hips(1), then one arm behind the body and the other
                // behind the head according to flipDirection.  Applying
                // an individual DMS part must preserve that exact order.
                if (pose.Facing >= 0) DrawAtlasArm(sink, pose, 1, pose.VisualArmColor); // 6
                else DrawAtlasArm(sink, pose, 0, pose.VisualArmColor); // 5
                DrawAtlasBody(sink, pose); // 0
                DrawTail(sink, pose, pose.VisualTailColor); // 2
                DrawAtlasLegs(sink, pose); // 4
                DrawAtlasHips(sink, pose); // 1
                // Spearmaster's TailSpeckles are inserted at original
                // sprite index 3, before the front arm and head.
                DrawExtraGraphics(sink, pose, ExtraGraphicsLayer.AfterTailBeforeHead);
                if (pose.Facing >= 0) DrawAtlasArm(sink, pose, 0, pose.VisualArmColor); // 5
                else DrawAtlasArm(sink, pose, 1, pose.VisualArmColor); // 6
                DrawAtlasHeadPart(sink, pose, pose.VisualHeadColor, false); // 3
                DrawExtraGraphics(sink, pose, ExtraGraphicsLayer.BehindFace);
                // The DMS hook moves Rivulet's gills directly behind FaceA.
                DrawExtraGraphics(sink, pose, ExtraGraphicsLayer.InFront);
                DrawAtlasHeadPart(sink, pose, pose.VisualHeadColor, true); // 9
            }
            else
            {
                DrawTail(sink, pose, pose.VisualTailColor);
                DrawLimbs(sink, pose, 0, pose.VisualArmColor);
                DrawProceduralBody(sink, pose);
                DrawLimbs(sink, pose, 1, pose.VisualArmColor);
                DrawProceduralHead(sink, pose, pose.VisualHeadColor);
            }
        }

        public static Vec2[] BuildOriginalTailMeshVertices(SlugcatPose pose)
        {
            if (pose == null) throw new ArgumentNullException("pose");
            if (pose.Tail == null || pose.Tail.Length < 4 ||
                pose.TailRadii == null || pose.TailRadii.Length < 4)
                throw new ArgumentException("The original PlayerGraphics tail requires four segments.", "pose");

            Vec2[] vertices = new Vec2[OriginalTailMeshVertexCount];
            PopulateOriginalTailMeshVertices(pose, vertices);
            return vertices;
        }

        /// <summary>Fills 15 tail vertices and records the cross-sections on the pose.</summary>
        public static void PopulateOriginalTailMeshVertices(SlugcatPose pose, Vec2[] vertices)
        {
            Vec2 previous = (pose.Hips * 3.0 + pose.Chest) / 4.0;
            pose.TailRoot = previous;
            double previousRadius = pose.TailRootRadius;
            for (int i = 0; i < 4; i++)
            {
                Vec2 current = pose.Tail[i];
                Vec2 direction = (current - previous).Normalized;
                Vec2 perpendicular = direction.Perpendicular;
                pose.TailCrossSectionCenters[i] = previous;
                pose.TailTangents[i] = direction;
                pose.TailPerpendiculars[i] = perpendicular;
                double halfAdvance = i == 0 ? 0.0 : Vec2.Distance(current, previous) / 5.0;
                Vec2 previousWidth = perpendicular * previousRadius;
                vertices[i * 4] = previous - previousWidth + direction * halfAdvance;
                vertices[i * 4 + 1] = previous + previousWidth + direction * halfAdvance;
                if (i < 3)
                {
                    Vec2 currentWidth = perpendicular * pose.TailRadii[i];
                    vertices[i * 4 + 2] = current - currentWidth - direction * halfAdvance;
                    vertices[i * 4 + 3] = current + currentWidth - direction * halfAdvance;
                }
                else
                {
                    vertices[14] = current;
                }
                previousRadius = pose.TailRadii[i];
                previous = current;
            }
            pose.TailTip = pose.Tail[3];
            Array.Copy(vertices, pose.TailMeshVertices,
                OriginalTailMeshVertexCount);
        }

        public static DmsSpriteSide SelectTorsoSide(SlugcatPose pose)
        {
            if (pose.BodyMode == BodyModeIndex.Stand && pose.InputX != 0)
                return pose.InputX < 0 ? DmsSpriteSide.Left : DmsSpriteSide.Right;
            double axis = pose.Chest.X - pose.Hips.X;
            if (Math.Abs(axis) > 0.5) return axis < 0.0 ? DmsSpriteSide.Left : DmsSpriteSide.Right;
            return pose.Facing < 0.0 ? DmsSpriteSide.Left : DmsSpriteSide.Right;
        }

        public static Color Shade(Color color)
        {
            return Color.FromArgb(color.A,
                MathUtil.Clamp((int)Math.Round(color.R * 0.9), 0, 255),
                MathUtil.Clamp((int)Math.Round(color.G * 0.93), 0, 255),
                MathUtil.Clamp((int)Math.Round(color.B * 0.96), 0, 255));
        }

        private static void DrawTail(ISlugcatSpriteSink sink, SlugcatPose pose, Color bodyColor)
        {
            if (pose.Tail == null || pose.Tail.Length != SimulationConstants.TailSegmentCount)
                return;
            // TailSegment is simulation-only. Atlas and procedural body paths
            // both submit this one continuous PlayerGraphics-equivalent mesh;
            // there is no segmented line/sprite fallback.
            sink.DrawTail(pose, bodyColor);
        }

        private static void DrawAtlasBody(ISlugcatSpriteSink sink, SlugcatPose pose)
        {
            double bodyAngle = SlugcatSpriteMath.AimScreen(pose.Hips, pose.Chest);
            double verticality = MathUtil.InverseLerp(0.3, 0.5, Math.Abs(pose.BodyUp.Y));
            double bodyWidth = pose.VisualBodyScale + MathUtil.Lerp(-0.05, 0.05, pose.Breath) * verticality;

            Vec2 bodyPosition = pose.Chest + new Vec2(0.0, -0.5 * pose.Breath * (1.0 - verticality));
            sink.DrawSprite(pose.BodyElement, bodyPosition, bodyAngle, bodyWidth, pose.VisualBodyScaleY,
                0.5, 0.7894737, pose.VisualBodyColor, SelectTorsoSide(pose));
        }

        private static void DrawAtlasHips(ISlugcatSpriteSink sink, SlugcatPose pose)
        {
            double hipsWidth = pose.VisualHipsScale + 0.05 * pose.Breath;
            Vec2 hipsPosition = (pose.Hips * 2.0 + pose.Chest) / 3.0;
            Vec2 tailTarget = pose.Tail.Length > 0 ? pose.Tail[0] : pose.Hips + (pose.Hips - pose.Chest);
            double hipsAngle = SlugcatSpriteMath.AimScreen(pose.Chest, tailTarget);
            sink.DrawSprite(pose.HipsElement, hipsPosition, hipsAngle, hipsWidth, 1.0,
                0.5, 0.5, pose.VisualHipsColor, SelectTorsoSide(pose));
        }

        private static void DrawAtlasLegs(ISlugcatSpriteSink sink, SlugcatPose pose)
        {
            string legsName;
            if (SlugcatSpriteMath.IsVisualWallClimb(pose))
                legsName = "LegsAWall";
            else if (pose.BodyMode == BodyModeIndex.Stand)
                legsName = "LegsA" + PositiveModulo(pose.AnimationFrame, 7);
            else if (pose.BodyMode == BodyModeIndex.Crawl)
                legsName = "LegsACrawling" + PositiveModulo(pose.AnimationFrame / 2, 6);
            else
                legsName = "LegsAAir0";
            double legsAngle = SlugcatSpriteMath.AimScreen(pose.LegsDirection, Vec2.Zero);
            double legsScaleX = pose.BodyMode == BodyModeIndex.Stand || pose.BodyMode == BodyModeIndex.Crawl
                ? pose.Facing
                : 1.0;
            sink.DrawSprite(legsName, pose.Legs, legsAngle, legsScaleX, 1.0,
                0.5, 0.25, pose.VisualLegsColor,
                legsScaleX < 0.0 ? DmsSpriteSide.Left : DmsSpriteSide.Right);
        }

        private static void DrawAtlasArm(ISlugcatSpriteSink sink, SlugcatPose pose, int index, Color bodyColor)
        {
            Vec2 hand = pose.Hands[index];
            Vec2 shoulder = SlugcatSpriteMath.ComputeArmShoulder(pose, index);
            pose.ArmShoulders[index] = shoulder;
            if (!pose.ArmVisible[index]) return;
            int frame = MathUtil.Clamp((int)Math.Round(Vec2.Distance(hand, shoulder) / 2.0), 0, 12);
            double angle = SlugcatSpriteMath.ComputeArmRotation(pose, index);
            double scaleY = SlugcatSpriteMath.ComputeArmScaleY(pose, index);
            sink.DrawSprite("PlayerArm" + frame, hand, angle, 1.0, scaleY,
                0.9, 0.5, bodyColor, index == 0 ? DmsSpriteSide.Left : DmsSpriteSide.Right);
        }

        private static void DrawExtraGraphics(ISlugcatSpriteSink sink, SlugcatPose pose,
            ExtraGraphicsLayer layer)
        {
            if (pose.ExtraParts == null) return;
            for (int i = 0; i < pose.ExtraParts.Length; i++)
            {
                ExtraGraphicsPartPose part = pose.ExtraParts[i];
                if (part == null || !part.Visible || part.Layer != layer) continue;
                sink.DrawSprite(part.Element, part.SpritePosition, part.Rotation,
                    part.ScaleX, part.ScaleY, part.AnchorX, part.AnchorY, part.Tint,
                    part.ScaleX < 0.0 ? DmsSpriteSide.Left : DmsSpriteSide.Right);
            }
        }

        private static void DrawAtlasHeadPart(ISlugcatSpriteSink sink, SlugcatPose pose, Color bodyColor, bool faceOnly)
        {
            OriginalFaceState state = SlugcatSpriteMath.ResolveOriginalFaceState(pose);

            if (!faceOnly)
            {
                sink.DrawSprite(state.HeadElement, state.HeadPosition,
                    state.HeadRotation, state.HeadScaleX,
                    1.0, 0.5, 0.5, bodyColor,
                    state.HeadScaleX < 0.0 ? DmsSpriteSide.Left : DmsSpriteSide.Right);
                return;
            }

            pose.HeadElement = state.HeadElement;
            pose.HeadSpritePosition = state.HeadPosition;
            pose.HeadRotation = state.HeadRotation;
            pose.HeadScaleX = state.HeadScaleX;
            pose.SelectedFaceElement = state.FaceElement;
            pose.FacePosition = state.FacePosition;
            pose.FaceRotation = state.FaceRotation;
            pose.FaceScaleX = state.FaceScaleX;
            pose.FaceSelectionReason = state.Reason;
            sink.DrawSprite(state.FaceElement, state.FacePosition,
                state.FaceRotation, state.FaceScaleX, 1.0, 0.5, 0.5, pose.VisualEyeColor,
                state.FaceScaleX < 0.0 ? DmsSpriteSide.Left : DmsSpriteSide.Right);
        }

        private static void DrawLimbs(ISlugcatSpriteSink sink, SlugcatPose pose, int layer, Color bodyColor)
        {
            int sideIndex = layer == 0 ? 0 : 1;
            DrawLimb(sink, pose.Chest, pose.Elbows[sideIndex], pose.Hands[sideIndex], 5.0, bodyColor);
            DrawLimb(sink, pose.Hips, pose.Knees[sideIndex], pose.Feet[sideIndex], 5.5, bodyColor);
        }

        private static void DrawLimb(ISlugcatSpriteSink sink, Vec2 start, Vec2 joint, Vec2 end, double width, Color bodyColor)
        {
            Vec2[] points = { start, joint, end };
            sink.DrawPolyline(OutlineColor, width + 4.0, points);
            sink.DrawPolyline(bodyColor, width, points);
            sink.FillCircle(end, width * 0.65, bodyColor);
        }

        private static void DrawProceduralBody(ISlugcatSpriteSink sink, SlugcatPose pose)
        {
            double bodyWidth = (18.0 - pose.LandingCompression * 2.5) * pose.VisualBodyScale;
            Vec2[] spine = { pose.Chest, pose.Hips };
            sink.DrawPolyline(OutlineColor, bodyWidth + 6.0, spine);
            sink.DrawPolyline(pose.VisualBodyColor, bodyWidth, spine);
            sink.FillCircle(pose.Chest, 10.3, OutlineColor);
            sink.FillCircle(pose.Hips, 10.0, OutlineColor);
            sink.FillCircle(pose.Chest, 7.4 * pose.VisualBodyScale, pose.VisualBodyColor);
            sink.FillCircle(pose.Hips, 7.1 * pose.VisualHipsScale, Shade(pose.VisualHipsColor));
        }

        private static void DrawProceduralHead(ISlugcatSpriteSink sink, SlugcatPose pose, Color bodyColor)
        {
            Vec2 right = pose.BodyRight;
            Vec2 up = pose.BodyUp;
            Vec2[] leftEar =
            {
                pose.Head - right * 7.0 + up * 2.0,
                pose.Head - right * 10.5 + up * 13.5,
                pose.Head - right * 1.8 + up * 8.0
            };
            Vec2[] rightEar =
            {
                pose.Head + right * 7.0 + up * 2.0,
                pose.Head + right * 10.5 + up * 13.5,
                pose.Head + right * 1.8 + up * 8.0
            };
            sink.FillPolygon(OutlineColor, leftEar);
            sink.FillPolygon(OutlineColor, rightEar);
            sink.FillCircle(pose.Head, 11.8, OutlineColor);
            sink.FillPolygon(bodyColor, leftEar);
            sink.FillPolygon(bodyColor, rightEar);
            sink.FillCircle(pose.Head, 8.9, bodyColor);

            Vec2 eyeCenter = pose.Head + pose.LookDirection * 1.8 + up * 0.5;
            sink.FillCircle(eyeCenter - right * 3.2, 1.15, pose.VisualEyeColor);
            sink.FillCircle(eyeCenter + right * 3.2, 1.15, pose.VisualEyeColor);
        }

        private static int PositiveModulo(int value, int modulus)
        {
            int result = value % modulus;
            return result < 0 ? result + modulus : result;
        }
    }
}
