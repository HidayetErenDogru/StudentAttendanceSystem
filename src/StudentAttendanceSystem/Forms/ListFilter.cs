using System;
using System.Globalization;
using System.Linq;

namespace StudentAttendanceSystem.Forms
{
    /// <summary>
    /// Search used by the tables: every word of the query must appear in one of the fields.
    /// Case and accents are ignored, so "ozturk" finds "Öztürk" and "irem" finds "İrem".
    /// </summary>
    public static class ListFilter
    {
        private static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;
        private const CompareOptions Options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

        public static bool Matches(string? query, params string?[] fields)
        {
            if (string.IsNullOrWhiteSpace(query)) return true;

            var values = fields.Where(f => !string.IsNullOrEmpty(f)).Select(f => Fold(f!)).ToList();
            return query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Select(Fold)
                .All(term => values.Any(v => Compare.IndexOf(v, term, Options) >= 0));
        }

        /// <summary>Turkish dotted/dotless i are folded to a plain i before comparing.</summary>
        private static string Fold(string text) => text.Replace('İ', 'i').Replace('ı', 'i').Replace('I', 'i');
    }
}
