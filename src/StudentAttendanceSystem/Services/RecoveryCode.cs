using System;
using System.Linq;
using System.Security.Cryptography;

namespace StudentAttendanceSystem.Services
{
    /// <summary>
    /// One-time code that lets an administrator who forgot the password set a new one.
    /// 20 random characters from a 31-character alphabet (about 99 bits), shown once in groups of
    /// five; only its hash is stored. Using it replaces it with a new code.
    /// </summary>
    public static class RecoveryCode
    {
        /// <summary>Upper-case letters and digits without the look-alikes 0/O and 1/I/L.</summary>
        public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

        public const int Length = 20;
        public const int GroupSize = 5;

        public static string Generate()
        {
            string code = RandomNumberGenerator.GetString(Alphabet, Length);
            return string.Join('-', Enumerable.Range(0, Length / GroupSize).Select(i => code.Substring(i * GroupSize, GroupSize)));
        }

        /// <summary>Accepts the code typed with or without dashes or spaces, in any case.</summary>
        public static string Normalize(string? input) =>
            new string((input ?? "").Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()).ToUpperInvariant();
    }
}
