using log4net;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using TroveTools.NET.Framework;

namespace TroveTools.NET.Model
{
    /// <summary>
    /// Reads the official Trove news feed. Trovesaurus' own news feed (feeds/news.php) changed shape and no longer
    /// deserializes, so news now comes straight from the game's WordPress RSS feed.
    /// </summary>
    static class TroveNewsFeed
    {
        private static readonly ILog log = LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        // Requesting the canonical trailing-slash form avoids a 301 on every refresh
        public const string FeedUrl = "https://trovegame.com/feed/";
        public const string NewsPageUrl = "https://trovegame.com/news/";
        public const string CategoryUrlFormat = "https://trovegame.com/category/{0}/";

        private const string DefaultAuthor = "Team Trove";
        private const int MaxItems = 30;

        private static readonly XNamespace DublinCore = "http://purl.org/dc/elements/1.1/";
        private static readonly XNamespace Media = "http://search.yahoo.com/mrss/";

        private static List<TroveNewsItem> _NewsList = null;

        public static List<TroveNewsItem> NewsList
        {
            get
            {
                if (_NewsList == null) RefreshNewsList();
                return _NewsList;
            }
        }

        public static void RefreshNewsList()
        {
            try
            {
                using (var client = new WebClientExtended())
                {
                    client.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
                    client.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                    client.Accept = "application/rss+xml, application/xml;q=0.9";

                    // Load from the raw bytes so the document's own XML declaration decides the encoding: WebClient
                    // would otherwise decode the UTF-8 feed using the system's ANSI code page and mangle its emoji.
                    byte[] feed = client.DownloadData(FeedUrl);
                    using (var stream = new MemoryStream(feed)) _NewsList = ParseFeed(XDocument.Load(stream));
                }
                log.InfoFormat("Loaded {0} Trove news articles from {1}", _NewsList.Count, FeedUrl);
            }
            catch (Exception ex) { log.Error("Error refreshing Trove news list", ex); }
            finally { if (_NewsList == null) _NewsList = new List<TroveNewsItem>(); }
        }

        public static List<TroveNewsItem> ParseFeed(string rssXml)
        {
            return ParseFeed(XDocument.Parse(rssXml));
        }

        /// <summary>
        /// Parses the RSS 2.0 channel into news articles, newest first, as the feed already orders them.
        /// </summary>
        public static List<TroveNewsItem> ParseFeed(XDocument feed)
        {
            var items = new List<TroveNewsItem>();

            foreach (var item in feed.Root?.Element("channel")?.Elements("item") ?? Enumerable.Empty<XElement>())
            {
                // An article with no link cannot be opened, so there is nothing useful to show for it
                string url = ((string)item.Element("link") ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(url)) continue;

                string author = ((string)item.Element(DublinCore + "creator") ?? string.Empty).Trim();

                items.Add(new TroveNewsItem
                {
                    Url = url,
                    Title = Decode((string)item.Element("title")),
                    Author = string.IsNullOrEmpty(author) ? DefaultAuthor : author,
                    Date = ParseDate((string)item.Element("pubDate")),
                    ImagePath = GetImageUrl(item),
                    PreviewHtml = Decode((string)item.Element("description")),
                    Categories = item.Elements("category").Select(c => Decode(c.Value)).Where(c => !string.IsNullOrEmpty(c)).ToList()
                });

                if (items.Count >= MaxItems) break;
            }
            return items;
        }

        /// <summary>
        /// Opens a news page in the default browser. Only http(s) links are followed: the article URLs come from a
        /// remote feed, so any other scheme is refused rather than handed to the shell.
        /// </summary>
        public static void LaunchUrl(string url)
        {
            Uri address;
            if (!string.IsNullOrEmpty(url) && Uri.TryCreate(url, UriKind.Absolute, out address) &&
                (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps))
            {
                System.Diagnostics.Process.Start(address.AbsoluteUri);
            }
            else log.ErrorFormat("Refusing to launch news URL [{0}]: not an http or https address", url);
        }

        /// <summary>
        /// Returns the WordPress archive page for a news category, for example "Shop Offers" to /category/shop-offers/.
        /// </summary>
        public static string GetCategoryUrl(string category)
        {
            if (string.IsNullOrEmpty(category)) return NewsPageUrl;
            string slug = Regex.Replace(category.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            return string.IsNullOrEmpty(slug) ? NewsPageUrl : string.Format(CategoryUrlFormat, slug);
        }

        /// <summary>
        /// The feed carries entities inside CDATA sections, where the XML parser leaves them untouched.
        /// </summary>
        private static string Decode(string value)
        {
            return string.IsNullOrEmpty(value) ? string.Empty : WebUtility.HtmlDecode(value).Trim();
        }

        /// <summary>
        /// Prefers the full size media:content image, falling back to the smaller media:thumbnail.
        /// </summary>
        private static string GetImageUrl(XElement item)
        {
            string image = item.Elements(Media + "content").Where(IsImageContent)
                .Select(e => (string)e.Attribute("url")).FirstOrDefault(u => !string.IsNullOrEmpty(u));
            if (!string.IsNullOrEmpty(image)) return image;

            return item.Elements(Media + "thumbnail").Select(e => (string)e.Attribute("url")).FirstOrDefault(u => !string.IsNullOrEmpty(u));
        }

        /// <summary>
        /// A media:content element can describe an embedded video rather than a picture: articles with a trailer
        /// carry medium="video" pointing at YouTube, which is not something the news list can display.
        /// </summary>
        private static bool IsImageContent(XElement content)
        {
            string medium = (string)content.Attribute("medium");
            if (!string.IsNullOrEmpty(medium)) return string.Equals(medium, "image", StringComparison.OrdinalIgnoreCase);

            string type = (string)content.Attribute("type");
            return string.IsNullOrEmpty(type) || type.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Parses an RFC 822 pubDate such as "Wed, 08 Jul 2026 10:45:56 +0000" into local time.
        /// </summary>
        private static DateTime ParseDate(string pubDate)
        {
            DateTimeOffset published;
            if (!string.IsNullOrEmpty(pubDate) && DateTimeOffset.TryParse(pubDate.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out published))
                return published.LocalDateTime;

            log.WarnFormat("Unable to parse Trove news publication date: {0}", pubDate);
            return DateTime.MinValue;
        }
    }
}
