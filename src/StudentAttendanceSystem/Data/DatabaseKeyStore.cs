using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StudentAttendanceSystem.Data
{
    /// <summary>Protects the database key at rest. The application uses Windows DPAPI.</summary>
    public interface IKeyProtector
    {
        /// <summary>Stored in the key file, e.g. "DPAPI-LocalMachine".</summary>
        string Name { get; }
        byte[] Protect(byte[] data);
        /// <exception cref="CryptographicException">The data can not be unprotected here (another computer, damaged file).</exception>
        byte[] Unprotect(byte[] data);
    }

    /// <summary>
    /// Windows DPAPI with the computer's key (LocalMachine scope): every Windows account on this
    /// computer can unprotect it, no other computer can. The application-specific entropy keeps
    /// other programs from unprotecting it by accident.
    /// </summary>
    public sealed class DpapiKeyProtector : IKeyProtector
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("StudentAttendanceSystem/DatabaseKey/v1");

        public static DpapiKeyProtector LocalMachine { get; } = new();

        public string Name => "DPAPI-LocalMachine";

        public byte[] Protect(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.LocalMachine);

        public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.LocalMachine);
    }

    /// <summary>Why the stored key could not be used.</summary>
    public enum KeyProblem
    {
        /// <summary>There is no key file next to the database.</summary>
        Missing,
        /// <summary>The key file is damaged or was protected on another computer.</summary>
        Unreadable,
        /// <summary>The key file is readable, but its key does not open this database.</summary>
        WrongKey
    }

    /// <summary>
    /// The key file next to the database (<c>attendance.db.key</c>). It holds the database key
    /// only in protected form, never in clear text, and whether an administrator has confirmed
    /// that the recovery key is stored somewhere safe.
    /// </summary>
    public sealed class DatabaseKeyStore
    {
        private const int CurrentFormat = 1;

        private readonly IKeyProtector _protector;

        public DatabaseKeyStore(string path, IKeyProtector protector)
        {
            Path = path ?? throw new ArgumentNullException(nameof(path));
            _protector = protector ?? throw new ArgumentNullException(nameof(protector));
        }

        public string Path { get; }

        public bool Exists => File.Exists(Path);

        /// <summary>The key, or null with the reason why it can not be read.</summary>
        public byte[]? TryLoad(out KeyProblem problem)
        {
            problem = KeyProblem.Missing;
            if (!Exists) return null;

            problem = KeyProblem.Unreadable;
            try
            {
                var file = Read();
                if (file?.Format != CurrentFormat || string.IsNullOrEmpty(file.ProtectedKey)) return null;
                byte[] key = _protector.Unprotect(Convert.FromBase64String(file.ProtectedKey));
                return key.Length == DatabaseKey.Size ? key : null;
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException or IOException)
            {
                return null;
            }
        }

        /// <summary>Writes the key file (protected), replacing an existing one in one step.</summary>
        public void Save(byte[] key, bool recoveryKeyConfirmed)
        {
            var file = new KeyFile
            {
                Format = CurrentFormat,
                Protection = _protector.Name,
                ProtectedKey = Convert.ToBase64String(_protector.Protect(key)),
                RecoveryKeyConfirmed = recoveryKeyConfirmed,
                CreatedUtc = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture)
            };
            Write(file);
        }

        public bool IsRecoveryKeyConfirmed()
        {
            try { return Read()?.RecoveryKeyConfirmed == true; }
            catch (Exception ex) when (ex is JsonException or IOException) { return false; }
        }

        public void SetRecoveryKeyConfirmed()
        {
            var file = Read() ?? throw new InvalidOperationException("The key file does not exist.");
            file.RecoveryKeyConfirmed = true;
            Write(file);
        }

        private KeyFile? Read() =>
            File.Exists(Path) ? JsonSerializer.Deserialize<KeyFile>(File.ReadAllText(Path)) : null;

        private void Write(KeyFile file)
        {
            string temp = Path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(file, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, Path, overwrite: true);
        }

        private sealed class KeyFile
        {
            public int Format { get; set; }
            public string? Protection { get; set; }
            public string? ProtectedKey { get; set; }
            public bool RecoveryKeyConfirmed { get; set; }
            public string? CreatedUtc { get; set; }
        }
    }
}
