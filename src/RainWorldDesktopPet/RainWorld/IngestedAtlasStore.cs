using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;

namespace RainWorldDesktopPet.RainWorld
{
    /// <summary>
    /// Pre-extracted ("ingested") player atlases that are compiled into the exe.
    ///
    /// Ingestion runs once against a local Rain World install: it uses the normal
    /// Unity parser to pull each atlas out of resources.assets, then writes one
    /// .simmatlas file per atlas. The project embeds every file in
    /// assets\ingested\ as a manifest resource, so at runtime the sprites load
    /// with no Unity parsing, no DXT decoding, no JSON, and no game install.
    ///
    /// .simmatlas layout (little-endian, via BinaryWriter):
    ///   char[8]  magic "SIMMATL1"
    ///   string   atlas name (BinaryWriter length-prefixed UTF-8)
    ///   int32    element count
    ///   per element:
    ///     string name
    ///     int32 x4 frame         (x, y, w, h) in atlas pixels, top-left origin
    ///     int32 x4 spriteSource  (x, y, w, h) trim offset inside the source size
    ///     int32 x2 sourceSize    (w, h) untrimmed sprite size
    ///   int32    PNG byte count
    ///   byte[]   PNG image (lossless 32-bit ARGB)
    /// </summary>
    public static class IngestedAtlasStore
    {
        // Load order matters: later atlases override earlier ones in RainWorldAtlasSet,
        // matching the original provider (base atlas first, More Slugcats second).
        public static readonly string[] AtlasNames = { "rainWorld", "rainworldmsc" };

        private const string Magic = "SIMMATL1";
        private const string FileExtension = ".simmatlas";
        private const string ResourcePrefix = "Ingested.";

        // ---------------------------------------------------------------- ingest

        /// <summary>
        /// Extracts the player atlases from <paramref name="installation"/> and writes
        /// them to <paramref name="outputDirectory"/>. Returns a short report.
        /// The base atlas is required; the More Slugcats atlas is optional.
        /// </summary>
        public static string Ingest(RainWorldInstallation installation, string outputDirectory)
        {
            if (installation == null) throw new ArgumentNullException("installation");
            if (string.IsNullOrWhiteSpace(outputDirectory)) throw new ArgumentNullException("outputDirectory");
            Directory.CreateDirectory(outputDirectory);

            StringBuilder report = new StringBuilder();
            using (UnitySerializedFileReader reader = new UnitySerializedFileReader(installation.ResourcesAssetsPath))
            {
                for (int i = 0; i < AtlasNames.Length; i++)
                {
                    string name = AtlasNames[i];
                    bool required = i == 0;
                    UnityTextAssetInfo metadata;
                    UnityTexture2DInfo texture;
                    if (!reader.TryReadTextAsset(name, out metadata) || !reader.TryReadTexture2D(name, out texture))
                    {
                        if (required)
                            throw new InvalidDataException("resources.assets has no complete '" + name + "' atlas.");
                        report.AppendLine(name + ": not present in this install, skipped.");
                        continue;
                    }

                    // Same steps the runtime parser does: raw texture bytes -> DXT/RGBA
                    // decode -> Bitmap, and JSON -> validated element rectangles.
                    Bitmap bitmap = DxtDecoder.DecodeTexture(texture, reader.ReadTextureData(texture));
                    using (RainWorldAtlas atlas = RainWorldAtlasLoader.LoadFromMemory(name, bitmap, metadata.Text))
                    {
                        string path = Path.Combine(outputDirectory, name + FileExtension);
                        int count;
                        using (FileStream file = File.Create(path))
                            count = Write(file, name, atlas);
                        report.AppendLine(name + ": " + atlas.Image.Width + "x" + atlas.Image.Height + ", " +
                            count + " sprites -> " + path + " (" + new FileInfo(path).Length + " bytes)");
                    }
                }
            }
            return report.ToString();
        }

        private static int Write(Stream output, string name, RainWorldAtlas atlas)
        {
            // The parsed dictionary holds each frame under both "Foo.png" and "Foo"
            // when the source key had an extension. Store each element once and
            // rebuild that alias on load.
            List<AtlasElement> unique = new List<AtlasElement>();
            HashSet<AtlasElement> seen = new HashSet<AtlasElement>();
            foreach (AtlasElement element in atlas.Elements.Values)
                if (seen.Add(element)) unique.Add(element);
            unique.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));

            using (BinaryWriter writer = new BinaryWriter(output, Encoding.UTF8, true))
            {
                writer.Write(Magic.ToCharArray());
                writer.Write(name);
                writer.Write(unique.Count);
                foreach (AtlasElement element in unique)
                {
                    writer.Write(element.Name);
                    WriteRectangle(writer, element.Frame);
                    WriteRectangle(writer, element.SpriteSource);
                    writer.Write(element.SourceSize.Width);
                    writer.Write(element.SourceSize.Height);
                }

                byte[] png;
                using (MemoryStream buffer = new MemoryStream())
                {
                    atlas.Image.Save(buffer, ImageFormat.Png);
                    png = buffer.ToArray();
                }
                writer.Write(png.Length);
                writer.Write(png);
            }
            return unique.Count;
        }

        private static void WriteRectangle(BinaryWriter writer, Rectangle value)
        {
            writer.Write(value.X);
            writer.Write(value.Y);
            writer.Write(value.Width);
            writer.Write(value.Height);
        }

        // ------------------------------------------------------------------ load

        /// <summary>True when this build has at least the base atlas embedded.</summary>
        public static bool IsAvailable
        {
            get { return ResourceExists(AtlasNames[0]); }
        }

        /// <summary>True when the More Slugcats atlas was ingested (needed for Slugpup).</summary>
        public static bool HasMoreSlugcats
        {
            get { return ResourceExists("rainworldmsc"); }
        }

        /// <summary>
        /// Loads every embedded atlas into a new set, or returns null when this
        /// build was compiled without ingested assets.
        /// </summary>
        public static RainWorldAtlasSet TryLoad()
        {
            if (!IsAvailable) return null;
            RainWorldAtlasSet set = new RainWorldAtlasSet();
            try
            {
                foreach (string name in AtlasNames)
                {
                    using (Stream stream = OpenResource(name))
                    {
                        if (stream == null) continue;
                        set.Add(Read(stream, name));
                    }
                }
                return set;
            }
            catch
            {
                set.Dispose();
                throw;
            }
        }

        internal static RainWorldAtlas Read(Stream input, string sourceName)
        {
            using (BinaryReader reader = new BinaryReader(input, Encoding.UTF8, true))
            {
                string magic = new string(reader.ReadChars(Magic.Length));
                if (magic != Magic)
                    throw new InvalidDataException("Not an ingested atlas: " + sourceName);
                string name = reader.ReadString();

                int count = reader.ReadInt32();
                Dictionary<string, AtlasElement> elements =
                    new Dictionary<string, AtlasElement>(count * 2, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < count; i++)
                {
                    AtlasElement element = new AtlasElement();
                    element.Name = reader.ReadString();
                    element.Frame = ReadRectangle(reader);
                    element.SpriteSource = ReadRectangle(reader);
                    element.SourceSize = new Size(reader.ReadInt32(), reader.ReadInt32());
                    elements[element.Name] = element;
                    // Same alias rule as RainWorldAtlasLoader.ParseElements.
                    if (element.Name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                        elements[element.Name.Substring(0, element.Name.Length - 4)] = element;
                }

                byte[] png = reader.ReadBytes(reader.ReadInt32());
                Bitmap image;
                using (MemoryStream pngStream = new MemoryStream(png, false))
                using (Bitmap decoded = new Bitmap(pngStream))
                {
                    // GDI+ keeps the stream alive behind a Bitmap made from it, so
                    // detach by copying the pixels into a new bitmap.
                    image = CopyPixels(decoded);
                }
                // "#name" suffix matches the Unity path's "resources.assets#name".
                return new RainWorldAtlas("ingested#" + name, image, elements);
            }
        }

        // Raw byte copy. new Bitmap(Image) would redraw through GDI+, which
        // premultiplies alpha and shifts semi-transparent RGB values by 1.
        private static Bitmap CopyPixels(Bitmap source)
        {
            Rectangle bounds = new Rectangle(Point.Empty, source.Size);
            Bitmap copy = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
            BitmapData from = source.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                BitmapData to = copy.LockBits(bounds, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    byte[] row = new byte[source.Width * 4];
                    for (int y = 0; y < source.Height; y++)
                    {
                        System.Runtime.InteropServices.Marshal.Copy(
                            IntPtr.Add(from.Scan0, y * from.Stride), row, 0, row.Length);
                        System.Runtime.InteropServices.Marshal.Copy(
                            row, 0, IntPtr.Add(to.Scan0, y * to.Stride), row.Length);
                    }
                }
                finally { copy.UnlockBits(to); }
            }
            catch
            {
                copy.Dispose();
                throw;
            }
            finally { source.UnlockBits(from); }
            return copy;
        }

        private static Rectangle ReadRectangle(BinaryReader reader)
        {
            return new Rectangle(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
        }

        private static bool ResourceExists(string atlasName)
        {
            return typeof(IngestedAtlasStore).Assembly.GetManifestResourceInfo(
                ResourcePrefix + atlasName + FileExtension) != null;
        }

        private static Stream OpenResource(string atlasName)
        {
            return typeof(IngestedAtlasStore).Assembly.GetManifestResourceStream(
                ResourcePrefix + atlasName + FileExtension);
        }
    }
}
