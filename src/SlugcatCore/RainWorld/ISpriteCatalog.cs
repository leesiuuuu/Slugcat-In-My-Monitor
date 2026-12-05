namespace RainWorldDesktopPet.RainWorld
{
    /// <summary>
    /// Sprite metadata lookup for the pose/animation code, which needs to know
    /// whether a sprite exists and how big it is, but never touches pixels. The
    /// Windows app implements it with RainWorldAtlasSet (GDI+ bitmaps); a browser
    /// host implements it from the same atlas data loaded in JavaScript.
    /// </summary>
    public interface ISpriteCatalog
    {
        bool TryGetElement(string name, out AtlasElement element);
    }
}
