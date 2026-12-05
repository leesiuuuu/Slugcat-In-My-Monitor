using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using RainWorldDesktopPet.Core;
using RainWorldDesktopPet.Creature;
using RainWorldDesktopPet.Graphics;
using RainWorldDesktopPet.Physics;
using RainWorldDesktopPet.RainWorld;

namespace SlugcatWasm
{
    /// <summary>
    /// JavaScript API (exports.SlugcatWasm.SlugcatWeb.*). Positions are viewport
    /// CSS pixels. The page calls, in order:
    ///   RegisterAtlas(bytes) for each .simmatlas file (optional; without them
    ///     the Slugcat is drawn procedurally),
    ///   Initialize(width, height), AddPet(...),
    ///   then every animation frame: SetElements, SetPointer, Frame.
    /// </summary>
    [SupportedOSPlatform("browser")]
    public static partial class SlugcatWeb
    {
        private static readonly WebSpriteCatalog catalog = new WebSpriteCatalog();
        private static readonly List<PetSimulation> pets = new List<PetSimulation>();
        private static readonly Dictionary<SlugcatId, bool> profileAvailable = new Dictionary<SlugcatId, bool>();
        private static readonly List<long> movedIds = new List<long>();
        private static WebEnvironment environment;
        private static DesktopCollisionWorld world;
        private static DrawCommandBuffer draw;
        private static PetSimulation grabbed;
        private static bool needsFullRefresh;
        private static double refreshAccumulator;
        private static Vec2 pointer;
        private static bool pointerLeft;
        private static bool pointerRight;
        private static bool pointerPressedSinceFrame;

        /// <summary>Parses one .simmatlas file. Returns [atlasIndex, pngOffset, pngLength]
        /// so the page can decode the embedded PNG for that atlas index.</summary>
        [JSExport]
        [return: JSMarshalAs<JSType.Array<JSType.Number>>]
        public static int[] RegisterAtlas([JSMarshalAs<JSType.Array<JSType.Number>>] byte[] file, string name)
        {
            SimmAtlasFile parsed = SimmAtlasFile.Read(file, name);
            int index = catalog.Add(parsed);
            profileAvailable.Clear();
            return new[] { index, parsed.PngOffset, parsed.PngLength };
        }

        [JSExport]
        public static void Initialize(int width, int height)
        {
            environment = new WebEnvironment(width, height);
            world = new DesktopCollisionWorld(environment);
            world.RefreshFromSnapshots(environment.Snapshot(), environment.GetMonitors());
            draw = new DrawCommandBuffer(catalog);
            pets.Clear();
            grabbed = null;
        }

        [JSExport]
        public static void SetViewport(int width, int height)
        {
            if (environment.SetViewport(width, height)) needsFullRefresh = true;
        }

        /// <summary>Spawns a Slugcat with its hips at (x, y); returns its index.</summary>
        /// <param name="slugcat">white, yellow, red, gourmand, artificer, spearmaster, rivulet, saint</param>
        [JSExport]
        public static int AddPet(string slugcat, double x, double y, int seed)
        {
            PetSimulation pet = new PetSimulation(world,
                DesktopWorldTransform.ToSimulation(new Vec2(x, y)),
                ParseSlugcat(slugcat), seed, pets.Count, catalog.IsEmpty ? null : catalog);
            pet.Mouse.ApplySample(pointer, false, false, false, false, SimulationConstants.LogicStepSeconds);
            pets.Add(pet);
            return pets.Count - 1;
        }

        [JSExport]
        public static void SetSlugcat(int pet, string slugcat)
        {
            pets[pet].SetSelectedSlugcat(ParseSlugcat(slugcat));
        }

        /// <param name="size">Small, Normal or Large</param>
        [JSExport]
        public static void SetSize(int pet, string size)
        {
            SlugcatSize value;
            if (Enum.TryParse(size, true, out value)) pets[pet].SetSize(value);
        }

        /// <summary>
        /// The terrain elements, front to back, as flat [id, x, y, width, height, ...]
        /// in viewport pixels. Ids must stay stable for the same element.
        /// </summary>
        [JSExport]
        public static void SetElements([JSMarshalAs<JSType.Array<JSType.Number>>] int[] data)
        {
            if (environment.Update(data, movedIds))
            {
                needsFullRefresh = true;
                return;
            }
            if (movedIds.Count == 0) return;
            // Same path as a dragged desktop window: translate the existing
            // surfaces in place so a Slugcat standing on them rides along.
            world.BeginLiveWindowTranslationBatch();
            for (int i = 0; i < movedIds.Count; i++)
            {
                if (world.ApplyLiveWindowTranslation(new IntPtr(movedIds[i])) ==
                    LiveWindowTranslationResult.RequiresFullRefresh)
                    needsFullRefresh = true;
            }
        }

        /// <param name="pressedSinceLastFrame">A press that may already be released again.</param>
        [JSExport]
        public static void SetPointer(double x, double y, bool left, bool right, bool pressedSinceLastFrame)
        {
            pointer = DesktopWorldTransform.ToSimulation(new Vec2(x, y));
            pointerLeft = left;
            pointerRight = right;
            if (pressedSinceLastFrame) pointerPressedSinceFrame = true;
        }

        /// <summary>True if (x, y) is on a Slugcat; that Slugcat is then held until PointerUp.</summary>
        [JSExport]
        public static bool PointerDown(double x, double y)
        {
            Vec2 screen = new Vec2(x, y);
            for (int i = pets.Count - 1; i >= 0; i--)
            {
                if (pets[i].HitTestSlugcat(screen) && pets[i].TryGrabSlugcat(screen))
                {
                    grabbed = pets[i];
                    return true;
                }
            }
            return false;
        }

        [JSExport]
        public static void PointerUp()
        {
            if (grabbed == null) return;
            grabbed.ReleaseSlugcat();
            grabbed = null;
        }

        /// <summary>
        /// Advances every Slugcat by real elapsed seconds and returns the draw
        /// commands (layout in DrawCommandBuffer). now is a monotonic clock in seconds.
        /// </summary>
        [JSExport]
        [return: JSMarshalAs<JSType.Array<JSType.Number>>]
        public static double[] Frame(double elapsed, double now)
        {
            elapsed = Math.Max(0.0, Math.Min(elapsed, 0.25));
            refreshAccumulator += elapsed;
            if (needsFullRefresh || refreshAccumulator >= SimulationConstants.WindowRefreshSeconds)
            {
                refreshAccumulator %= SimulationConstants.WindowRefreshSeconds;
                needsFullRefresh = false;
                world.RefreshFromSnapshots(environment.Snapshot(), environment.GetMonitors());
            }

            for (int i = 0; i < pets.Count; i++)
            {
                pets[i].Mouse.ApplySample(pointer, pointerLeft, pointerRight, false,
                    pointerPressedSinceFrame, elapsed);
                pets[i].Advance(elapsed, now);
            }
            pointerPressedSinceFrame = false;

            draw.BeginFrame(pets.Count);
            for (int i = 0; i < pets.Count; i++)
            {
                SlugcatPose pose = pets[i].BuildPose();
                draw.BeginPet(pose);
                SlugcatSpriteComposer.ComposeCharacter(pose, IsProfileAvailable(pose.SelectedSlugcat), draw);
                draw.EndPet();
            }
            return draw.ToArray();
        }

        /// <summary>
        /// Debug info: [centerX, centerY (viewport px), standing-on element id
        /// (0 = none, negative = viewport floor/edges), isGrabbed (0/1)].
        /// </summary>
        [JSExport]
        [return: JSMarshalAs<JSType.Array<JSType.Number>>]
        public static double[] GetPetState(int pet)
        {
            Slugcat slugcat = pets[pet].Slugcat;
            Vec2 center = DesktopWorldTransform.ToDesktop(slugcat.Center);
            long surface = slugcat.BodyChunks[1].SupportingSurfaceId != 0
                ? slugcat.BodyChunks[1].SupportingSurfaceId
                : slugcat.BodyChunks[0].SupportingSurfaceId;
            return new[] { center.X, center.Y, surface, slugcat.IsGrabbed ? 1.0 : 0.0 };
        }

        private static bool IsProfileAvailable(SlugcatId id)
        {
            bool available;
            if (profileAvailable.TryGetValue(id, out available)) return available;
            string missing;
            available = !catalog.IsEmpty &&
                SlugcatGraphicsProfiles.Get(id).IsAvailable(catalog, out missing);
            profileAvailable[id] = available;
            return available;
        }

        private static SlugcatId ParseSlugcat(string name)
        {
            SlugcatId id;
            return Enum.TryParse(name, true, out id) ? id : SlugcatId.White;
        }
    }
}
