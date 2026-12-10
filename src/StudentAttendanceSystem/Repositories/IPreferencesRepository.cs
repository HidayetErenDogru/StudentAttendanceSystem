namespace StudentAttendanceSystem.Repositories
{
    /// <summary>Small user settings (for example the colour theme), kept outside the attendance database.</summary>
    public interface IPreferencesRepository
    {
        string? Get(string key);
        void Set(string key, string value);
    }
}
