using System;
using System.Collections.Generic;
using System.Linq;
using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Services
{
    /// <summary>
    /// Password rules in the spirit of NIST SP 800-63B: length matters more than forced symbol
    /// mixes. A password must be long, must not contain the user name and must not be built
    /// from obvious, easily guessed parts.
    /// </summary>
    public static class PasswordPolicy
    {
        public const int MinimumLength = 12;

        /// <summary>Keeps hashing time bounded; long passphrases still fit easily.</summary>
        public const int MaximumLength = 128;

        public const int MinimumDistinctCharacters = 5;

        /// <summary>
        /// Parts that make a password easy to guess (keyboard rows, number runs, the word
        /// "password" in English and Turkish, the application's own subject). Not passwords
        /// themselves: any password that merely contains one of them is refused.
        /// </summary>
        private static readonly string[] WeakParts =
        {
            "password", "passw0rd", "parola", "sifre", "şifre", "qwerty", "asdfgh", "zxcvbn",
            "123456", "654321", "abcdef", "letmein", "welcome", "attendance", "student", "admin"
        };

        /// <summary>Rule violations for a new password (empty when it is acceptable).</summary>
        public static List<string> Validate(string? password, string? userName = null)
        {
            var errors = new List<string>();
            password ??= "";

            if (password.Length < MinimumLength)
                errors.Add(L.F("The password must be at least {0} characters long.", MinimumLength));
            if (password.Length > MaximumLength)
                errors.Add(L.F("The password must be at most {0} characters long.", MaximumLength));
            if (password.Length > 0 && password.Trim().Length != password.Length)
                errors.Add(L.T("The password must not start or end with a space."));
            if (password.Distinct().Count() < MinimumDistinctCharacters)
                errors.Add(L.F("The password must contain at least {0} different characters.", MinimumDistinctCharacters));

            string lower = password.ToLowerInvariant();
            string name = (userName ?? "").Trim().ToLowerInvariant();
            if (name.Length >= 3 && lower.Contains(name, StringComparison.Ordinal))
                errors.Add(L.T("The password must not contain the user name."));
            if (WeakParts.Any(part => lower.Contains(part, StringComparison.Ordinal)))
                errors.Add(L.T("The password contains a common word or sequence that is easy to guess."));

            return errors;
        }
    }
}
