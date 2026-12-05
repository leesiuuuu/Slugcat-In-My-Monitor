using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;

namespace RainWorldDesktopPet.RainWorld
{
    /// <summary>
    /// Reader for .simmatlas files written by IngestedAtlasStore (desktop).
    /// Pixel decoding is left to the host (GDI+ on Windows, the browser's image
    /// decoder on the web); this only parses the element list and locates the PNG.
    ///
    /// Layout (little-endian, BinaryWriter):
    ///   char[8]  magic "SIMMATL1"
    ///   string   atlas name (7-bit length-prefixed UTF-8)
    ///   int32    element count
    ///   per element: string name, int32 x4 frame, int32 x4 spriteSource, int32 x2 sourceSize
    ///   int32    PNG byte count, then the PNG bytes
    /// </summary>
    public sealed class SimmAtlasFile
    {
        public const string Magic = "SIMMATL1";

        public string Name;
        /// <summary>Elements in file order (no ".png" aliases).</summary>
        public List<AtlasElement> Elements;
        /// <summary>Byte offset and length of the embedded PNG inside the file.</summary>
        public int PngOffset;
        public int PngLength;

        public static SimmAtlasFile Read(byte[] data, string sourceName)
        {
            if (data == null) throw new ArgumentNullException("data");
            using (MemoryStream stream = new MemoryStream(data, false))
            {
                SimmAtlasFile file = ReadHeader(stream, sourceName);
                if (file.PngOffset + (long)file.PngLength > data.Length)
                    throw new InvalidDataException("Ingested atlas PNG is truncated: " + sourceName);
                return file;
            }
        }

        /// <summary>Reads everything up to the PNG; the stream is left at the PNG's first byte.</summary>
        public static SimmAtlasFile ReadHeader(Stream input, string sourceName)
        {
            using (BinaryReader reader = new BinaryReader(input, Encoding.UTF8, true))
            {
                string magic = new string(reader.ReadChars(Magic.Length));
                if (magic != Magic)
                    throw new InvalidDataException("Not an ingested atlas: " + sourceName);
                SimmAtlasFile file = new SimmAtlasFile();
                file.Name = reader.ReadString();
                int count = reader.ReadInt32();
                if (count < 0 || count > 100000)
                    throw new InvalidDataException("Invalid element count in " + sourceName);
                file.Elements = new List<AtlasElement>(count);
                for (int i = 0; i < count; i++)
                {
                    AtlasElement element = new AtlasElement();
                    element.Name = reader.ReadString();
                    element.Frame = ReadRectangle(reader);
                    element.SpriteSource = ReadRectangle(reader);
                    element.SourceSize = new Size(reader.ReadInt32(), reader.ReadInt32());
                    file.Elements.Add(element);
                }
                file.PngLength = reader.ReadInt32();
                if (file.PngLength <= 0)
                    throw new InvalidDataException("Ingested atlas has no image: " + sourceName);
                file.PngOffset = checked((int)input.Position);
                return file;
            }
        }

        /// <summary>Elements keyed by name, plus the "Foo" alias for "Foo.png" (RainWorldAtlasLoader rule).</summary>
        public Dictionary<string, AtlasElement> BuildElementMap()
        {
            Dictionary<string, AtlasElement> map =
                new Dictionary<string, AtlasElement>(Elements.Count * 2, StringComparer.OrdinalIgnoreCase);
            foreach (AtlasElement element in Elements)
            {
                map[element.Name] = element;
                if (element.Name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    map[element.Name.Substring(0, element.Name.Length - 4)] = element;
            }
            return map;
        }

        private static Rectangle ReadRectangle(BinaryReader reader)
        {
            return new Rectangle(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
        }
    }
}
