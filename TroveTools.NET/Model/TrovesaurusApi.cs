using log4net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using TroveTools.NET.DataAccess;
using TroveTools.NET.Framework;

namespace TroveTools.NET.Model
{
    static class TrovesaurusApi
    {
        private static readonly ILog log = LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public const string TrovesaurusBaseUrl = "https://trovesaurus.com/";

        /// <summary>
        /// Complete mod catalog. The legacy <see cref="ModVersionHistoryUrl"/> feed silently truncates its results
        /// (it returns roughly 1,100 fewer mods), so this is the authoritative source of which mods exist.
        /// </summary>
        public const string ModListUrl = TrovesaurusBaseUrl + "api/mods-all";

        /// <summary>
        /// Legacy mod feed. Truncated, but the only endpoint that returns a mod's full upload history rather than
        /// just its newest file, so it is merged into the catalog to keep the per-version download menus working.
        /// </summary>
        public const string ModVersionHistoryUrl = TrovesaurusBaseUrl + "modsapi.php?mode=list";
        public const string ModDownloadUrl = TrovesaurusBaseUrl + "mod.php?id={0}&download={1}";
        public const string ModViewUrl = TrovesaurusBaseUrl + "mod.php?id={0}";
        public const string ModPacksUrl = TrovesaurusBaseUrl + "modpacks";
        public const string ModPacksFeedUrl = TrovesaurusBaseUrl + "feeds/modpacks";
        public const string ModPackCreateUrl = TrovesaurusBaseUrl + "feeds/createmodpack.php?name={0}&mods={1}";
        public const string UserProfileUrl = TrovesaurusBaseUrl + "user={0}/{1}";
        public const string CalendarUrl = TrovesaurusBaseUrl + "toolbox/calendar.php";
        public const string CalendarPageUrl = TrovesaurusBaseUrl + "calendar";
        public const string OnlineStreamsUrl = TrovesaurusBaseUrl + "feeds/onlinestreams.php";
        public const string OnlineStreamsPageUrl = TrovesaurusBaseUrl + "livestreams.php";

        public const string ModLoaderQuerystring = "ml=TroveTools.NET";
        public const string ModPackRegex = @"<h3><a href=""(?<Url>https?://(?:www\.)?trovesaurus\.com/modpack=(?<PackId>\d+)/[^""]*)"">(?<Name>[^<]*)</a></h3>.*?Created by <a href=[^>]+>(?<Author>[^<]+)</a>(?<Details>.*?)<hr/>";
        public const string PackModsRegex = @"<a href=""https?://(?:www\.)?trovesaurus\.com/mod=(?<ModId>\d+)";

        private static List<TroveMod> _ModList = null;
        private static List<TroveModPack> _ModPackList = null;
        private static List<TrovesaurusCalendarItem> _CalendarList = null;
        private static List<TrovesaurusOnlineStream> _StreamList = null;

        #region Public Static Properties
        public static List<TroveMod> ModList
        {
            get
            {
                if (_ModList == null) RefreshModList();
                return _ModList;
            }
        }
        public static List<TroveModPack> ModPackList
        {
            get
            {
                if (_ModPackList == null) RefreshModPackList();
                return _ModPackList;
            }
        }

        public static List<TrovesaurusCalendarItem> CalendarList
        {
            get
            {
                if (_CalendarList == null) RefreshCalendarList();
                return _CalendarList;
            }
        }

        public static List<TrovesaurusOnlineStream> StreamList
        {
            get
            {
                if (_StreamList == null) RefreshStreamList();
                return _StreamList;
            }
        }
        #endregion

        #region Public Static Methods
        public static void RefreshModList()
        {
            try
            {
                // The catalog endpoint lists every mod but only its newest file, while the legacy feed carries each
                // mod's full upload history yet omits ~1,100 mods. Take the catalog as the source of truth and merge
                // the history into it; either request failing still leaves a usable, if reduced, list.
                List<TroveMod> catalog = DownloadModList(ModListUrl, "mod catalog");
                List<TroveMod> history = DownloadModList(ModVersionHistoryUrl, "mod version history");

                if (catalog != null)
                {
                    if (history != null) MergeVersionHistory(catalog, history);
                    else log.Warn("Using the Trovesaurus mod catalog without version history: only the newest file of each mod is available");
                    _ModList = catalog;
                }
                else if (history != null)
                {
                    log.Warn("Falling back to the legacy Trovesaurus mod feed: some mods will be missing from the list");
                    _ModList = history;
                }

                // Save mod list to settings
                if (_ModList != null) { try { SettingsDataProvider.TrovesaurusMods = _ModList; } catch { } }
            }
            catch (Exception ex) { log.Error("Error refreshing Trovesaurus mod list", ex); }
            finally
            {
                // Load from cached mod list if an error occurred
                if (_ModList == null) _ModList = SettingsDataProvider.TrovesaurusMods;
            }
        }

        /// <summary>
        /// Downloads and parses a Trovesaurus mod feed, returning null when it cannot be retrieved.
        /// </summary>
        private static List<TroveMod> DownloadModList(string url, string description)
        {
            try
            {
                using (var client = OpenWebClient()) return ParseModList(client.DownloadString(AddQuerystring(url)));
            }
            catch (Exception ex)
            {
                log.Warn(string.Format("Error downloading Trovesaurus {0} from {1}", description, url), ex);
                return null;
            }
        }

        /// <summary>
        /// Parses a mod feed, which is normally a JSON array but may also arrive as an object keyed by mod id.
        /// </summary>
        private static List<TroveMod> ParseModList(string json)
        {
            var token = JToken.Parse(json);
            if (token.Type == JTokenType.Object) return token.Children<JProperty>().Select(p => p.Value.ToObject<TroveMod>()).ToList();
            return token.ToObject<List<TroveMod>>() ?? new List<TroveMod>();
        }

        /// <summary>
        /// Copies each catalog mod's older uploads, and the fields only the legacy feed returns, across from the
        /// version history feed. Mods absent from the history keep just the newest file the catalog reported.
        /// </summary>
        private static void MergeVersionHistory(List<TroveMod> catalog, List<TroveMod> history)
        {
            var historyById = new Dictionary<string, TroveMod>(StringComparer.OrdinalIgnoreCase);
            foreach (var mod in history)
            {
                if (!string.IsNullOrEmpty(mod.Id)) historyById[mod.Id] = mod;
            }

            int merged = 0;
            foreach (var mod in catalog)
            {
                TroveMod historic;
                if (string.IsNullOrEmpty(mod.Id) || !historyById.TryGetValue(mod.Id, out historic)) continue;

                // Fields the catalog endpoint no longer returns
                mod.Views = historic.Views;
                mod.Replaces = historic.Replaces;
                mod.TrovesaurusStatus = historic.TrovesaurusStatus;
                if (!string.IsNullOrEmpty(historic.ImageFullPath)) mod.ImageFullPath = historic.ImageFullPath;

                if (historic.Downloads == null || historic.Downloads.Count == 0) continue;

                // Union by file id, keeping the catalog's entries: it is the fresher of the two feeds, so it may
                // already carry an upload the history has not picked up yet.
                var downloads = mod.Downloads ?? new List<TroveMod.Download>();
                var knownFileIds = new HashSet<string>(downloads.Select(d => d.FileId), StringComparer.OrdinalIgnoreCase);
                downloads.AddRange(historic.Downloads.Where(d => !knownFileIds.Contains(d.FileId)));

                // Newest upload first, matching the order the legacy feed used
                mod.Downloads = downloads.OrderByDescending(d => ParseFileId(d.FileId)).ToList();
                merged++;
            }
            log.InfoFormat("Loaded {0} Trovesaurus mods, {1} with full version history", catalog.Count, merged);
        }

        private static long ParseFileId(string fileId)
        {
            long value;
            return long.TryParse(fileId, out value) ? value : -1;
        }

        public static TroveMod GetMod(string id, string name = "")
        {
            try
            {
                var ic = StringComparison.OrdinalIgnoreCase;
                var mod = ModList.FirstOrDefault(m => m.Id.Equals(id, ic));
                if (mod == null)
                    mod = ModList.FirstOrDefault(m => TroveMod.FilterModFilename(m.Name).Equals(TroveMod.FilterModFilename(name), ic));
                return mod;
            }
            catch (Exception ex) { log.ErrorFormat("Error retrieving matching mod from Trovesaurus for mod {0}: {1}", string.IsNullOrEmpty(name) ? "id " + id : name, ex.Message); }
            return null;
        }

        public static void RefreshModPackList()
        {
            try
            {
                string url = AddQuerystring(ModPacksUrl), packsHtml;
                using (var client = OpenWebClient()) packsHtml = client.DownloadString(url);

                if (_ModPackList == null)
                    _ModPackList = new List<TroveModPack>();
                else
                    _ModPackList.Clear();

                // Parse mod packs HTML
                foreach (Match packMatch in Regex.Matches(packsHtml, ModPackRegex, RegexOptions.Singleline))
                {
                    var mods = Regex.Matches(packMatch.Groups["Details"].Value, PackModsRegex, RegexOptions.Singleline);
                    if (mods.Count > 0)
                    {
                        TroveModPack pack = new TroveModPack();
                        pack.PackId = packMatch.Groups["PackId"].Value;
                        pack.Url = packMatch.Groups["Url"].Value;
                        pack.Name = packMatch.Groups["Name"].Value;
                        pack.Author = packMatch.Groups["Author"].Value;
                        pack.Source = "Trovesaurus";

                        foreach (Match modMatch in mods)
                        {
                            var mod = ModList.FirstOrDefault(m => m.Id == modMatch.Groups["ModId"].Value);
                            if (mod != null) pack.Mods.Add(mod);
                        }
                        _ModPackList.Add(pack);
                    }
                }
            }
            catch (Exception ex) { log.Error("Error refreshing Trovesaurus mod pack list", ex); }
            finally { if (_ModPackList == null) _ModPackList = new List<TroveModPack>(); }
        }

        public static TroveModPack GetModPack(string packId)
        {
            return ModPackList.FirstOrDefault(p => p.PackId == packId);
        }

        public static void RefreshCalendarList()
        {
            try
            {
                string url = AddQuerystring(CalendarUrl, true);
                using (var client = OpenWebClient()) _CalendarList = JsonConvert.DeserializeObject<List<TrovesaurusCalendarItem>>(client.DownloadString(url));
            }
            catch (Exception ex) { log.Error("Error refreshing Trovesaurus calendar list", ex); }
            finally { if (_CalendarList == null) _CalendarList = new List<TrovesaurusCalendarItem>(); }
        }

        public static void RefreshStreamList()
        {
            try
            {
                string url = AddQuerystring(OnlineStreamsUrl);
                using (var client = OpenWebClient()) _StreamList = JsonConvert.DeserializeObject<List<TrovesaurusOnlineStream>>(client.DownloadString(url));
            }
            catch (Exception ex) { log.Error("Error refreshing Trovesaurus online streams list", ex); }
            finally { if (_StreamList == null) _StreamList = new List<TrovesaurusOnlineStream>(); }
        }

        public static string DownloadMod(TroveMod mod)
        {
            if (mod?.Id == null) throw new ArgumentNullException("mod.Id");
            if (mod?.Downloads == null) throw new ArgumentNullException("mod.Downloads");

            var latest = mod.LatestDownload;
            if (latest == null) throw new InvalidOperationException(string.Format("Trovesaurus mod {0} ({1}) has no files available to download", mod.Name, mod.Id));

            return DownloadMod(mod, latest.FileId);
        }

        public static string DownloadMod(TroveMod mod, string fileId)
        {
            if (mod?.Id == null) throw new ArgumentNullException("mod.Id");
            if (mod?.Downloads == null) throw new ArgumentNullException("mod.Downloads");

            var download = mod.Downloads.FirstOrDefault(m => m.FileId == fileId);
            if (download == null) throw new InvalidOperationException(string.Format("File {0} is no longer listed for Trovesaurus mod {1} ({2})", fileId, mod.Name, mod.Id));
            string unixDate = download.Date;
            string fileName = string.Format("{0}+{1}.{2}", TroveMod.FilterModFilename(mod.Name), unixDate, string.IsNullOrEmpty(download.Format) ? "zip" : download.Format);
            string localPath = Path.Combine(SettingsDataProvider.ModsFolder, fileName);

            using (var client = OpenWebClient())
            {
                string url = AddQuerystring(string.Format(ModDownloadUrl, mod.Id, fileId));
                client.DownloadFile(url, localPath);
            }
            mod.CurrentFileId = fileId;
            try { mod.UnixTimeSeconds = Convert.ToInt64(unixDate); } catch { }

            return localPath;
        }

        public static void LaunchTrovesaurus(string url = TrovesaurusBaseUrl)
        {
            string launchUrl = AddQuerystring(url ?? TrovesaurusBaseUrl);
            if (!string.IsNullOrEmpty(launchUrl))
            {
                // Launch site in default browser
                Process.Start(launchUrl);
            }
            else
                log.ErrorFormat("Invalid URL to launch passed: [{0}]", url);
        }

        public static void LaunchModSite(string id)
        {
            LaunchTrovesaurus(string.Format(ModViewUrl, id));
        }

        public static void LaunchUserProfile(string userId, string userName)
        {
            LaunchTrovesaurus(string.Format(UserProfileUrl, userId, StandardizeNameForUrl(userName)));
        }

        public static void DownloadFile(string downloadUrl, string localPath)
        {
            using (var client = OpenWebClient())
            {
                string url = AddQuerystring(downloadUrl);
                client.DownloadFile(url, localPath);
            }
        }
        #endregion

        #region Private static methods
        private static WebClientExtended OpenWebClient()
        {
            WebClientExtended client = new WebClientExtended();

            client.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore); // no caching
            client.KeepAlive = true;
            client.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

            return client;
        }

        /// <summary>
        /// Returns a URL with the name of the mod loader added as a querystring
        /// </summary>
        private static string AddQuerystring(string url, bool includeTicks = false)
        {
            StringBuilder newUrl = new StringBuilder();
            newUrl.Append(url);
            newUrl.Append(url.Contains("?") ? "&" : "?");
            newUrl.Append(ModLoaderQuerystring);
            if (includeTicks) newUrl.AppendFormat("&ticks={0}", DateTime.Now.Ticks);
            return newUrl.ToString();
        }

        private static string StandardizeNameForUrl(string name)
        {
            return Regex.Replace(name.ToLower(), @"[^ a-z]", "").Replace(" ", "-");
        }
        #endregion
    }
}
