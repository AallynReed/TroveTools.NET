using log4net;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SharpConfig;

namespace TroveTools.NET.Model
{
    /// <summary>
    /// Reads and writes the game's Trove.cfg settings. The Trovesaurus online game status reporting that used to
    /// live here was removed along with its settings: its endpoint (toolbox/ping.php) no longer exists.
    /// </summary>
    static class TroveGameStatus
    {
        private static readonly ILog log = LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static string TroveConfigPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Trove", "Trove.cfg"); }
        }

        public static Configuration TroveConfig
        {
            get { return Configuration.LoadFromFile(TroveConfigPath); }
        }

        public static bool? TroveUseOverrides
        {
            get { return TroveConfig["System"]["UseOverrides"].GetValue<bool?>(); }
            set
            {
                var config = TroveConfig;
                config["System"]["UseOverrides"].SetValue(value);
                config.SaveToFile(TroveConfigPath);
            }
        }

        public static bool? TroveDisableAllMods
        {
            get { return TroveConfig["Mods"]["DisableAllMods"].GetValue<bool?>(); }
            set
            {
                var config = TroveConfig;
                config["Mods"]["DisableAllMods"].SetValue(value);
                config.SaveToFile(TroveConfigPath);
            }
        }

        public static bool? TroveMultithreaded
        {
            get { return TroveConfig["User"]["Multithreaded"].GetValue<bool?>(); }
            set
            {
                var config = TroveConfig;
                config["User"]["Multithreaded"].SetValue(value);
                config.SaveToFile(TroveConfigPath);
            }
        }
    }
}
