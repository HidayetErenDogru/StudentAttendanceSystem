using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Globalization;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    public class UserRepository : IUserRepository
    {
        private const string Columns =
            "UserID, UserName, DisplayName, Role, PasswordHash, IsActive, MustChangePassword, " +
            "FailedLoginCount, LockoutUntil, RecoveryCodeHash, CreatedAt, LastLoginAt";

        /// <summary>UTC times are stored as ISO 8601 text, independent of the Windows culture.</summary>
        private const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

        public int Count()
        {
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = new SQLiteCommand("SELECT COUNT(*) FROM Users;", conn);
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        public UserAccount? FindByUserName(string userName) =>
            QuerySingle($"SELECT {Columns} FROM Users WHERE UserName = @value;", userName);

        public UserAccount? GetById(int userId) =>
            QuerySingle($"SELECT {Columns} FROM Users WHERE UserID = @value;", userId);

        public bool TryAddFirstUser(UserAccount user)
        {
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = new SQLiteCommand(@"
INSERT INTO Users (UserName, DisplayName, Role, PasswordHash, IsActive, MustChangePassword, RecoveryCodeHash, CreatedAt)
SELECT @name, @display, @role, @hash, @active, @mustChange, @recovery, @created
WHERE NOT EXISTS (SELECT 1 FROM Users);", conn);
            AddParameters(cmd, user);
            int added = cmd.ExecuteNonQuery();
            if (added == 1) user.UserID = (int)conn.LastInsertRowId;
            return added == 1;
        }

        public void Add(UserAccount user)
        {
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = new SQLiteCommand(@"
INSERT INTO Users (UserName, DisplayName, Role, PasswordHash, IsActive, MustChangePassword, RecoveryCodeHash, CreatedAt)
VALUES (@name, @display, @role, @hash, @active, @mustChange, @recovery, @created);", conn);
            AddParameters(cmd, user);
            try
            {
                cmd.ExecuteNonQuery();
            }
            catch (SQLiteException ex) when ((ex.ResultCode == SQLiteErrorCode.Constraint || ex.ResultCode == SQLiteErrorCode.Constraint_Unique)
                                             && ex.Message.Contains("Users.UserName", StringComparison.OrdinalIgnoreCase))
            {
                throw new DuplicateUserNameException(user.UserName, ex);
            }
            user.UserID = (int)conn.LastInsertRowId;
        }

        public void RecordFailedLogin(int userId, int failedLoginCount, DateTime? lockoutUntil) =>
            Execute("UPDATE Users SET FailedLoginCount = @count, LockoutUntil = @until WHERE UserID = @id;", userId,
                ("@count", failedLoginCount), ("@until", ToDb(lockoutUntil)));

        public void RecordSuccessfulLogin(int userId, DateTime at) =>
            Execute("UPDATE Users SET FailedLoginCount = 0, LockoutUntil = NULL, LastLoginAt = @at WHERE UserID = @id;", userId,
                ("@at", ToDb(at)));

        public void SetPassword(int userId, string passwordHash, bool mustChangePassword) =>
            Execute(@"UPDATE Users SET PasswordHash = @hash, MustChangePassword = @mustChange,
                      FailedLoginCount = 0, LockoutUntil = NULL WHERE UserID = @id;", userId,
                ("@hash", passwordHash), ("@mustChange", mustChangePassword ? 1 : 0));

        public void SetRecoveryCodeHash(int userId, string? recoveryCodeHash) =>
            Execute("UPDATE Users SET RecoveryCodeHash = @recovery WHERE UserID = @id;", userId,
                ("@recovery", (object?)recoveryCodeHash ?? DBNull.Value));

        public List<UserAccount> GetAll()
        {
            var list = new List<UserAccount>();
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = new SQLiteCommand($"SELECT {Columns} FROM Users ORDER BY DisplayName COLLATE NOCASE, UserName;", conn);
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) list.Add(Map(reader));
            return list;
        }

        public int CountActiveAdministrators()
        {
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = new SQLiteCommand("SELECT COUNT(*) FROM Users WHERE Role = 'Admin' AND IsActive = 1;", conn);
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        public int Update(int userId, string displayName, UserRole role, bool isActive) =>
            Execute("UPDATE Users SET DisplayName = @display, Role = @role, IsActive = @active WHERE UserID = @id;", userId,
                ("@display", displayName), ("@role", role.ToString()), ("@active", isActive ? 1 : 0));

        public int Delete(int userId) =>
            Execute("DELETE FROM Users WHERE UserID = @id;", userId);

        /// <summary>Error raised by the V5 triggers that keep one active administrator.</summary>
        private const string LastAdminTrigger = "LAST_ACTIVE_ADMIN";

        private static void AddParameters(SQLiteCommand cmd, UserAccount user)
        {
            cmd.Parameters.AddWithValue("@name", user.UserName);
            cmd.Parameters.AddWithValue("@display", user.DisplayName);
            cmd.Parameters.AddWithValue("@role", user.Role.ToString());
            cmd.Parameters.AddWithValue("@hash", user.PasswordHash);
            cmd.Parameters.AddWithValue("@active", user.IsActive ? 1 : 0);
            cmd.Parameters.AddWithValue("@mustChange", user.MustChangePassword ? 1 : 0);
            cmd.Parameters.AddWithValue("@recovery", (object?)user.RecoveryCodeHash ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@created", ToDb(user.CreatedAt));
        }

        private static int Execute(string sql, int userId, params (string Name, object Value)[] parameters)
        {
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = new SQLiteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@id", userId);
            foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
            try
            {
                return cmd.ExecuteNonQuery();
            }
            catch (SQLiteException ex) when (ex.Message.Contains(LastAdminTrigger, StringComparison.Ordinal))
            {
                throw new LastAdministratorException(ex);
            }
        }

        private static UserAccount? QuerySingle(string sql, object value)
        {
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = new SQLiteCommand(sql, conn);
            cmd.Parameters.AddWithValue("@value", value);
            using var reader = cmd.ExecuteReader();
            return reader.Read() ? Map(reader) : null;
        }

        private static UserAccount Map(SQLiteDataReader reader) =>
            new UserAccount
            {
                UserID = reader.GetInt32(0),
                UserName = reader.GetString(1),
                DisplayName = reader.GetString(2),
                Role = Enum.Parse<UserRole>(reader.GetString(3)),
                PasswordHash = reader.GetString(4),
                IsActive = reader.GetInt64(5) == 1,
                MustChangePassword = reader.GetInt64(6) == 1,
                FailedLoginCount = reader.GetInt32(7),
                LockoutUntil = FromDb(reader.IsDBNull(8) ? null : reader.GetString(8)),
                RecoveryCodeHash = reader.IsDBNull(9) ? null : reader.GetString(9),
                CreatedAt = FromDb(reader.GetString(10)) ?? DateTime.MinValue,
                LastLoginAt = FromDb(reader.IsDBNull(11) ? null : reader.GetString(11)),
            };

        private static object ToDb(DateTime? utc) =>
            utc is DateTime t ? (t.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(t, DateTimeKind.Utc) : t.ToUniversalTime()).ToString(TimeFormat, CultureInfo.InvariantCulture) : DBNull.Value;

        private static DateTime? FromDb(string? text) =>
            text == null ? null
                : DateTime.ParseExact(text, TimeFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
    }
}
