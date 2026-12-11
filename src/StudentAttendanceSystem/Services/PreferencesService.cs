using System;
using StudentAttendanceSystem.Repositories;

namespace StudentAttendanceSystem.Services
{
    public enum ThemeMode
    {
        Light,
        Dark
    }

    /// <summary>Remembers the user's choices between sessions.</summary>
    public class PreferencesService
    {
        private const string ThemeKey = "Theme";
        private const string LanguageKey = "Language";
        private readonly IPreferencesRepository _preferences;

        public PreferencesService(IPreferencesRepository preferences)
        {
            _preferences = preferences ?? throw new ArgumentNullException(nameof(preferences));
        }

        /// <summary>The saved theme, or <paramref name="fallback"/> when none was saved (or the value is unknown).</summary>
        public ThemeMode GetTheme(ThemeMode fallback) =>
            Enum.TryParse<ThemeMode>(_preferences.Get(ThemeKey), ignoreCase: true, out var mode) && Enum.IsDefined(mode)
                ? mode
                : fallback;

        /// <summary>Saves the theme. Failing to save a preference must never stop the application.</summary>
        public Localization.AppLanguage GetLanguage(Localization.AppLanguage fallback) =>
            Enum.TryParse<Localization.AppLanguage>(_preferences.Get(LanguageKey), ignoreCase: true, out var language) && Enum.IsDefined(language)
                ? language
                : fallback;

        public bool TrySaveLanguage(Localization.AppLanguage language)
        {
            try
            {
                _preferences.Set(LanguageKey, language.ToString());
                return true;
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        public bool TrySaveTheme(ThemeMode mode)
        {
            try
            {
                _preferences.Set(ThemeKey, mode.ToString());
                return true;
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
