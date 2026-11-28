using System.Globalization;
using System.Text;

namespace CorelMcp.Json
{
    /// <summary>String escaping and layout helpers shared by the JSON writers.</summary>
    internal static class JsonText
    {
        private const string HexDigits = "0123456789abcdef";

        public static void NewLine(StringBuilder builder, int depth)
        {
            builder.Append('\n');
            builder.Append(' ', depth * 2);
        }

        public static void WriteString(StringBuilder builder, string value)
        {
            builder.Append('"');
            if (value != null)
            {
                // Append runs of ordinary characters in one call. Base64 (the large string this
                // server writes for image previews) is exactly that case: millions of characters
                // and no escapes.
                var start = 0;
                for (var i = 0; i < value.Length; i++)
                {
                    var c = value[i];
                    string escape = null;
                    switch (c)
                    {
                        case '"': escape = "\\\""; break;
                        case '\\': escape = "\\\\"; break;
                        case '\b': escape = "\\b"; break;
                        case '\f': escape = "\\f"; break;
                        case '\n': escape = "\\n"; break;
                        case '\r': escape = "\\r"; break;
                        case '\t': escape = "\\t"; break;
                        default:
                            if (c < ' ')
                            {
                                if (i > start) builder.Append(value, start, i - start);
                                builder.Append("\\u");
                                builder.Append(HexDigits[(c >> 12) & 0xF]);
                                builder.Append(HexDigits[(c >> 8) & 0xF]);
                                builder.Append(HexDigits[(c >> 4) & 0xF]);
                                builder.Append(HexDigits[c & 0xF]);
                                start = i + 1;
                            }
                            continue;
                    }

                    if (i > start) builder.Append(value, start, i - start);
                    builder.Append(escape);
                    start = i + 1;
                }

                if (start < value.Length) builder.Append(value, start, value.Length - start);
            }
            builder.Append('"');
        }
    }

    /// <summary>Invariant-culture number formatting.</summary>
    internal static class JsonNumber
    {
        /// <summary>
        /// Format a double so it is valid JSON and keeps its "float" identity: an integral
        /// value such as 300.0 must not round-trip into the integer 300.
        /// </summary>
        public static string Format(double value)
        {
            // NaN/Infinity have no JSON representation; emit null rather than invalid JSON.
            if (double.IsNaN(value) || double.IsInfinity(value)) return "null";

            var text = value.ToString("R", CultureInfo.InvariantCulture);
            if (text.IndexOf('.') < 0 && text.IndexOf('e') < 0 && text.IndexOf('E') < 0)
                text += ".0";
            return text;
        }
    }
}
