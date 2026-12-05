using System;
using System.Collections.Generic;
using RainWorldDesktopPet.Creature;

namespace RainWorldDesktopPet.Core
{
    /// <summary>
    /// How long a pet rests after using its ability (explosive jump, tongue
    /// shot, spear throw) before it chooses to use it again, per character.
    /// Each rest is a random value between the minimum and maximum seconds,
    /// scaled slightly by the pet's personality. 0/0 disables resting.
    ///
    /// Hosts fill this from a config file: the desktop app reads
    /// %LOCALAPPDATA%\SlugcatInMyMonitor\ability-rest.json, the web page
    /// public/ability-rest.json. Format (every entry optional):
    /// <code>
    /// {
    ///   "default":     { "minSeconds": 20, "maxSeconds": 45 },
    ///   "artificer":   { "minSeconds": 20, "maxSeconds": 45 },
    ///   "saint":       { "minSeconds": 30, "maxSeconds": 60 },
    ///   "spearmaster": { "minSeconds": 10, "maxSeconds": 25 }
    /// }
    /// </code>
    /// Character keys accept the same names as --slugcat (artificer, saint,
    /// spearmaster, white/survivor, ...). Characters without an entry use "default".
    /// </summary>
    public static class AbilityRestConfig
    {
        public const double BuiltInMinimumSeconds = 20.0;
        public const double BuiltInMaximumSeconds = 45.0;

        private sealed class Range
        {
            public double Minimum;
            public double Maximum;
        }

        private static readonly object sync = new object();
        private static readonly Range defaults = new Range
        {
            Minimum = BuiltInMinimumSeconds,
            Maximum = BuiltInMaximumSeconds
        };
        private static readonly Dictionary<SlugcatId, Range> overrides = new Dictionary<SlugcatId, Range>();

        /// <summary>The rest used by characters without their own entry.</summary>
        public static double DefaultMinimumSeconds
        {
            get { lock (sync) return defaults.Minimum; }
        }

        public static double DefaultMaximumSeconds
        {
            get { lock (sync) return defaults.Maximum; }
        }

        public static void SetDefault(double minimumSeconds, double maximumSeconds)
        {
            lock (sync) Assign(defaults, minimumSeconds, maximumSeconds);
        }

        public static void Set(SlugcatId id, double minimumSeconds, double maximumSeconds)
        {
            Range range = new Range();
            Assign(range, minimumSeconds, maximumSeconds);
            lock (sync) overrides[id] = range;
        }

        /// <summary>
        /// Applies one config entry by key ("default" or a character name).
        /// Returns false for an unknown key, which callers should report.
        /// </summary>
        public static bool TrySet(string key, double minimumSeconds, double maximumSeconds)
        {
            if (string.Equals((key ?? string.Empty).Trim(), "default", StringComparison.OrdinalIgnoreCase))
            {
                SetDefault(minimumSeconds, maximumSeconds);
                return true;
            }
            SlugcatId id;
            if (!SlugcatProfiles.TryParse((key ?? string.Empty).Trim(), out id)) return false;
            Set(id, minimumSeconds, maximumSeconds);
            return true;
        }

        public static void Get(SlugcatId id, out double minimumSeconds, out double maximumSeconds)
        {
            lock (sync)
            {
                Range range;
                if (!overrides.TryGetValue(id, out range)) range = defaults;
                minimumSeconds = range.Minimum;
                maximumSeconds = range.Maximum;
            }
        }

        /// <summary>Back to the built-in 20-45 s for every character.</summary>
        public static void Reset()
        {
            lock (sync)
            {
                overrides.Clear();
                defaults.Minimum = BuiltInMinimumSeconds;
                defaults.Maximum = BuiltInMaximumSeconds;
            }
        }

        private static void Assign(Range range, double minimum, double maximum)
        {
            if (double.IsNaN(minimum) || double.IsInfinity(minimum)) minimum = 0.0;
            if (double.IsNaN(maximum) || double.IsInfinity(maximum)) maximum = minimum;
            range.Minimum = Math.Max(0.0, minimum);
            range.Maximum = Math.Max(range.Minimum, maximum);
        }
    }
}
