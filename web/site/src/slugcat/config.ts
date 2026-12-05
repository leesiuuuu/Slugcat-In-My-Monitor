import type { SlugcatApi } from "./runtime";

/** Same format as the desktop app's %LOCALAPPDATA%\SlugcatInMyMonitor\ability-rest.json. */
const ABILITY_REST_URL = "/ability-rest.json";

/**
 * Loads public/ability-rest.json (per-character rest between ability uses)
 * into the simulation. A missing file keeps the built-in 20-45 s; problems
 * are logged to the console, never fatal. Reload the page after editing it.
 */
export async function loadAbilityRestConfig(api: SlugcatApi): Promise<void> {
  const response = await fetch(ABILITY_REST_URL, { cache: "no-store" }).catch(() => null);
  if (!response?.ok) return;
  let config: unknown;
  try {
    config = await response.json();
  } catch (error) {
    console.warn("ability-rest.json is not valid JSON; using built-in rest times.", error);
    return;
  }
  if (typeof config !== "object" || config === null) return;
  for (const [key, value] of Object.entries(config)) {
    const range = value as { minSeconds?: unknown; maxSeconds?: unknown } | null;
    if (typeof range?.minSeconds !== "number" || typeof range?.maxSeconds !== "number") {
      console.warn(`ability-rest.json: "${key}" needs { "minSeconds": number, "maxSeconds": number }.`);
      continue;
    }
    if (!api.SetAbilityRest(key, range.minSeconds, range.maxSeconds))
      console.warn(`ability-rest.json: unknown character "${key}".`);
  }
}
