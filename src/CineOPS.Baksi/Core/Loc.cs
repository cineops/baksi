using System;

namespace CineOPS.Baksi.Core
{
    /// <summary>
    /// 4-language (TR, EN, DE, ES) localization helper for C# backend engines and reports.
    /// </summary>
    public static class Loc
    {
        public static string Normalize(string lang)
        {
            if (string.IsNullOrWhiteSpace(lang)) return "tr";
            string l = lang.Trim().ToLowerInvariant();
            if (l.StartsWith("en")) return "en";
            if (l.StartsWith("de")) return "de";
            if (l.StartsWith("es")) return "es";
            return "tr";
        }

        public static string Pick(string lang, string tr, string en, string de, string es)
        {
            switch (Normalize(lang))
            {
                case "en": return en;
                case "de": return de;
                case "es": return es;
                default: return tr;
            }
        }
    }
}
