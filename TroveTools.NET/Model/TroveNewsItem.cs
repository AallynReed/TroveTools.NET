using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace TroveTools.NET.Model
{
    /// <summary>
    /// A single article from the official Trove news feed at trovegame.com.
    /// </summary>
    class TroveNewsItem
    {
        /// <summary>
        /// Category the official feed files shop promotions under. Those articles are hidden by default, matching
        /// Better Trove Tools and the Trove API site.
        /// </summary>
        public const string ShopOffersCategory = "Shop Offers";

        public string Url { get; set; }

        public string Title { get; set; }

        public string Author { get; set; }

        public DateTime Date { get; set; }

        public string ImagePath { get; set; }

        /// <summary>Article excerpt, rendered as HTML.</summary>
        public string PreviewHtml { get; set; }

        public List<string> Categories { get; set; } = new List<string>();

        /// <summary>True when the article is a shop promotion rather than real news.</summary>
        public bool IsShopOffer
        {
            get { return Categories != null && Categories.Any(c => string.Equals(c, ShopOffersCategory, StringComparison.OrdinalIgnoreCase)); }
        }
    }
}
