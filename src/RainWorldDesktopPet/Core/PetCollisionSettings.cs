using System;
using System.IO;
using System.Text;

namespace RainWorldDesktopPet.Core
{
    /// <summary>Saved "Slugcats collide with each other" setting (off by default).</summary>
    public static class PetCollisionSettings
    {
        public const bool Default = false;

        private static readonly string SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SlugcatInMyMonitor", "pet-collision.txt");
        private static bool loaded;
        private static bool current;

        public static bool Current
        {
            get
            {
                EnsureLoaded();
                return current;
            }
        }

        public static void Set(bool value)
        {
            current = value;
            loaded = true;
            try
            {
                string directory = Path.GetDirectoryName(SettingsPath);
                if (!Directory.Exists(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(SettingsPath, value ? "true" : "false", Encoding.UTF8);
            }
            catch (Exception)
            {
                // A read-only settings directory must not break the setting for this run.
            }
        }

        private static void EnsureLoaded()
        {
            if (loaded) return;
            loaded = true;
            current = Default;
            try
            {
                bool parsed;
                if (File.Exists(SettingsPath) &&
                    bool.TryParse(File.ReadAllText(SettingsPath).Trim(), out parsed))
                    current = parsed;
            }
            catch (Exception)
            {
                current = Default;
            }
        }
    }
}
