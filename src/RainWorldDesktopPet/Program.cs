using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using RainWorldDesktopPet.Core;
using RainWorldDesktopPet.Desktop;
using RainWorldDesktopPet.RainWorld;
using RainWorldDesktopPet.UI;
using RainWorldDesktopPet.Creature;

namespace RainWorldDesktopPet
{
    internal static class Program
    {
        private static readonly string ErrorLogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SlugcatInMyMonitor", "errors.log");

        [STAThread]
        private static void Main(string[] args)
        {
            bool ownsMutex;
            using (Mutex mutex = new Mutex(true, "Local\\SlugcatInMyMonitor", out ownsMutex))
            {
                if (!ownsMutex) return;
                NativeMethods.EnableDpiAwareness();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs eventArgs)
                {
                    LogException(eventArgs.Exception);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs eventArgs)
                {
                    LogException(eventArgs.ExceptionObject as Exception ?? new Exception(
                        "Unknown unhandled error"));
                };

                // Per-character ability rest times (see AbilityRestConfig).
                AbilityRestConfigFile.Load(delegate(string problem)
                {
                    LogException(new InvalidDataException(problem));
                });

                string explicitPath = ReadOption(args, "--rain-world");
                RainWorldLocator locator = new RainWorldLocator();
                RainWorldInstallation installation = locator.Locate(explicitPath);
                // With ingested atlases compiled in, the pet can run without the
                // game; only sound and Workshop mods (DMS, Push To Meow) need it.
                if (installation == null && !IngestedAtlasStore.IsAvailable)
                {
                    installation = AskForInstallation(locator);
                    if (installation == null) return;
                }

                bool debug = HasFlag(args, "--debug");
                string slugcatOption = ReadOption(args, "--slugcat");
                SlugcatId selectedSlugcat = ReadSlugcat(slugcatOption);
                string dmsSkin = ReadOption(args, "--dms-skin");
                NativeMethods.ConfigureInteractiveProcessPowerPolicy();
                bool highResolutionTimer = NativeMethods.BeginHighResolutionTimer();
                try
                {
                    Application.Run(new LayeredOverlayWindow(installation, debug,
                        selectedSlugcat, dmsSkin, !string.IsNullOrWhiteSpace(slugcatOption)));
                }
                finally
                {
                    if (highResolutionTimer) NativeMethods.EndHighResolutionTimer();
                }
            }
        }

        private static RainWorldInstallation AskForInstallation(RainWorldLocator locator)
        {
            MessageBox.Show(
                "The Rain World installation could not be found automatically. Select the folder that contains RainWorld.exe in the next window.",
                "Slugcat in My Monitor", MessageBoxButtons.OK, MessageBoxIcon.Information);
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Select the Rain World installation folder.";
                dialog.ShowNewFolderButton = false;
                if (dialog.ShowDialog() != DialogResult.OK) return null;
                if (!locator.IsValid(dialog.SelectedPath))
                {
                    MessageBox.Show("RainWorld.exe and RainWorld_Data were not found in the selected folder.",
                        "Invalid Rain World installation folder",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return null;
                }
                return locator.Locate(dialog.SelectedPath);
            }
        }

        private static string ReadOption(string[] args, string name)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))
                    return args[i].Substring(name.Length + 1).Trim('"');
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    return args[i + 1];
            }
            return null;
        }

        private static bool HasFlag(string[] args, string name)
        {
            for (int i = 0; i < args.Length; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static SlugcatId ReadSlugcat(string value)
        {
            SlugcatId result;
            return !string.IsNullOrWhiteSpace(value) && SlugcatProfiles.TryParse(value, out result)
                ? result : SlugcatId.White;
        }

        public static void LogException(Exception exception)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ErrorLogPath));
                File.AppendAllText(ErrorLogPath, DateTime.Now.ToString("u") + Environment.NewLine + exception + Environment.NewLine + Environment.NewLine);
            }
            catch (Exception)
            {
            }
        }
    }
}
