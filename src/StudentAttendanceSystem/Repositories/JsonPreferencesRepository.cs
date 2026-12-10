using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace StudentAttendanceSystem.Repositories
{
    /// <summary>
    /// Stores preferences in a small JSON file. The database schema is not involved, and a missing
    /// or damaged file simply means "no preferences yet".
    /// </summary>
    public class JsonPreferencesRepository : IPreferencesRepository
    {
        private readonly string _path;

        public JsonPreferencesRepository(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A file path is required.", nameof(path));
            _path = path;
        }

        public string? Get(string key) => Load().TryGetValue(key, out var value) ? value : null;

        public void Set(string key, string value)
        {
            var values = Load();
            values[key] = value;

            string? folder = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            // Write to a temporary file first so a crash never leaves a half-written file behind.
            string temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(values, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, _path, overwrite: true);
        }

        private Dictionary<string, string> Load()
        {
            try
            {
                if (!File.Exists(_path)) return new();
                return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_path)) ?? new();
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                return new();
            }
        }
    }
}
