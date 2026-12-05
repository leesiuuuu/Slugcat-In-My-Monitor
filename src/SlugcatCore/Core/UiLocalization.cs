using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace RainWorldDesktopPet.Core
{
    public enum UiLanguage
    {
        Korean,
        English
    }

    public static class UiLocalization
    {
        private static readonly string SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SlugcatInMyMonitor", "language.txt");
        private static bool loaded;
        private static UiLanguage current;

        public static UiLanguage Current
        {
            get
            {
                EnsureLoaded();
                return current;
            }
        }

        // Raised after SetLanguage so hosts can re-translate open UI.
        public static event Action<UiLanguage> LanguageChanged;

        public static string Text(string korean, string english)
        {
            return Current == UiLanguage.Korean
                ? NormalizeKoreanText(korean)
                : NormalizeEnglishText(english);
        }

        private static string NormalizeKoreanText(string value)
        {
            if (string.IsNullOrEmpty(value)) return value;
            switch (value)
            {
                case "Survivor — 생존자": return "생존자";
                case "Monk — 수도승": return "수도승";
                case "Hunter — 사냥꾼": return "사냥꾼";
                case "Gourmand — 대식가": return "대식가";
                case "Artificer — 기술병": return "기술병";
                case "SpearMaster — 창술가": return "창술가";
                case "Rivulet — 물살이": return "물살이";
                case "Saint — 성자": return "성자";
                case "캐릭터와 능력": return "캐릭터";
                default: return value;
            }
        }

        private static string NormalizeEnglishText(string value)
        {
            if (string.IsNullOrEmpty(value)) return value;
            switch (value)
            {
                case "Character and Ability": return "Character";
                default: return value;
            }
        }

        public static void SetLanguage(UiLanguage language)
        {
            current = language;
            loaded = true;
            try
            {
                string directory = Path.GetDirectoryName(SettingsPath);
                if (!Directory.Exists(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(SettingsPath,
                    language == UiLanguage.Korean ? "ko" : "en", Encoding.UTF8);
            }
            catch (Exception)
            {
                // A read-only settings directory must not prevent the app from running.
            }

            Action<UiLanguage> handler = LanguageChanged;
            if (handler != null) handler(language);
        }

        private static void EnsureLoaded()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                if (File.Exists(SettingsPath))
                {
                    string value = File.ReadAllText(SettingsPath).Trim();
                    if (string.Equals(value, "ko", StringComparison.OrdinalIgnoreCase))
                    {
                        current = UiLanguage.Korean;
                        return;
                    }
                    if (string.Equals(value, "en", StringComparison.OrdinalIgnoreCase))
                    {
                        current = UiLanguage.English;
                        return;
                    }
                }
            }
            catch (Exception)
            {
            }

            current = string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName,
                "ko", StringComparison.OrdinalIgnoreCase)
                ? UiLanguage.Korean : UiLanguage.English;
        }
    }
}
