using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Text;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    /// <summary>Which audit entries to read. Empty values do not filter.</summary>
    public sealed record AuditFilter(
        DateTime? FromUtc = null,
        DateTime? ToUtc = null,
        string? UserName = null,
        AuditAction? Action = null,
        AuditOutcome? Outcome = null,
        string? Text = null);

    /// <summary>
    /// The audit log. Entries can only be added and read: there is deliberately no method to
    /// change or remove one, and the database refuses it too (V6 triggers).
    /// </summary>
    public interface IAuditLogRepository
    {
        /// <summary>Adds the entry at the end of the hash chain, in one transaction.</summary>
        AuditEntry Append(AuditRecord record);

        /// <summary>The newest entries that match, at most <paramref name="limit"/>.</summary>
        List<AuditEntry> Query(AuditFilter filter, int limit);

        int Count(AuditFilter filter);

        /// <summary>Every entry, oldest first (for checking the hash chain).</summary>
        IEnumerable<AuditEntry> ReadAll();

        /// <summary>User names that appear in the log, for the filter.</summary>
        List<string> GetUserNames();
    }

    public class AuditLogRepository : IAuditLogRepository
    {
        private const string Columns =
            "AuditID, OccurredAt, UserID, UserName, Action, Outcome, EntityType, EntityID, Details, PreviousHash, Hash";

        public AuditEntry Append(AuditRecord record)
        {
            ArgumentNullException.ThrowIfNull(record);
            using var conn = Database.GetConnection();
            conn.Open();
            // Serializable starts an IMMEDIATE transaction: the write lock is taken before the last
            // entry is read, so two writers can not both chain to the same entry.
            using var tx = conn.BeginTransaction(System.Data.IsolationLevel.Serializable);
            try
            {
                long lastId = 0;
                string previous = AuditChain.Genesis;
                using (var last = new SqliteCommand("SELECT AuditID, Hash FROM AuditLog ORDER BY AuditID DESC LIMIT 1;", conn, tx))
                using (var r = last.ExecuteReader())
                {
                    if (r.Read())
                    {
                        lastId = r.GetInt64(0);
                        previous = r.GetString(1);
                    }
                }

                long id = lastId + 1;
                string hash = AuditChain.Hash(id, previous, record);
                using (var insert = new SqliteCommand($@"
INSERT INTO AuditLog ({Columns})
VALUES (@id, @at, @userId, @userName, @action, @outcome, @entityType, @entityId, @details, @previous, @hash);", conn, tx))
                {
                    insert.Parameters.AddWithValue("@id", id);
                    insert.Parameters.AddWithValue("@at", record.OccurredAtUtc.ToString(AuditChain.TimeFormat, CultureInfo.InvariantCulture));
                    insert.Parameters.AddWithValue("@userId", (object?)record.UserID ?? DBNull.Value);
                    insert.Parameters.AddWithValue("@userName", (object?)record.UserName ?? DBNull.Value);
                    insert.Parameters.AddWithValue("@action", record.Action.ToString());
                    insert.Parameters.AddWithValue("@outcome", record.Outcome.ToString());
                    insert.Parameters.AddWithValue("@entityType", (object?)record.EntityType ?? DBNull.Value);
                    insert.Parameters.AddWithValue("@entityId", (object?)record.EntityID ?? DBNull.Value);
                    insert.Parameters.AddWithValue("@details", (object?)record.Details ?? DBNull.Value);
                    insert.Parameters.AddWithValue("@previous", previous);
                    insert.Parameters.AddWithValue("@hash", hash);
                    insert.ExecuteNonQuery();
                }
                tx.Commit();
                return new AuditEntry(id, record.OccurredAtUtc, record.UserID, record.UserName, record.Action, record.Outcome,
                    record.EntityType, record.EntityID, record.Details, previous, hash);
            }
            catch
            {
                tx.Rollback();
                throw;
            }
        }

        public List<AuditEntry> Query(AuditFilter filter, int limit)
        {
            var (where, parameters) = Where(filter);
            var list = new List<AuditEntry>();
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = new SqliteCommand($"SELECT {Columns} FROM AuditLog{where} ORDER BY AuditID DESC LIMIT @limit;", conn);
            foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
            cmd.Parameters.AddWithValue("@limit", Math.Max(0, limit));
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(Map(r));
            return list;
        }

        public int Count(AuditFilter filter)
        {
            var (where, parameters) = Where(filter);
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = new SqliteCommand($"SELECT COUNT(*) FROM AuditLog{where};", conn);
            foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        public IEnumerable<AuditEntry> ReadAll()
        {
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = new SqliteCommand($"SELECT {Columns} FROM AuditLog ORDER BY AuditID;", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read()) yield return Map(r);
        }

        public List<string> GetUserNames()
        {
            var list = new List<string>();
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = new SqliteCommand("SELECT DISTINCT UserName FROM AuditLog WHERE UserName IS NOT NULL ORDER BY UserName COLLATE NOCASE;", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(r.GetString(0));
            return list;
        }

        /// <summary>The WHERE clause of a filter; every value is a parameter.</summary>
        private static (string Sql, List<(string, object)> Parameters) Where(AuditFilter f)
        {
            var conditions = new List<string>();
            var parameters = new List<(string, object)>();
            if (f.FromUtc is DateTime from)
            {
                conditions.Add("OccurredAt >= @from");
                parameters.Add(("@from", from.ToString(AuditChain.TimeFormat, CultureInfo.InvariantCulture)));
            }
            if (f.ToUtc is DateTime to)
            {
                conditions.Add("OccurredAt < @to");
                parameters.Add(("@to", to.ToString(AuditChain.TimeFormat, CultureInfo.InvariantCulture)));
            }
            if (!string.IsNullOrEmpty(f.UserName))
            {
                conditions.Add("UserName = @user COLLATE NOCASE");
                parameters.Add(("@user", f.UserName));
            }
            if (f.Action is AuditAction action)
            {
                conditions.Add("Action = @action");
                parameters.Add(("@action", action.ToString()));
            }
            if (f.Outcome is AuditOutcome outcome)
            {
                conditions.Add("Outcome = @outcome");
                parameters.Add(("@outcome", outcome.ToString()));
            }
            if (!string.IsNullOrWhiteSpace(f.Text))
            {
                conditions.Add(@"(IFNULL(UserName, '') LIKE @text ESCAPE '\' OR Action LIKE @text ESCAPE '\'
                    OR Outcome LIKE @text ESCAPE '\' OR IFNULL(EntityType, '') LIKE @text ESCAPE '\'
                    OR IFNULL(CAST(EntityID AS TEXT), '') LIKE @text ESCAPE '\' OR IFNULL(Details, '') LIKE @text ESCAPE '\')");
                parameters.Add(("@text", "%" + EscapeLike(f.Text.Trim()) + "%"));
            }
            return (conditions.Count == 0 ? "" : " WHERE " + string.Join(" AND ", conditions), parameters);
        }

        private static string EscapeLike(string text)
        {
            var sb = new StringBuilder();
            foreach (char c in text)
            {
                if (c is '%' or '_' or '\\') sb.Append('\\');
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static AuditEntry Map(SqliteDataReader r) => new(
            r.GetInt64(0),
            DateTime.ParseExact(r.GetString(1), AuditChain.TimeFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
            r.IsDBNull(2) ? null : r.GetInt32(2),
            r.IsDBNull(3) ? null : r.GetString(3),
            Enum.Parse<AuditAction>(r.GetString(4)),
            Enum.Parse<AuditOutcome>(r.GetString(5)),
            r.IsDBNull(6) ? null : r.GetString(6),
            r.IsDBNull(7) ? null : r.GetInt32(7),
            r.IsDBNull(8) ? null : r.GetString(8),
            r.GetString(9),
            r.GetString(10));
    }
}
