using System;
using System.Drawing;
using RainWorldDesktopPet.Core;
using RainWorldDesktopPet.Creature;
using RainWorldDesktopPet.Physics;
using RainWorldDesktopPet.RainWorld;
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

        // Shape primitives: the procedural fallback body, Saint's tongue,
        // spear threads and simple particles. Point arrays are scratch buffers
        // reused by the composer; sinks must not keep references to them.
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

        // Desktop has no RoomPalette, so use its fixed equivalent of the
        // black/fog palette already used by the original-effect renderer.
        public static readonly Color OriginalUmbilicalFog = Color.FromArgb(255, 92, 98, 105);
        public static readonly Color OriginalUmbilicalThread = LerpColor(
            Color.FromArgb(255, 242, 204, 140), OriginalUmbilicalFog, 0.2);

        // Scratch buffers for shape calls (rendering is single-threaded).
        private static readonly Vec2[] quad = new Vec2[4];
        private static readonly Vec2[] triangle = new Vec2[3];
        private static readonly Vec2[] segment = new Vec2[2];

        /// <summary>
        /// Spears on one side of the body: call with inFront = false before
        /// ComposeCharacter (DrawSpears behind), and ComposeAbilityObjects after
        /// it draws the ones in front.
        /// </summary>
        /// <param name="atlas">Used to check for the BioSpear sprite; null draws a plain line.</param>
        public static void ComposeSpears(Slugcat slugcat, SlugcatPose pose, double interpolation,
            bool inFront, ISpriteCatalog atlas, ISlugcatSpriteSink sink)
        {
            for (int i = 0; i < slugcat.Spears.Count; i++)
            {
                DesktopSpear spear = slugcat.Spears[i];
                if (spear.InFrontOfPlayer != inFront) continue;
                double spearOpacity = spear.Opacity;
                if (spearOpacity <= 0.0) continue;
                Vec2 center = spear.Chunk.RenderPosition(interpolation);
                bool worldAnchored = spear.Mode != DesktopSpearMode.Held;
                if (worldAnchored)
                    center = pose.ToCharacterRenderSpaceForWorld(center);
                Vec2 direction = MathUtil.SlerpDirection(
                    spear.LastRotation, spear.Rotation, interpolation);
                if (spear.HasUmbilical)
                {
                    Vec2[] current = spear.Umbilical;
                    Vec2[] previousFrame = spear.LastUmbilical;
                    double[] lives = spear.UmbilicalLife;
                    for (int index = 1; index < current.Length; index++)
                    {
                        // Spear.Umbilical fades one short mesh section at a
                        // time after NeedleDisconnect; do not collapse the
                        // entire tether on the impact frame.
                        double life = Math.Min(lives[index - 1], lives[index]);
                        double opacity = MathUtil.InverseLerp(0.0, 0.3, life) *
                            spearOpacity;
                        if (opacity <= 0.0) continue;
                        Color color = ResolveOriginalUmbilicalColor(index,
                            current.Length, life, lives[index - 1]);
                        color = Color.FromArgb((int)Math.Round(255.0 * opacity), color);
                        Vec2 previous = Vec2.Lerp(previousFrame[index - 1],
                            current[index - 1], interpolation);
                        Vec2 next = Vec2.Lerp(previousFrame[index],
                            current[index], interpolation);
                        if (worldAnchored)
                        {
                            ResolveUmbilicalRenderEndpoints(pose, center, direction,
                                index, current.Length, ref previous, ref next);
                        }
                        segment[0] = previous;
                        segment[1] = next;
                        sink.DrawPolyline(color, (float)(0.65 * opacity), segment);
                    }
                }

                Color needleColor = spear.NeedleHasConnection
                    ? Color.White
                    : LerpColor(OutlineColor, Color.White, spear.NeedleFadeFraction);
                needleColor = Color.FromArgb((int)Math.Round(
                    needleColor.A * spearOpacity), needleColor);
                string element = "BioSpear" + (spear.NeedleType + 1);
                AtlasElement ignored;
                if (atlas != null && atlas.TryGetElement(element, out ignored))
                {
                    double anchorY = spear.Mode == DesktopSpearMode.Thrown ||
                        spear.Mode == DesktopSpearMode.StuckInCreature ? 0.85 : 0.5;
                    sink.DrawSprite(element, center,
                        SlugcatSpriteMath.AimScreen(Vec2.Zero, direction), 1.0, 1.0, 0.5,
                        anchorY, needleColor, DmsSpriteSide.None);
                }
                else
                {
                    segment[0] = center - direction * 13.0;
                    segment[1] = center + direction * 13.0;
                    sink.DrawPolyline(needleColor, 2.0f, segment);
                }
            }
        }

        /// <summary>
        /// Everything drawn in front of the body: Saint's tongue, spears in
        /// front, and the simple particles (sparks, water drips, soot marks).
        /// Smoke, flashes, shockwaves and explosions need shader effects and are
        /// left to the host renderer.
        /// </summary>
        public static void ComposeAbilityObjects(Slugcat slugcat, SlugcatPose pose,
            double interpolation, ISpriteCatalog atlas, ISlugcatSpriteSink sink)
        {
            SaintAbilityController saint = slugcat.AbilityController as SaintAbilityController;
            bool drawsTongue = saint != null && saint.Mode != SaintTongueMode.Retracted;
            if (!drawsTongue && slugcat.Spears.Count == 0 &&
                slugcat.AbilityEffects.Count == 0)
            {
                return;
            }
            if (drawsTongue)
            {
                Vec2[] currentRope = saint.RopeForRender;
                Vec2[] previousRope = saint.LastRopeForRender;
                Vec2 previousWorld = Vec2.Lerp(previousRope[0], currentRope[0],
                    interpolation);
                if (currentRope.Length > 1)
                    previousWorld += (previousWorld - Vec2.Lerp(previousRope[1],
                        currentRope[1], interpolation)).Normalized;
                Vec2 previous = pose.ToCharacterRenderSpaceForWorld(previousWorld);
                double stretch = saint.RopeStretchFactor;
                for (int index = 1; index < currentRope.Length; index++)
                {
                    double fraction = index / (double)(currentRope.Length - 1);
                    Vec2 next = index < currentRope.Length - 2
                        ? pose.ToCharacterRenderSpaceForWorld(Vec2.Lerp(
                            previousRope[index], currentRope[index], interpolation))
                        : pose.FacePosition;
                    Vec2 perpendicular = (previous - next).Normalized.Perpendicular;
                    double width = 0.2 + 1.6 * MathUtil.Lerp(1.0, stretch,
                        Math.Pow(Math.Sin(fraction * Math.PI), 0.7));
                    double paletteFraction = Math.Max(0.0,
                        Math.Sin(fraction * Math.PI));
                    Color originalTongue = HslToRgb(
                        MathUtil.Lerp(0.95, 1.0, paletteFraction), 1.0,
                        MathUtil.Lerp(0.75, 0.9, Math.Pow(paletteFraction, 0.15)));
                    Color tongueColor = LerpColor(Color.FromArgb(45, 45, 50),
                        originalTongue, 0.7);
                    quad[0] = previous - perpendicular * width;
                    quad[1] = previous + perpendicular * width;
                    quad[2] = next + perpendicular * width;
                    quad[3] = next - perpendicular * width;
                    sink.FillPolygon(tongueColor, quad);
                    previous = next;
                }
            }

            ComposeSpears(slugcat, pose, interpolation, true, atlas, sink);

            for (int i = 0; i < slugcat.AbilityEffects.Count; i++)
            {
                AbilityEffect effect = slugcat.AbilityEffects[i];
                Vec2 position = pose.ToCharacterRenderSpaceForWorld(Vec2.Lerp(
                    effect.LastPosition, effect.Position, interpolation));
                double life = MathUtil.Lerp(effect.LastLife, effect.Life, interpolation);
                if (effect.Kind == AbilityEffectKind.ShockWave ||
                    effect.Kind == AbilityEffectKind.ExplosionLight ||
                    effect.Kind == AbilityEffectKind.ExplosionSpikes ||
                    effect.Kind == AbilityEffectKind.Smoke ||
                    effect.Kind == AbilityEffectKind.FlashingSmoke ||
                    effect.Kind == AbilityEffectKind.Explosion)
                {
                    // Shader effects: drawn by the host (Direct3D on the desktop).
                    continue;
                }
                else if (effect.Kind == AbilityEffectKind.SootMark)
                {
                    sink.FillCircle(position, effect.Radius,
                        Color.FromArgb(MathUtil.Clamp((int)(105 * life), 0, 105), 18, 18, 18));
                }
                else if (effect.Kind == AbilityEffectKind.Spark ||
                    effect.Kind == AbilityEffectKind.WaterDrip)
                {
                    Color trailColor = effect.Kind == AbilityEffectKind.Spark
                        // Spark.DrawSprites leaves the FSprite alpha at its
                        // default one. Its tail shortens only in the final
                        // tenth of life; it does not fade every frame.
                        ? Color.White
                        : Color.FromArgb(MathUtil.Clamp((int)(210 * life), 0, 255), 220, 225, 235);
                    Vec2 trail = pose.ToCharacterRenderSpaceForWorld(Vec2.Lerp(
                        effect.PreviousPreviousPosition,
                        effect.PreviousPreviousPreviousPosition, interpolation));
                    if (Vec2.Distance(position, trail) < 9.0)
                        trail = position - effect.Velocity.Normalized * 9.0;
                    trail = Vec2.Lerp(position, trail,
                        MathUtil.InverseLerp(0.0, 0.1, life));
                    Vec2 axis = position - trail;
                    if (axis.LengthSquared < 0.000001) axis = Vec2.Down;
                    Vec2 perpendicular = axis.Normalized.Perpendicular * effect.Radius;
                    triangle[0] = position + perpendicular;
                    triangle[1] = position - perpendicular;
                    triangle[2] = trail;
                    sink.FillPolygon(trailColor, triangle);
                }
                else
                {
                    double progress = MathUtil.Clamp01(1.0 - life);
                    sink.FillCircle(position, Math.Max(0.5, effect.Radius * progress),
                        Color.FromArgb(MathUtil.Clamp((int)(160 * life), 0, 255), 255, 255, 255));
                }
            }
        }

        public static void ResolveUmbilicalRenderEndpoints(SlugcatPose pose,
            Vec2 spearCenter, Vec2 spearDirection, int segmentIndex, int pointCount,
            ref Vec2 previous, ref Vec2 next)
        {
            if (pose == null) throw new ArgumentNullException("pose");
            if (segmentIndex == 1 && pose.Tail != null && pose.Tail.Length > 2)
                previous = pose.Tail[2];
            else
                previous = pose.ToCharacterRenderSpaceForWorld(previous);
            if (segmentIndex == pointCount - 1)
                next = spearCenter - spearDirection * 25.0;
            else
                next = pose.ToCharacterRenderSpaceForWorld(next);
        }

        public static Color ResolveOriginalUmbilicalColor(int segmentIndex,
            int segmentCount, double life, double previousLife)
        {
            if (segmentCount < 2) throw new ArgumentOutOfRangeException("segmentCount");
            double fraction = MathUtil.InverseLerp(0.0, segmentCount - 1.0, segmentIndex);
            // Spear.Umbilical.DrawSprites: Color.Lerp(fogColor,
            // Color.Lerp(red, threadCol, .1 + .9 * Pow(f, .25 + life)),
            // Min(life, previousLife)). There is no water-shininess term on
            // the desktop, so its source factor remains zero.
            Color threadGradient = LerpColor(Color.FromArgb(255, 255, 0, 0),
                OriginalUmbilicalThread, 0.1 + 0.9 * Math.Pow(fraction,
                    0.25 + Math.Max(0.0, life)));
            return LerpColor(OriginalUmbilicalFog, threadGradient,
                Math.Min(life, previousLife));
        }

        public static Color LerpColor(Color from, Color to, double amount)
        {
            amount = MathUtil.Clamp01(amount);
            return Color.FromArgb(
                MathUtil.Clamp((int)Math.Round(MathUtil.Lerp(from.A, to.A, amount)), 0, 255),
                MathUtil.Clamp((int)Math.Round(MathUtil.Lerp(from.R, to.R, amount)), 0, 255),
                MathUtil.Clamp((int)Math.Round(MathUtil.Lerp(from.G, to.G, amount)), 0, 255),
                MathUtil.Clamp((int)Math.Round(MathUtil.Lerp(from.B, to.B, amount)), 0, 255));
        }

        public static Color HslToRgb(double hue, double saturation, double lightness)
        {
            hue -= Math.Floor(hue);
            saturation = MathUtil.Clamp01(saturation);
            lightness = MathUtil.Clamp01(lightness);
            double chroma = (1.0 - Math.Abs(2.0 * lightness - 1.0)) * saturation;
            double sector = hue * 6.0;
            double secondary = chroma * (1.0 - Math.Abs(sector % 2.0 - 1.0));
            double red = 0.0;
            double green = 0.0;
            double blue = 0.0;
            if (sector < 1.0) { red = chroma; green = secondary; }
            else if (sector < 2.0) { red = secondary; green = chroma; }
            else if (sector < 3.0) { green = chroma; blue = secondary; }
            else if (sector < 4.0) { green = secondary; blue = chroma; }
            else if (sector < 5.0) { red = secondary; blue = chroma; }
            else { red = chroma; blue = secondary; }
            double match = lightness - chroma * 0.5;
            return Color.FromArgb(255,
                MathUtil.Clamp((int)Math.Round((red + match) * 255.0), 0, 255),
                MathUtil.Clamp((int)Math.Round((green + match) * 255.0), 0, 255),
                MathUtil.Clamp((int)Math.Round((blue + match) * 255.0), 0, 255));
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
