using StudentAttendanceSystem.Data;

namespace StudentAttendanceSystem.Repositories
{
    /// <summary>The recovery key of the open database and whether an administrator has stored it.</summary>
    public interface IDatabaseKeyRepository
    {
        string GetRecoveryKey();
        bool IsRecoveryKeyConfirmed();
        void ConfirmRecoveryKey();
    }

    public sealed class DatabaseKeyRepository : IDatabaseKeyRepository
    {
        public string GetRecoveryKey() => Database.GetRecoveryKey();

        public bool IsRecoveryKeyConfirmed() => Database.IsRecoveryKeyConfirmed();

        public void ConfirmRecoveryKey() => Database.ConfirmRecoveryKey();
    }
}
