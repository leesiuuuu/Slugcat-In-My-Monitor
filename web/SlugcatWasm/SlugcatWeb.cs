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
        /// <summary>Same limit as the desktop app.</summary>
        public const int MaximumPets = 8;

        // Draw/update order (oldest first) plus stable ids for the page.
        private static readonly List<PetSimulation> pets = new List<PetSimulation>();
        private static readonly Dictionary<int, PetSimulation> petsById = new Dictionary<int, PetSimulation>();
        private static int nextPetId = 1;
        private static int spawnCount;
        private static readonly PetCollisionGroup petCollisions = new PetCollisionGroup();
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
            petsById.Clear();
            petCollisions.Clear();
            spawnCount = 0;
            grabbed = null;
        }

        [JSExport]
        public static void SetViewport(int width, int height)
        {
            if (environment.SetViewport(width, height)) needsFullRefresh = true;
        }

        /// <summary>
        /// Spawns a Slugcat with its hips at (x, y). Returns its id (stable until
        /// RemovePet), or 0 when MaximumPets are already active.
        /// </summary>
        /// <param name="slugcat">white, yellow, red, gourmand, artificer, spearmaster, rivulet, saint</param>
        /// <param name="seed">Personality/decision seed; vary it so pets act independently.</param>
        [JSExport]
        public static int AddPet(string slugcat, double x, double y, int seed)
        {
            if (pets.Count >= MaximumPets) return 0;
            PetSimulation pet = new PetSimulation(world,
                DesktopWorldTransform.ToSimulation(new Vec2(x, y)),
                ParseSlugcat(slugcat), seed, spawnCount++, catalog.IsEmpty ? null : catalog);
            pet.Mouse.ApplySample(pointer, false, false, false, false, SimulationConstants.LogicStepSeconds);
            int id = nextPetId++;
            pets.Add(pet);
            petsById.Add(id, pet);
            petCollisions.Add(pet);
            return id;
        }

        /// <summary>
        /// One ability-rest config entry ("default" or a character name such as
        /// artificer, saint, spearmaster). Returns false for an unknown key.
        /// </summary>
        [JSExport]
        public static bool SetAbilityRest(string key, double minSeconds, double maxSeconds)
        {
            return AbilityRestConfig.TrySet(key, minSeconds, maxSeconds);
        }

        /// <summary>Whether Slugcats bump into each other (off by default).</summary>
        [JSExport]
        public static void SetPetCollision(bool enabled)
        {
            petCollisions.Enabled = enabled;
        }

        [JSExport]
        public static void RemovePet(int id)
        {
            PetSimulation pet;
            if (!petsById.TryGetValue(id, out pet)) return;
            if (grabbed == pet) grabbed = null;
            pets.Remove(pet);
            petsById.Remove(id);
            petCollisions.Remove(pet);
        }

        [JSExport]
        public static void SetSlugcat(int id, string slugcat)
        {
            PetSimulation pet;
            if (petsById.TryGetValue(id, out pet)) pet.SetSelectedSlugcat(ParseSlugcat(slugcat));
        }

        /// <summary>
        /// True when the Slugpup sprites (More Slugcats atlas) are registered,
        /// which SetPup needs. Same rule as the desktop Slugpup checkbox.
        /// </summary>
        [JSExport]
        public static bool CanUsePup()
        {
            AtlasElement ignored;
            return catalog.TryGetElement("HeadC0", out ignored) &&
                catalog.TryGetElement("PFaceA0", out ignored);
        }

        /// <summary>Slugpup look on or off (appearance only; behavior is unchanged).</summary>
        [JSExport]
        public static void SetPup(int id, bool pup)
        {
            PetSimulation pet;
            if (petsById.TryGetValue(id, out pet)) pet.SetPupAppearance(pup && CanUsePup());
        }

        /// <param name="size">Small, Normal or Large</param>
        [JSExport]
        public static void SetSize(int id, string size)
        {
            PetSimulation pet;
            SlugcatSize value;
            if (petsById.TryGetValue(id, out pet) && Enum.TryParse(size, true, out value))
                pet.SetSize(value);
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
                Slugcat slugcat = pets[i].Slugcat;
                ISpriteCatalog atlas = catalog.IsEmpty ? null : catalog;
                draw.BeginPet(pose);
                // Same order as the desktop renderer: spears behind, body, then
                // Saint's tongue, spears in front and particles.
                SlugcatSpriteComposer.ComposeSpears(slugcat, pose, pose.TimeStacker, false, atlas, draw);
                SlugcatSpriteComposer.ComposeCharacter(pose, IsProfileAvailable(pose.SelectedSlugcat), draw);
                SlugcatSpriteComposer.ComposeAbilityObjects(slugcat, pose, pose.TimeStacker, atlas, draw);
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
        public static double[] GetPetState(int id)
        {
            PetSimulation pet;
            if (!petsById.TryGetValue(id, out pet)) return new double[0];
            Slugcat slugcat = pet.Slugcat;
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
