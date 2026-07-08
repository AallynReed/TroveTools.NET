using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace TroveTools.NET.Converter
{
    /// <summary>
    /// Reads a Trovesaurus mod author, which the API returns either as a plain string (the legacy modsapi.php feed,
    /// and still roughly a tenth of the entries from api/mods-all) or as an object such as
    /// {"ID":"462","Username":"Ocgineer"}. Always written back out as the plain user name so the cached mod list
    /// in user settings keeps round-tripping through this same converter.
    /// </summary>
    class JsonAuthorConverter : JsonConverter
    {
        private const string UsernameProperty = "Username";

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            writer.WriteValue(value as string);
        }

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            switch (reader.TokenType)
            {
                case JsonToken.Null:
                    return null;

                case JsonToken.StartObject:
                    var author = JObject.Load(reader);
                    // Property names are case sensitive in Json.NET's Value<T>, and the API uses "Username"
                    var username = author.GetValue(UsernameProperty, StringComparison.OrdinalIgnoreCase);
                    return username?.Type == JTokenType.Null ? null : (string)username;

                default:
                    return reader.Value?.ToString();
            }
        }

        public override bool CanConvert(Type objectType)
        {
            return objectType == typeof(string);
        }
    }
}
