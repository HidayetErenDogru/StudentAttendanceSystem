using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Data.Sqlite;
using StudentAttendanceSystem.Data;
using StudentAttendanceSystem.Models;

namespace StudentAttendanceSystem.Repositories
{
    /// <summary>The notification outbox: messages waiting to be sent, sent, failed or cancelled.</summary>
    public interface INotificationOutboxRepository
    {
        /// <summary>
        /// Puts the message in the outbox unless this notification was already created for the
        /// lesson (one SMS per student and lesson, one alert per lesson). The Notifications log and
        /// the outbox row are written in one transaction. Returns the new ID, or null if it existed.
        /// </summary>
        long? EnqueueOnce(NewOutboxMessage message, DateTime nowUtc);

        /// <summary>
        /// Takes up to <paramref name="max"/> messages that are due (pending and their time has come,
        /// or left "sending" by a program that stopped) and marks them as being sent until
        /// <paramref name="nowUtc"/> + <paramref name="lease"/>, so no other copy of the program sends them too.
        /// </summary>
        IReadOnlyList<OutboxMessage> ClaimDue(DateTime nowUtc, TimeSpan lease, int max, IReadOnlyCollection<long>? onlyIds = null);

        void MarkSent(long outboxId, DateTime nowUtc);

        /// <summary>Records a failed attempt: pending again at <paramref name="nextAttemptUtc"/>, or failed for good when it is null.</summary>
        void MarkAttemptFailed(long outboxId, int attempts, string error, DateTime? nextAttemptUtc);

        IReadOnlyList<OutboxMessage> Query(OutboxStatus? status, int max);

        OutboxSummary Summary();

        /// <summary>A failed or cancelled message becomes pending again, due at once, with new attempts. False if it is in another state.</summary>
        bool Retry(long outboxId, DateTime nowUtc);

        /// <summary>A pending or failed message is not sent. False if it is in another state.</summary>
        bool Cancel(long outboxId);

        /// <summary>Deletes sent and cancelled messages created before the cutoff (they hold names and phone numbers).</summary>
        int PurgeFinishedBefore(DateTime cutoffUtc);
    }

    public sealed class NotificationOutboxRepository : INotificationOutboxRepository
    {
        private const string TimeFormat = "yyyy-MM-dd HH:mm:ss";

        private static string Time(DateTime utc) => utc.ToString(TimeFormat, CultureInfo.InvariantCulture);

        private static DateTime? ReadTime(SqliteDataReader r, string column)
        {
            int i = r.GetOrdinal(column);
            return r.IsDBNull(i) ? null
                : DateTime.SpecifyKind(DateTime.ParseExact(r.GetString(i), TimeFormat, CultureInfo.InvariantCulture), DateTimeKind.Utc);
        }

        public long? EnqueueOnce(NewOutboxMessage m, DateTime nowUtc)
        {
            ArgumentNullException.ThrowIfNull(m);
            using var conn = Database.GetConnection();
            conn.Open();
            using var tx = conn.BeginTransaction();
            long? id = EnqueueOnce(conn, tx, m, nowUtc);
            if (id != null) tx.Commit();
            return id;
        }

        /// <summary>
        /// The same inside a transaction the caller owns and commits (the attendance save, so a
        /// lesson's records and its notifications are stored together or not at all).
        /// </summary>
        internal static long? EnqueueOnce(SqliteConnection conn, SqliteTransaction tx, NewOutboxMessage m, DateTime nowUtc)
        {
            ArgumentNullException.ThrowIfNull(m);
            using (var log = new SqliteCommand(@"
INSERT OR IGNORE INTO Notifications (Kind, CourseID, AttendanceDate, StudentID, SentAt)
VALUES (@kind, @cid, @date, @sid, @at);", conn, tx))
            {
                log.Parameters.AddWithValue("@kind", m.Kind.ToString());
                log.Parameters.AddWithValue("@cid", m.CourseID);
                log.Parameters.AddWithValue("@date", DbDate.ToDb(m.AttendanceDate));
                log.Parameters.AddWithValue("@sid", (object?)m.StudentID ?? DBNull.Value);
                log.Parameters.AddWithValue("@at", DateTime.Now.ToString(TimeFormat, CultureInfo.InvariantCulture));
                if (log.ExecuteNonQuery() == 0)
                    return null;            // already created for this lesson: nothing was written
            }

            using (var add = new SqliteCommand(@"
INSERT INTO Outbox (Kind, CourseID, CourseName, AttendanceDate, StudentID, Recipient, RecipientName, Address, Body, Count,
                    Status, Attempts, CreatedAt, NextAttemptAt)
VALUES (@kind, @cid, @course, @date, @sid, @to, @name, @address, @body, @count, 'Pending', 0, @now, @now);", conn, tx))
            {
                add.Parameters.AddWithValue("@kind", m.Kind.ToString());
                add.Parameters.AddWithValue("@cid", m.CourseID);
                add.Parameters.AddWithValue("@course", m.CourseName);
                add.Parameters.AddWithValue("@date", DbDate.ToDb(m.AttendanceDate));
                add.Parameters.AddWithValue("@sid", (object?)m.StudentID ?? DBNull.Value);
                add.Parameters.AddWithValue("@to", m.Recipient);
                add.Parameters.AddWithValue("@name", m.RecipientName);
                add.Parameters.AddWithValue("@address", (object?)m.Address ?? DBNull.Value);
                add.Parameters.AddWithValue("@body", m.Body);
                add.Parameters.AddWithValue("@count", m.Count);
                add.Parameters.AddWithValue("@now", Time(nowUtc));
                add.ExecuteNonQuery();
            }
            return conn.LastInsertRowId(tx);
        }

        public IReadOnlyList<OutboxMessage> ClaimDue(DateTime nowUtc, TimeSpan lease, int max, IReadOnlyCollection<long>? onlyIds = null)
        {
            using var conn = Database.GetConnection();
            conn.Open();
            // BEGIN IMMEDIATE: choosing and marking happen under one write lock.
            using var tx = conn.BeginTransaction(deferred: false);

            string due = "((Status = 'Pending' AND NextAttemptAt <= @now) OR (Status = 'Sending' AND LockedUntil <= @now))";
            var ids = new List<long>();
            using (var select = new SqliteCommand($"SELECT OutboxID FROM Outbox WHERE {due} ORDER BY OutboxID LIMIT @max;", conn, tx))
            {
                select.Parameters.AddWithValue("@now", Time(nowUtc));
                select.Parameters.AddWithValue("@max", onlyIds == null ? max : int.MaxValue);
                using var r = select.ExecuteReader();
                while (r.Read()) ids.Add(r.GetInt64(0));
            }
            if (onlyIds != null)
                ids = ids.Where(onlyIds.Contains).Take(max).ToList();

            foreach (long id in ids)
            {
                using var claim = new SqliteCommand("UPDATE Outbox SET Status = 'Sending', LockedUntil = @until WHERE OutboxID = @id;", conn, tx);
                claim.Parameters.AddWithValue("@until", Time(nowUtc + lease));
                claim.Parameters.AddWithValue("@id", id);
                claim.ExecuteNonQuery();
            }

            var claimed = ids.Count == 0 ? new List<OutboxMessage>() : Read(conn, tx, $"WHERE OutboxID IN ({string.Join(",", ids)}) ORDER BY OutboxID", null, int.MaxValue);
            tx.Commit();
            return claimed;
        }

        public void MarkSent(long outboxId, DateTime nowUtc) => Execute(
            "UPDATE Outbox SET Status = 'Sent', Attempts = Attempts + 1, SentAt = @now, NextAttemptAt = NULL, LockedUntil = NULL, LastError = NULL WHERE OutboxID = @id;",
            ("@now", Time(nowUtc)), ("@id", outboxId));

        public void MarkAttemptFailed(long outboxId, int attempts, string error, DateTime? nextAttemptUtc) => Execute(@"
UPDATE Outbox SET Status = CASE WHEN @next IS NULL THEN 'Failed' ELSE 'Pending' END,
                  Attempts = @attempts, NextAttemptAt = @next, LockedUntil = NULL, LastError = @error
WHERE OutboxID = @id;",
            ("@next", nextAttemptUtc is DateTime next ? Time(next) : DBNull.Value), ("@attempts", attempts),
            ("@error", error.Length > 500 ? error[..500] : error), ("@id", outboxId));

        public IReadOnlyList<OutboxMessage> Query(OutboxStatus? status, int max)
        {
            using var conn = Database.GetConnection();
            conn.Open();
            return Read(conn, null, status == null ? "ORDER BY OutboxID DESC" : "WHERE Status = @status ORDER BY OutboxID DESC", status?.ToString(), max);
        }

        public OutboxSummary Summary()
        {
            using var conn = Database.GetConnection();
            conn.Open();
            var counts = new Dictionary<string, int>();
            using var cmd = new SqliteCommand("SELECT Status, COUNT(*) FROM Outbox GROUP BY Status;", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read()) counts[r.GetString(0)] = r.GetInt32(1);
            int Get(OutboxStatus s) => counts.TryGetValue(s.ToString(), out int n) ? n : 0;
            return new OutboxSummary(Get(OutboxStatus.Pending), Get(OutboxStatus.Sending), Get(OutboxStatus.Sent), Get(OutboxStatus.Failed), Get(OutboxStatus.Cancelled));
        }

        public bool Retry(long outboxId, DateTime nowUtc) => Execute(
            "UPDATE Outbox SET Status = 'Pending', Attempts = 0, NextAttemptAt = @now, LockedUntil = NULL WHERE OutboxID = @id AND Status IN ('Failed', 'Cancelled');",
            ("@now", Time(nowUtc)), ("@id", outboxId)) == 1;

        public bool Cancel(long outboxId) => Execute(
            "UPDATE Outbox SET Status = 'Cancelled', NextAttemptAt = NULL, LockedUntil = NULL WHERE OutboxID = @id AND Status IN ('Pending', 'Failed');",
            ("@id", outboxId)) == 1;

        public int PurgeFinishedBefore(DateTime cutoffUtc) => Execute(
            "DELETE FROM Outbox WHERE Status IN ('Sent', 'Cancelled') AND CreatedAt < @cutoff;", ("@cutoff", Time(cutoffUtc)));

        private static int Execute(string sql, params (string Name, object Value)[] parameters)
        {
            using var conn = Database.GetConnection();
            conn.Open();
            using var cmd = new SqliteCommand(sql, conn);
            foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
            return cmd.ExecuteNonQuery();
        }

        private static List<OutboxMessage> Read(SqliteConnection conn, SqliteTransaction? tx, string where, string? status, int max)
        {
            using var cmd = new SqliteCommand($@"
SELECT OutboxID, Kind, CourseID, CourseName, AttendanceDate, StudentID, Recipient, RecipientName, Address, Body, Count,
       Status, Attempts, CreatedAt, NextAttemptAt, SentAt, LastError
FROM Outbox {where} LIMIT @max;", conn, tx);
            if (status != null) cmd.Parameters.AddWithValue("@status", status);
            cmd.Parameters.AddWithValue("@max", max);
            var list = new List<OutboxMessage>();
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new OutboxMessage(
                    r.GetInt64(0),
                    Enum.Parse<NotificationKind>(r.GetString(1)),
                    r.GetInt32(2),
                    r.GetString(3),
                    DbDate.FromDb(r.GetString(4)),
                    r.IsDBNull(5) ? null : r.GetInt32(5),
                    r.GetString(6),
                    r.GetString(7),
                    r.IsDBNull(8) ? null : r.GetString(8),
                    r.GetString(9),
                    r.GetInt32(10),
                    Enum.Parse<OutboxStatus>(r.GetString(11)),
                    r.GetInt32(12),
                    ReadTime(r, "CreatedAt")!.Value,
                    ReadTime(r, "NextAttemptAt"),
                    ReadTime(r, "SentAt"),
                    r.IsDBNull(16) ? null : r.GetString(16)));
            }
            return list;
        }
    }
}
