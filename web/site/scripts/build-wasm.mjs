// Publishes web/SlugcatWasm (the C# simulation compiled to WebAssembly) and
// copies what the page needs into public/slugcat/:
//   public/slugcat/_framework/  .NET runtime + compiled simulation (dotnet.js entry)
//   public/slugcat/atlas/       ingested sprite atlases (*.simmatlas), if present
//
//   node scripts/build-wasm.mjs               always rebuild
//   node scripts/build-wasm.mjs --if-missing  only if public/slugcat is missing
//
// public/slugcat/ is generated and git-ignored (it contains Rain World art).
import { execFileSync } from "node:child_process";
import { cpSync, existsSync, mkdirSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const site = resolve(dirname(fileURLToPath(import.meta.url)), "..");
const repo = resolve(site, "..", "..");
const project = join(repo, "web", "SlugcatWasm", "SlugcatWasm.csproj");
const publishDir = join(repo, "web", "SlugcatWasm", "bin", "publish");
const ingested = join(repo, "assets", "ingested");
const target = join(site, "public", "slugcat");

if (process.argv.includes("--if-missing") && existsSync(join(target, "_framework", "dotnet.js"))) {
  console.log("[wasm] public/slugcat is up to date enough; run `npm run wasm` to rebuild.");
  process.exit(0);
}

console.log("[wasm] dotnet publish SlugcatWasm (Release)...");
execFileSync("dotnet", ["publish", project, "-c", "Release", "-o", publishDir, "-nologo", "-v", "q"], {
  stdio: "inherit",
});

rmSync(target, { recursive: true, force: true });
mkdirSync(join(target, "atlas"), { recursive: true });
cpSync(join(publishDir, "wwwroot", "_framework"), join(target, "_framework"), { recursive: true });

// Load order matters: later atlases override earlier ones (base, then More Slugcats).
const preferredOrder = ["rainWorld.simmatlas", "rainworldmsc.simmatlas"];
const atlases = (existsSync(ingested) ? readdirSync(ingested).filter((f) => f.endsWith(".simmatlas")) : [])
  .sort((a, b) => rank(a) - rank(b) || a.localeCompare(b));
for (const file of atlases) cpSync(join(ingested, file), join(target, "atlas", file));
writeFileSync(join(target, "atlas", "index.json"), JSON.stringify(atlases, null, 2));

function rank(file) {
  const index = preferredOrder.indexOf(file);
  return index < 0 ? preferredOrder.length : index;
}
if (atlases.length === 0) {
  console.warn("[wasm] No ingested atlases found; the Slugcat will be drawn procedurally.");
  console.warn("[wasm] Run tools/ingest-atlases.ps1 once, then `npm run wasm`.");
}
console.log(`[wasm] Done: runtime + ${atlases.length} atlas file(s) in public/slugcat/.`);
