using System;
using System.Collections.Generic;
using RainWorldDesktopPet.RainWorld;

namespace SlugcatWasm
{
    /// <summary>
    /// Atlas metadata registered from .simmatlas files. Same lookup rules as the
    /// desktop RainWorldAtlasSet: later atlases override earlier ones, names are
    /// case-insensitive, and "Foo" also finds "Foo.png".
    /// </summary>
    internal sealed class WebSpriteCatalog : ISpriteCatalog
    {
        public sealed class Entry
        {
            public int AtlasIndex;
            public AtlasElement Element;
        }

        private readonly Dictionary<string, Entry> entries =
            new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        public int AtlasCount { get; private set; }
        public bool IsEmpty { get { return entries.Count == 0; } }

        /// <returns>The atlas index the browser uses for this atlas's image.</returns>
        public int Add(SimmAtlasFile file)
        {
            int index = AtlasCount++;
            foreach (KeyValuePair<string, AtlasElement> item in file.BuildElementMap())
                entries[item.Key] = new Entry { AtlasIndex = index, Element = item.Value };
            return index;
        }

        public bool TryGet(string name, out Entry entry)
        {
            return entries.TryGetValue(name, out entry) ||
                entries.TryGetValue(name + ".png", out entry);
        }

        public bool TryGetElement(string name, out AtlasElement element)
        {
            Entry entry;
            bool found = TryGet(name, out entry);
            element = found ? entry.Element : null;
            return found;
        }
    }
}
