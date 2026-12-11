using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace StudentAttendanceSystem.Data
{
    /// <summary>
    /// The 256-bit key that encrypts the database file, and its recovery-key form: the same key
    /// written as 52 Crockford base32 characters plus a 3-character checksum, in groups of five
    /// (for example <c>7K2QX-...</c>), so an administrator can write it down and type it back.
    /// </summary>
    public static class DatabaseKey
    {
        public const int Size = 32;
        public const int GroupSize = 5;

        /// <summary>Crockford base32: no I, L, O or U, so letters can not be mistaken for digits.</summary>
        public const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

        private const int KeyChars = 52;       // ceil(256 / 5)
        private const int CheckChars = 3;      // 15 bits of SHA-256: catches typing mistakes

        public static byte[] Generate() => RandomNumberGenerator.GetBytes(Size);

        /// <summary>The key as SQLite3 Multiple Ciphers expects a raw key (no key derivation).</summary>
        public static string ToSqlitePassword(byte[] key)
        {
            CheckSize(key);
            return "raw:" + Convert.ToHexString(key);
        }

        /// <summary>"XXXXX-XXXXX-..." (11 groups).</summary>
        public static string ToRecoveryKey(byte[] key)
        {
            CheckSize(key);
            string text = Encode(key, KeyChars) + Encode(SHA256.HashData(key), CheckChars);
            return string.Join("-", Enumerable.Range(0, (text.Length + GroupSize - 1) / GroupSize)
                .Select(i => text.Substring(i * GroupSize, Math.Min(GroupSize, text.Length - i * GroupSize))));
        }

        /// <summary>
        /// Reads a recovery key as typed: case, spaces and dashes do not matter, and O, I and L
        /// are read as 0, 1 and 1. Returns null if it is incomplete or the checksum is wrong.
        /// </summary>
        public static byte[]? TryParseRecoveryKey(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var clean = new StringBuilder();
            foreach (char raw in text.ToUpperInvariant())
            {
                if (raw is ' ' or '-' or '\t') continue;
                char c = raw switch { 'O' => '0', 'I' or 'L' => '1', _ => raw };
                if (Alphabet.IndexOf(c) < 0) return null;
                clean.Append(c);
            }
            if (clean.Length != KeyChars + CheckChars) return null;

            byte[]? key = Decode(clean.ToString(0, KeyChars), Size);
            if (key == null) return null;
            return Encode(SHA256.HashData(key), CheckChars) == clean.ToString(KeyChars, CheckChars) ? key : null;
        }

        /// <summary>The first <paramref name="chars"/> base32 characters of the bytes (big-endian bit order).</summary>
        private static string Encode(byte[] bytes, int chars)
        {
            var text = new StringBuilder(chars);
            for (int i = 0; i < chars; i++)
            {
                int value = 0;
                for (int b = 0; b < 5; b++)
                {
                    int bit = i * 5 + b;
                    int set = bit < bytes.Length * 8 ? (bytes[bit / 8] >> (7 - bit % 8)) & 1 : 0;
                    value = (value << 1) | set;
                }
                text.Append(Alphabet[value]);
            }
            return text.ToString();
        }

        private static byte[]? Decode(string text, int size)
        {
            var bytes = new byte[size];
            for (int i = 0; i < text.Length; i++)
            {
                int value = Alphabet.IndexOf(text[i]);
                for (int b = 0; b < 5; b++)
                {
                    int bit = i * 5 + b;
                    int set = (value >> (4 - b)) & 1;
                    if (bit >= size * 8)
                    {
                        if (set != 0) return null;     // padding bits must be zero
                        continue;
                    }
                    if (set != 0) bytes[bit / 8] |= (byte)(1 << (7 - bit % 8));
                }
            }
            return bytes;
        }

        private static void CheckSize(byte[] key)
        {
            ArgumentNullException.ThrowIfNull(key);
            if (key.Length != Size) throw new ArgumentException($"A database key has {Size} bytes.", nameof(key));
        }
    }
}
