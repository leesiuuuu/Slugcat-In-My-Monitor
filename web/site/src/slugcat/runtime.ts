// Loads the .NET WebAssembly runtime and the C# simulation from
// public/slugcat/_framework (built by `npm run wasm`).

/** C# API in web/SlugcatWasm/SlugcatWeb.cs. Positions are viewport CSS pixels. */
export interface SlugcatApi {
  /** Parses a .simmatlas file; returns [atlasIndex, pngOffset, pngLength]. */
  RegisterAtlas(file: Uint8Array, name: string): ArrayLike<number>;
  Initialize(width: number, height: number): void;
  SetViewport(width: number, height: number): void;
  /** Spawns a Slugcat with its hips at (x, y); returns its id, or 0 if MAX_PETS are active. */
  AddPet(slugcat: string, x: number, y: number, seed: number): number;
  RemovePet(id: number): void;
  /** Whether Slugcats bump into each other (off by default). */
  SetPetCollision(enabled: boolean): void;
  /** One ability-rest entry ("default" or a character); false for an unknown key. */
  SetAbilityRest(key: string, minSeconds: number, maxSeconds: number): boolean;
  SetSlugcat(id: number, slugcat: string): void;
  /** "Small" | "Normal" | "Large" */
  SetSize(id: number, size: string): void;
  /** True when the Slugpup sprites (More Slugcats atlas) are loaded. */
  CanUsePup(): boolean;
  /** Slugpup look on/off; ignored when CanUsePup() is false. */
  SetPup(id: number, pup: boolean): void;
  /** Flat [id, x, y, width, height, ...], front to back. */
  SetElements(data: number[]): void;
  SetPointer(x: number, y: number, left: boolean, right: boolean, pressedSinceLastFrame: boolean): void;
  PointerDown(x: number, y: number): boolean;
  PointerUp(): void;
  /** Advances the simulation; returns draw commands (see renderer.ts). */
  Frame(elapsedSeconds: number, nowSeconds: number): ArrayLike<number>;
  /** [centerX, centerY, standingOnElementId, isGrabbed]; empty for an unknown id. */
  GetPetState(id: number): ArrayLike<number>;
}

/** SlugcatWeb.MaximumPets: same limit as the desktop app. */
export const MAX_PETS = 8;

const FRAMEWORK_URL = "/slugcat/_framework/dotnet.js";

interface DotnetModule {
  dotnet: {
    create(): Promise<{
      getAssemblyExports(assembly: string): Promise<{ SlugcatWasm: { SlugcatWeb: SlugcatApi } }>;
      getConfig(): { mainAssemblyName: string };
    }>;
  };
}

let loading: Promise<SlugcatApi> | null = null;

/** Starts the runtime once per page; later calls share the same instance. */
export function loadSlugcatRuntime(): Promise<SlugcatApi> {
  if (!loading) {
    loading = (async () => {
      // webpackIgnore: load the file from /public at runtime instead of bundling it.
      const { dotnet } = (await import(/* webpackIgnore: true */ FRAMEWORK_URL)) as DotnetModule;
      const runtime = await dotnet.create();
      const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
      return exports.SlugcatWasm.SlugcatWeb;
    })();
    loading.catch(() => {
      loading = null; // allow a retry after a failed load
    });
  }
  return loading;
}
