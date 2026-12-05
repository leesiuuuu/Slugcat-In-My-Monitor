using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace RainWorldDesktopPet.Core
{
    /// <summary>
    /// Loads %LOCALAPPDATA%\SlugcatInMyMonitor\ability-rest.json into
    /// AbilityRestConfig at startup (restart the app after editing it). When the
    /// file does not exist, a starter file with the built-in values is written
    /// so there is something to edit. Problems are reported, never fatal.
    /// </summary>
    internal static class AbilityRestConfigFile
    {
        public static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SlugcatInMyMonitor", "ability-rest.json");

        private static readonly string StarterFile =
            "{\r\n" +
            "  \"default\":     { \"minSeconds\": 20, \"maxSeconds\": 45 },\r\n" +
            "  \"artificer\":   { \"minSeconds\": 20, \"maxSeconds\": 45 },\r\n" +
            "  \"saint\":       { \"minSeconds\": 20, \"maxSeconds\": 45 },\r\n" +
            "  \"spearmaster\": { \"minSeconds\": 20, \"maxSeconds\": 45 }\r\n" +
            "}\r\n";

        /// <param name="report">Receives a message for each problem found.</param>
        public static void Load(Action<string> report)
        {
            try
            {
                if (!File.Exists(FilePath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    File.WriteAllText(FilePath, StarterFile, new UTF8Encoding(false));
                }
                Apply(File.ReadAllText(FilePath), report);
            }
            catch (Exception exception)
            {
                report("Could not read " + FilePath + ": " + exception.Message +
                    " Using the built-in ability rest times.");
            }
        }

        /// <summary>Applies config JSON to AbilityRestConfig; returns the number of entries applied.</summary>
        public static int Apply(string json, Action<string> report)
        {
            Dictionary<string, object> root = new JavaScriptSerializer().DeserializeObject(json)
                as Dictionary<string, object>;
            if (root == null) throw new InvalidDataException("The file must contain a JSON object.");
            int applied = 0;
            foreach (KeyValuePair<string, object> entry in root)
            {
                Dictionary<string, object> range = entry.Value as Dictionary<string, object>;
                double minimum;
                double maximum;
                if (range == null || !TryRead(range, "minSeconds", out minimum) ||
                    !TryRead(range, "maxSeconds", out maximum))
                {
                    report("ability-rest.json: \"" + entry.Key +
                        "\" needs { \"minSeconds\": number, \"maxSeconds\": number }.");
                    continue;
                }
                if (!AbilityRestConfig.TrySet(entry.Key, minimum, maximum))
                {
                    report("ability-rest.json: unknown character \"" + entry.Key +
                        "\". Use default, artificer, saint, spearmaster, ...");
                    continue;
                }
                applied++;
            }
            return applied;
        }

        private static bool TryRead(Dictionary<string, object> range, string key, out double value)
        {
            value = 0.0;
            object raw;
            if (!range.TryGetValue(key, out raw) || raw == null) return false;
            try
            {
                value = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
