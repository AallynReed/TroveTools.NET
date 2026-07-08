using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using TroveTools.NET.Converter;

namespace TroveTools.NET.Model
{
    class TrovesaurusCalendarItem
    {
        [JsonProperty("id")]
        public string Id { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("url")]
        public string Url { get; set; }

        [JsonProperty("startdate")]
        public string StartDate { get; set; }

        [JsonProperty("enddate")]
        public string EndDate { get; set; }

        private string _ImagePath = null;
        /// <summary>
        /// Event artwork. The calendar feed now returns "image" empty for every event and supplies the artwork as
        /// "icon" instead, so fall back to that rather than showing nothing.
        /// </summary>
        [JsonProperty("image")]
        public string ImagePath
        {
            get { return string.IsNullOrEmpty(_ImagePath) ? IconPath : _ImagePath; }
            set { _ImagePath = value; }
        }

        [JsonProperty("icon")]
        public string IconPath { get; set; }

        [JsonIgnore]
        public DateTime StartDateTime
        {
            get { return UnixTimeSecondsToDateTimeConverter.GetLocalDateTime(StartDate); }
        }

        [JsonIgnore]
        public DateTime EndDateTime
        {
            get { return UnixTimeSecondsToDateTimeConverter.GetLocalDateTime(EndDate); }
        }
    }
}
