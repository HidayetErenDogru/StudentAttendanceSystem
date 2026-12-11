using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace StudentAttendanceSystem.Services
{
    public enum PasswordVerification
    {
        Failed,
        Success,
        /// <summary>Correct, but hashed with weaker settings than today's: store a new hash.</summary>
        SuccessRehashNeeded
    }

    /// <summary>
    /// Salted, slow password hashing with PBKDF2-HMAC-SHA256 from .NET itself (no package).
    /// A hash is stored as <c>PBKDF2-SHA256$iterations$salt$hash</c> (Base64), so the settings
    /// travel with the hash and can be raised later without breaking existing accounts.
    /// </summary>
    public sealed class PasswordHasher
    {
        /// <summary>OWASP Password Storage Cheat Sheet recommendation for PBKDF2-HMAC-SHA256.</summary>
        public const int DefaultIterations = 600_000;

        /// <summary>Hashes with fewer iterations are refused, even if they match.</summary>
        public const int MinimumIterations = 1_000;

        /// <summary>Upper limit, so a damaged or crafted hash can not make a sign-in run for minutes.</summary>
        public const int MaximumIterations = 10_000_000;

        public const int SaltSize = 16;
        public const int HashSize = 32;
        private const string Prefix = "PBKDF2-SHA256";

        public PasswordHasher(int iterations = DefaultIterations)
        {
            if (iterations < MinimumIterations || iterations > MaximumIterations)
                throw new ArgumentOutOfRangeException(nameof(iterations));
            Iterations = iterations;
        }

        public int Iterations { get; }

        public string Hash(string password)
        {
            ArgumentNullException.ThrowIfNull(password);
            byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
            byte[] hash = Derive(password, salt, Iterations);
            return string.Join('$', Prefix, Iterations.ToString(CultureInfo.InvariantCulture),
                Convert.ToBase64String(salt), Convert.ToBase64String(hash));
        }

        /// <summary>Checks a password against a stored hash. A malformed hash never matches.</summary>
        public PasswordVerification Verify(string password, string? storedHash)
        {
            if (password == null || !TryParse(storedHash, out int iterations, out byte[] salt, out byte[] expected))
                return PasswordVerification.Failed;

            byte[] actual = Derive(password, salt, iterations);
            if (!CryptographicOperations.FixedTimeEquals(actual, expected))
                return PasswordVerification.Failed;

            return iterations < Iterations ? PasswordVerification.SuccessRehashNeeded : PasswordVerification.Success;
        }

        /// <summary>
        /// Spends the same time as checking a real password. Used when the user name does not
        /// exist, so the response time does not tell which user names are registered.
        /// </summary>
        public void VerifyDummy(string password) =>
            Derive(password ?? "", new byte[SaltSize], Iterations);

        private static byte[] Derive(string password, byte[] salt, int iterations) =>
            Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, HashSize);

        private static bool TryParse(string? stored, out int iterations, out byte[] salt, out byte[] hash)
        {
            iterations = 0;
            salt = hash = [];
            string[] parts = (stored ?? "").Split('$');
            if (parts.Length != 4 || parts[0] != Prefix) return false;
            if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out iterations)
                || iterations < MinimumIterations || iterations > MaximumIterations)
                return false;
            try
            {
                salt = Convert.FromBase64String(parts[2]);
                hash = Convert.FromBase64String(parts[3]);
            }
            catch (FormatException)
            {
                return false;
            }
            return salt.Length == SaltSize && hash.Length == HashSize;
        }
    }
}
