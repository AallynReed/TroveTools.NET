using log4net;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using TroveTools.NET.Framework;
using TroveTools.NET.Model;

namespace TroveTools.NET.DataAccess
{
    static class RegistrySettings
    {
        private static readonly ILog log = LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private const string TroveKeyName = @"Software\Classes\trove";
        private const string TroveUrlProtocol = @"HKEY_CURRENT_USER\" + TroveKeyName;
        private const string TroveUrlProtocolOpenCommand = TroveUrlProtocol + @"\shell\open\command";
        private const string TroveUrlProtocolValue = "URL: Trove Protocol";
        private const string UrlProtocolValueName = "URL Protocol";
        private const string OpenCommandFormat = "\"{0}\" \"%1\"";

        private const string WindowsRun = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string CurrentUserRun = @"HKEY_CURRENT_USER\" + WindowsRun;
        private const string ProductName = "TroveTools .NET";
        private const string RunCommandFormat = "\"{0}\"";

        private const string WinUninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        private const string WinUninstallSteamTrove = WinUninstall + @"\Steam App 304050";
        private const string GlyphTrove = "Glyph Trove";
        private const string LocationValue = "InstallLocation";

        private const string SteamKey = @"SOFTWARE\Valve\Steam";
        private const string SteamInstallPathValue = "InstallPath";
        private const string SteamPathValue = "SteamPath";
        private const string SteamLibraryFoldersFile = @"steamapps\libraryfolders.vdf";
        private const string SteamTroveCommonPath = @"steamapps\common\Trove";
        private const string TroveGamesPath = @"Games\Trove";

        private const string GlyphSource = "Registry: Glyph";
        private const string SteamSource = "Registry: Steam";

        // Modern libraryfolders.vdf nests each library under a "path" key; the legacy format maps an index directly to a path.
        // Both are anchored to the start of a line: the file lists one key/value pair per line, and without the anchor a
        // numeric *value* (such as the one under "TimeNextStatsReport") reads as an index key and captures the next key as a path.
        private const string VdfQuotedValue = "\"(?<path>(?:[^\"\\\\]|\\\\.)*)\"";
        private static readonly Regex SteamLibraryPathRegex = new Regex("^\\s*\"path\"\\s+" + VdfQuotedValue, RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled);
        private static readonly Regex SteamLegacyLibraryRegex = new Regex("^\\s*\"\\d+\"\\s+" + VdfQuotedValue, RegexOptions.Multiline | RegexOptions.Compiled);

        public static bool RunAtStartup
        {
            get
            {
                bool startup = false;
                try
                {
                    string value = Registry.GetValue(CurrentUserRun, ProductName, string.Empty) as string;
                    if (value == string.Format(RunCommandFormat, ApplicationDetails.LaunchPath)) startup = true;
                }
                catch (Exception ex) { log.Error("Error getting run at startup setting from Windows Registry", ex); }
                return startup;
            }
            set
            {
                try
                {
                    if (value)
                    {
                        log.Info("Registering startup command in Windows Registry");
                        Registry.SetValue(CurrentUserRun, ProductName, string.Format(RunCommandFormat, ApplicationDetails.LaunchPath));
                    }
                    else
                    {
                        log.Info("Removing startup command from Windows Registry");
                        Registry.CurrentUser.OpenSubKey(WindowsRun, true).DeleteValue(ProductName, false);
                    }
                }
                catch (Exception ex) { log.Error("Error setting run at startup setting in Windows Registry", ex); }
            }
        }

        public static bool IsTroveUrlProtocolRegistered
        {
            get
            {
                bool registered = false;
                try
                {
                    string value = Registry.GetValue(TroveUrlProtocol, "", string.Empty) as string;
                    string urlProtocol = Registry.GetValue(TroveUrlProtocol, UrlProtocolValueName, string.Empty) as string;
                    string openCommand = Registry.GetValue(TroveUrlProtocolOpenCommand, "", string.Empty) as string;
                    string troveToolsOpenCommand = string.Format(OpenCommandFormat, ApplicationDetails.AssemblyLocation);

                    if (value == TroveUrlProtocolValue && urlProtocol != null && openCommand == troveToolsOpenCommand) registered = true;
                }
                catch (Exception ex) { log.Error("Error getting Trove URL Protocol settings from Windows Registry", ex); }

                // Re-register for ClickOnce version updates
                if (!registered && SettingsDataProvider.IsTroveUrlProtocolRegistered)
                {
                    RegisterTroveUrlProtocol();
                    registered = true;
                }
                return registered;
            }
        }

        public static void RegisterTroveUrlProtocol()
        {
            try
            {
                log.Info("Registering Trove URL Protocol in Windows Registry");
                string troveToolsOpenCommand = string.Format(OpenCommandFormat, ApplicationDetails.AssemblyLocation);

                // Remove trove protocol for local machine
                try { Registry.LocalMachine.DeleteSubKeyTree(TroveKeyName, false); }
                catch (Exception ex) { log.Warn("Unable to remove local machine trove URL protocol", ex); }

                // Setup trove protocol for current user 
                Registry.SetValue(TroveUrlProtocol, "", TroveUrlProtocolValue);
                Registry.SetValue(TroveUrlProtocol, UrlProtocolValueName, "");
                Registry.SetValue(TroveUrlProtocolOpenCommand, "", troveToolsOpenCommand);
                SettingsDataProvider.IsTroveUrlProtocolRegistered = true;

                log.Info("Registered Trove URL Protocol in Windows Registry");
            }
            catch (Exception ex) { log.Error("Error registering Trove URL Protocol settings in Windows Registry", ex); }
        }

        public static void UnregisterTroveUrlProtocol()
        {
            try
            {
                log.Info("Removing Trove URL Protocol registration from Windows Registry");

                try { Registry.LocalMachine.DeleteSubKeyTree(TroveKeyName, false); }
                catch (Exception ex) { log.Warn("Unable to remove local machine trove URL protocol", ex); }

                Registry.CurrentUser.DeleteSubKeyTree(TroveKeyName, false);
                SettingsDataProvider.IsTroveUrlProtocolRegistered = false;

                log.Info("Removed Trove URL Protocol registration from Windows Registry");
            }
            catch (Exception ex) { log.Error("Error removing Trove URL Protocol registration from Windows Registry", ex); }
        }

        public static void GetTroveLocations(Dictionary<string, string> potentialLocs)
        {
            // Check registry for installation locations using both the standard windows uninstall key and the win 64 uninstall key
            try
            {
                // Check both the local machine and current user hives
                var hives = new RegistryHive[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser };

                // Check both the 32-bit and 64-bit registry views
                var views = new RegistryView[] { RegistryView.Registry32, RegistryView.Registry64 };

                foreach (var hive in hives)
                {
                    foreach (var view in views)
                    {
                        RegistryKey baseKey = null;
                        try { baseKey = RegistryKey.OpenBaseKey(hive, view); }
                        catch (Exception ex) { log.Debug(string.Format("Unable to open registry hive {0} view {1}", hive, view), ex); }
                        if (baseKey == null) continue;

                        using (baseKey)
                        {
                            AddGlyphLocations(baseKey, potentialLocs);
                            AddSteamAppLocations(baseKey, potentialLocs);
                            AddSteamLibraryLocations(baseKey, potentialLocs);
                        }
                    }
                }
            }
            catch (Exception ex) { log.Error("Error getting Trove locations from Windows Registry", ex); }
        }

        /// <summary>
        /// Adds every Glyph install location, covering regional variants such as "Glyph Trove North America".
        /// </summary>
        private static void AddGlyphLocations(RegistryKey baseKey, Dictionary<string, string> potentialLocs)
        {
            try
            {
                using (var uninstallKey = baseKey.OpenSubKey(WinUninstall))
                {
                    if (uninstallKey == null) return;

                    foreach (string troveKey in uninstallKey.GetSubKeyNames().Where(k => k.StartsWith(GlyphTrove, StringComparison.OrdinalIgnoreCase)))
                    {
                        string path = GetRegistryValue(uninstallKey, troveKey, LocationValue, null);
                        if (path.IsStringMissing()) continue;

                        // The key normally points straight at the build folder, but probe below it as well in case it does not
                        potentialLocs.AddIfMissing(path, string.Format("{0} ({1})", troveKey.Replace("Glyph ", ""), GlyphSource));
                        AddTroveInstallRoot(path, GlyphSource, potentialLocs);
                    }
                }
            }
            catch (Exception ex) { log.Warn("Error getting Glyph Trove locations from Windows Registry", ex); }
        }

        /// <summary>
        /// Adds the install location recorded by Steam's uninstall entry for Trove (app 304050).
        /// </summary>
        private static void AddSteamAppLocations(RegistryKey baseKey, Dictionary<string, string> potentialLocs)
        {
            // Steam writes this value empty for some installs, so treat blank the same as absent
            string path = GetRegistryValue(baseKey, WinUninstallSteamTrove, LocationValue, null);
            if (path.IsStringMissing()) return;

            AddTroveInstallRoot(path, SteamSource, potentialLocs);
        }

        /// <summary>
        /// Adds Trove installs found across every Steam library, including libraries on secondary drives.
        /// </summary>
        private static void AddSteamLibraryLocations(RegistryKey baseKey, Dictionary<string, string> potentialLocs)
        {
            try
            {
                string steamRoot = GetRegistryValue(baseKey, SteamKey, SteamInstallPathValue, null);
                if (steamRoot.IsStringMissing()) steamRoot = GetRegistryValue(baseKey, SteamKey, SteamPathValue, null);
                if (steamRoot.IsStringMissing()) return;

                foreach (string library in GetSteamLibraryFolders(steamRoot))
                    AddTroveInstallRoot(Path.Combine(library, SteamTroveCommonPath), SteamSource, potentialLocs);
            }
            catch (Exception ex) { log.Warn("Error getting Steam library Trove locations from Windows Registry", ex); }
        }

        /// <summary>
        /// Returns every Steam library folder: the Steam install itself plus those listed in libraryfolders.vdf.
        /// </summary>
        private static List<string> GetSteamLibraryFolders(string steamRoot)
        {
            var libraries = new List<string>();

            // The default library lives inside the Steam installation itself
            libraries.AddIfMissing(steamRoot);
            try
            {
                string libraryFolders = Path.Combine(steamRoot, SteamLibraryFoldersFile);
                if (!File.Exists(libraryFolders)) return libraries;

                string contents = File.ReadAllText(libraryFolders);
                var matches = SteamLibraryPathRegex.Matches(contents);
                if (matches.Count == 0) matches = SteamLegacyLibraryRegex.Matches(contents);

                foreach (Match match in matches)
                {
                    string library = UnescapeVdfString(match.Groups["path"].Value);
                    if (!library.IsStringMissing()) libraries.AddIfMissing(library);
                }
            }
            catch (Exception ex) { log.Warn(string.Format("Error reading Steam library folders under [{0}]", steamRoot), ex); }
            return libraries;
        }

        private static string UnescapeVdfString(string value)
        {
            return value.Replace("\\\\", "\\").Replace("\\\"", "\"");
        }

        /// <summary>
        /// Adds each build folder (Live, PTS, and any future name) beneath a Trove install root. The build folder
        /// sits either directly under the root or below Games\Trove depending on how the game was installed.
        /// </summary>
        private static void AddTroveInstallRoot(string troveRoot, string source, Dictionary<string, string> potentialLocs)
        {
            if (troveRoot.IsStringMissing()) return;
            try
            {
                // Glyph points straight at the build folder, so there is nothing below it worth probing
                if (TroveExecutable.IsValidLocation(troveRoot))
                {
                    potentialLocs.AddIfMissing(troveRoot, string.Format("Trove {0} ({1})", Path.GetFileName(troveRoot), source));
                    return;
                }

                AddBuildFolders(troveRoot, source, potentialLocs);
                AddBuildFolders(Path.Combine(troveRoot, TroveGamesPath), source, potentialLocs);
            }
            catch (Exception ex) { log.Warn(string.Format("Error probing Trove install root [{0}]", troveRoot), ex); }
        }

        /// <summary>
        /// Adds every subfolder of the given parent as a potential location. Folders that hold no Trove executable
        /// are discarded later by <see cref="TroveExecutable.IsValidLocation"/>.
        /// </summary>
        private static void AddBuildFolders(string parent, string source, Dictionary<string, string> potentialLocs)
        {
            try
            {
                if (!Directory.Exists(parent)) return;

                foreach (string buildFolder in Directory.GetDirectories(parent))
                    potentialLocs.AddIfMissing(buildFolder, string.Format("Trove {0} ({1})", Path.GetFileName(buildFolder), source));
            }
            catch (Exception ex) { log.Warn(string.Format("Error listing build folders under [{0}]", parent), ex); }
        }

        private static string GetRegistryValue(RegistryKey baseKey, string subKeyName, string valueName, string defaultValue)
        {
            try { using (var key = baseKey?.OpenSubKey(subKeyName)) return key?.GetValue(valueName, defaultValue) as string; }
            catch { return defaultValue; }
        }
    }
}
