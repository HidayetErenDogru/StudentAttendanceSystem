using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace StudentAttendanceSystem.Localization
{
    public enum AppLanguage
    {
        English,
        Turkish,
        Dutch
    }

    /// <summary>
    /// The language of the user interface. Texts are written in English in the code and looked up
    /// by that English text in an embedded catalog (Localization/tr.json, nl.json); English needs
    /// no catalog. A missing translation shows the English text. Stored data (attendance statuses,
    /// audit details, dates in the database) never changes with the language.
    /// </summary>
    public static class L
    {
        private static readonly Dictionary<AppLanguage, IReadOnlyDictionary<string, string>> Catalogs = new();
        private static IReadOnlyDictionary<string, string> _table = new Dictionary<string, string>();

        public static AppLanguage Language { get; private set; } = AppLanguage.English;

        /// <summary>
        /// Culture for dates and numbers shown on screen. English uses the invariant culture, so the
        /// English interface looks the same on every Windows.
        /// </summary>
        public static CultureInfo Culture { get; private set; } = CultureInfo.InvariantCulture;

        public static IReadOnlyList<AppLanguage> All { get; } = [AppLanguage.English, AppLanguage.Turkish, AppLanguage.Dutch];

        /// <summary>Raised after the language changed.</summary>
        public static event EventHandler? Changed;

        /// <summary>The language's own name, e.g. "Türkçe".</summary>
        public static string NativeName(AppLanguage language) => language switch
        {
            AppLanguage.Turkish => "Türkçe",
            AppLanguage.Dutch => "Nederlands",
            _ => "English"
        };

        public static string Code(AppLanguage language) => language switch
        {
            AppLanguage.Turkish => "tr",
            AppLanguage.Dutch => "nl",
            _ => "en"
        };

        /// <summary>The language of a culture name such as "tr-TR"; English for any other language.</summary>
        public static AppLanguage FromCulture(string? cultureName)
        {
            string code = (cultureName ?? "").Split('-')[0].ToLowerInvariant();
            return code switch
            {
                "tr" => AppLanguage.Turkish,
                "nl" => AppLanguage.Dutch,
                _ => AppLanguage.English
            };
        }

        /// <summary>The Windows display language, if it is one of ours; otherwise English.</summary>
        public static AppLanguage SystemLanguage() => FromCulture(CultureInfo.InstalledUICulture.Name);

        public static void Use(AppLanguage language)
        {
            if (!Enum.IsDefined(language)) language = AppLanguage.English;
            _table = Catalog(language);
            Culture = language == AppLanguage.English ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(language == AppLanguage.Turkish ? "tr-TR" : "nl-NL");
            bool changed = Language != language;
            Language = language;
            if (changed) Changed?.Invoke(null, EventArgs.Empty);
        }

        /// <summary>The translation of an English text.</summary>
        public static string T(string english)
        {
            if (english == null) return "";
            if (_table.TryGetValue(english, out var text) && !string.IsNullOrEmpty(text)) return text;
            if (Language != AppLanguage.English) _missing.TryAdd(english, 0);
            return english;
        }

        /// <summary>
        /// The translation of an English text that means different things in different places, e.g.
        /// "Failed" for a course and for a message: the catalog key is "[context] text".
        /// </summary>
        public static string T(string english, string context)
        {
            string key = "[" + context + "] " + english;
            if (_table.TryGetValue(key, out var text) && !string.IsNullOrEmpty(text)) return text;
            if (Language != AppLanguage.English) _missing.TryAdd(key, 0);
            return english;
        }

        /// <summary>
        /// Texts asked for in Turkish or Dutch that have no translation (shown in English). Tests check
        /// that it stays empty while every page is built and used in each language.
        /// </summary>
        public static IReadOnlyCollection<string> Missing => (IReadOnlyCollection<string>)_missing.Keys;

        /// <summary>Forgets the missing texts found so far (tests).</summary>
        public static void ClearMissing() => _missing.Clear();

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _missing = new();

        /// <summary>The translation of an English format ("{0} rows"), filled in with the culture of the language.</summary>
        public static string F(string englishFormat, params object?[] args) => string.Format(Culture, T(englishFormat), args);

        /// <summary><paramref name="one"/> for 1, otherwise <paramref name="many"/>; both are formats with {0} for the count.</summary>
        public static string Plural(int count, string one, string many) => F(count == 1 ? one : many, count);

        /// <summary>"Mon, 02 Mar 2026" in the language.</summary>
        public static string Date(DateTime date) => date.ToString("ddd, dd MMM yyyy", Culture);

        /// <summary>"83.3%" (English), "%83,3" (Turkish), "83,3%" (Dutch). <paramref name="format"/> applies to the number of percent.</summary>
        public static string Percent(double ratio, string format = "0.#")
        {
            string number = (ratio * 100).ToString(format, Culture);
            return Language == AppLanguage.Turkish ? "%" + number : number + "%";
        }

        /// <summary>The catalog of a language (English: empty). Read once from the embedded JSON file.</summary>
        public static IReadOnlyDictionary<string, string> Catalog(AppLanguage language)
        {
            if (language == AppLanguage.English) return new Dictionary<string, string>();
            lock (Catalogs)
            {
                if (Catalogs.TryGetValue(language, out var cached)) return cached;
                string name = $"StudentAttendanceSystem.Localization.{Code(language)}.json";
                using var stream = typeof(L).Assembly.GetManifestResourceStream(name)
                    ?? throw new InvalidOperationException($"The {NativeName(language)} texts are missing ({name}).");
                var table = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new Dictionary<string, string>();
                Catalogs[language] = table;
                return table;
            }
        }
    }
}
