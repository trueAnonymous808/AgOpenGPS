using System;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace AgOpenGPS.Protocols.ISOBUS.Terminal
{
    /// <summary>What the operator sees and enters in an implement's field, and what goes over the bus for it.</summary>
    internal static class TerminalEntry
    {
        /// <summary>The value of a number field as it is shown: the smallest, the largest and the present one.</summary>
        public static void Shown(JObject edit, out double least, out double most, out double now)
        {
            double a = Shown(edit, (long)edit["min"]), b = Shown(edit, (long)edit["max"]);
            least = Math.Min(a, b);     // a scale below zero turns them round
            most = Math.Max(a, b);
            now = Shown(edit, (long)edit["value"]);
        }

        private static double Shown(JObject edit, long raw) =>
            Math.Round((raw + (double)edit["offset"]) * (double)edit["scale"], Math.Max(0, Math.Min(15, (int)edit["decimals"])));

        /// <summary>The number for the bus, never outside what the field allows; null where it has no meaning.</summary>
        public static uint? Raw(JObject edit, double shown)
        {
            double scale = (double)edit["scale"];
            if (scale == 0 || double.IsNaN(shown) || double.IsInfinity(shown)) return null;
            double raw = Math.Round(shown / scale - (double)edit["offset"], MidpointRounding.AwayFromZero);
            return (uint)Math.Max((long)edit["min"], Math.Min((long)edit["max"], raw));
        }

        /// <summary>
        /// The text in the letters that every implement has (ISO 8859-1): others lose their marks (the long Hungarian ones
        /// become short). Null where a letter has no such likeness.
        /// </summary>
        public static string Plain(string text)
        {
            const string from = "\u0150\u0151\u0170\u0171\u0141\u0142\u0110\u0111\u0131", to = "\u00D6\u00F6\u00DC\u00FCLlDdi";
            var plain = new StringBuilder();
            foreach (char c in text)
            {
                int at = from.IndexOf(c);
                char p = c <= 0xFF ? c : at >= 0 ? to[at] : c.ToString().Normalize(NormalizationForm.FormD)[0];
                if (p > 0xFF) return null;
                plain.Append(p);
            }
            return plain.ToString();
        }

        /// <summary>The text without the letters that the field does not take, and no longer than it holds.</summary>
        public static string Allowed(JObject edit, string text)
        {
            string chars = (string)edit["chars"];
            if (chars != null)
            {
                bool only = TerminalPainter.Yes(edit, "only");
                text = new string(text.Where(c => chars.Contains(c.ToString(CultureInfo.InvariantCulture)) == only).ToArray());
            }
            int length = (int)edit["length"];
            return text.Length <= length ? text : text.Substring(0, length);
        }
    }
}
