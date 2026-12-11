using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using StudentAttendanceSystem.Models;
using StudentAttendanceSystem.Repositories;
using StudentAttendanceSystem.Localization;

namespace StudentAttendanceSystem.Services
{
    /// <summary>
    /// Builds attendance reports and writes them as Excel, PDF or CSV files. Administrators report on
    /// every course, instructors on their own courses only (permission <see cref="Permission.ExportReports"/>).
    /// Every export is audited without names or the file path.
    /// </summary>
    public sealed class ReportService
    {
        /// <summary>Longest period of one report.</summary>
        public const int MaxYears = 10;

        private readonly IReportRepository _reports;
        private readonly Authorizer _access;
        private readonly IReadOnlyList<IReportWriter> _writers;
        private readonly TimeProvider _clock;

        public ReportService(IReportRepository reports, Authorizer access, IReadOnlyList<IReportWriter> writers, TimeProvider? clock = null)
        {
            _reports = reports ?? throw new ArgumentNullException(nameof(reports));
            _access = access ?? throw new ArgumentNullException(nameof(access));
            _writers = writers ?? throw new ArgumentNullException(nameof(writers));
            _clock = clock ?? TimeProvider.System;
        }

        public IReadOnlyList<ReportFormat> Formats => _writers.Select(w => w.Format).ToList();

        /// <summary>The title in the language of the interface.</summary>
        public static string Title(ReportKind kind) => L.T(EnglishTitle(kind));

        /// <summary>The title in English, for the audit log.</summary>
        private static string EnglishTitle(ReportKind kind) => kind switch
        {
            ReportKind.StudentSummary => "Student attendance summary",
            ReportKind.CourseSummary => "Course attendance summary",
            _ => "Attendance records"
        };

        /// <summary>Checks the request; an empty list means it is valid.</summary>
        public static List<string> Validate(ReportRequest request)
        {
            var errors = new List<string>();
            if (request.From.Date > request.To.Date)
                errors.Add(L.T("The start date must not be after the end date."));
            else if (request.To.Date > request.From.Date.AddYears(MaxYears))
                errors.Add(L.F("A report can cover at most {0} years.", MaxYears));
            return errors;
        }

        /// <summary>The report, for showing on screen or writing to a file.</summary>
        public ReportTable Build(ReportRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            var user = request.CourseId is int courseId
                ? _access.RequireCourse(Permission.ExportReports, courseId)
                : _access.Require(Permission.ExportReports);
            var errors = Validate(request);
            if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors), nameof(request));

            int? scope = _access.CourseScope(user);
            DateTime from = request.From.Date, to = request.To.Date;
            var now = _clock.GetLocalNow().DateTime;
            string? courseName = request.CourseId == null ? null
                : _reports.GetCourseRows(from, to, request.CourseId, scope).Select(c => Course(c.CourseCode, c.CourseName)).FirstOrDefault();
            var subtitle = Subtitle(request, scope, courseName);

            return request.Kind switch
            {
                ReportKind.StudentSummary => StudentSummary(_reports.GetStudentRows(from, to, request.CourseId, scope), subtitle, now),
                ReportKind.CourseSummary => CourseSummary(_reports.GetCourseRows(from, to, request.CourseId, scope),
                    _reports.GetStudentRows(from, to, request.CourseId, scope), subtitle, now),
                _ => Records(_reports.GetRecords(from, to, request.CourseId, scope), subtitle, now)
            };
        }

        /// <summary>
        /// Writes the report to <paramref name="path"/>. The file is written next to it first and
        /// then moved into place, so a failure never leaves half a report.
        /// </summary>
        public ServiceResult Export(ReportRequest request, ReportFormat format, string path)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            var writer = _writers.FirstOrDefault(w => w.Format == format)
                ?? throw new ArgumentException($"There is no {ReportFormats.Name(format)} writer.", nameof(format));
            var errors = Validate(request);
            if (errors.Count > 0) return ServiceResult.Invalid(errors);

            var table = Build(request);
            string what = Describe(request, format, table.Rows.Count);
            string temp = path + ".writing";
            try
            {
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                    writer.Write(table, stream);
                File.Move(temp, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _access.Audit.Record(AuditAction.ReportExported, AuditOutcome.Failure, "Report", request.CourseId, what + ": file not written");
                return ServiceResult.Invalid([L.T("The file could not be written. If it is open in another program, close it and try again, or choose another folder.")]);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* left for the user to delete */ }
            }
            _access.Audit.Record(AuditAction.ReportExported, AuditOutcome.Success, "Report", request.CourseId, what);
            return ServiceResult.Success();
        }

        /// <summary>A file name for the report, e.g. "course-attendance-summary_2026-09-01_2026-12-11.xlsx".</summary>
        public string SuggestedFileName(ReportRequest request, ReportFormat format)
        {
            string extension = _writers.FirstOrDefault(w => w.Format == format)?.Extension ?? "";
            string name = Title(request.Kind).ToLower(L.Culture).Replace(' ', '-');
            return string.Create(CultureInfo.InvariantCulture, $"{name}_{request.From:yyyy-MM-dd}_{request.To:yyyy-MM-dd}{extension}");
        }

        private static string Describe(ReportRequest request, ReportFormat format, int rows) =>
            string.Create(CultureInfo.InvariantCulture,
                $"{EnglishTitle(request.Kind)}, {ReportFormats.Name(format)}, {rows} rows, {request.From:yyyy-MM-dd} to {request.To:yyyy-MM-dd}, " +
                $"{(request.CourseId is int id ? $"course #{id}" : "all courses")}");

        private static List<string> Subtitle(ReportRequest request, int? scope, string? courseName) =>
        [
            L.F("Period: {0} to {1}", request.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), request.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            L.F("Course: {0}", courseName ?? (scope == null ? L.T("All courses") : L.T("All of your courses")))
        ];

        private static string Course(string code, string name) => string.IsNullOrEmpty(code) ? name : $"{code} {name}";

        public static string AbsenceStatus(int totalAbsences) => DashboardService.RiskFor(totalAbsences) switch
        {
            AbsenceRisk.Failed => L.T("Failed", "course result"),
            AbsenceRisk.LastWarning => L.T("No absences left"),
            AbsenceRisk.OneLeft => L.T("1 absence left"),
            _ => L.T("OK")
        };

        private static ReportTable StudentSummary(List<ReportStudentRow> rows, IReadOnlyList<string> subtitle, DateTime now)
        {
            ReportColumn[] columns =
            [
                new(L.T("Course"), ReportColumnKind.Text, 2.2f), new(L.T("Student number"), ReportColumnKind.Text, 1.2f), new(L.T("Full name"), ReportColumnKind.Text, 2f),
                new(L.T("Present"), ReportColumnKind.Number, 0.8f), new(L.T("Absent"), ReportColumnKind.Number, 0.8f), new(L.T("Excused"), ReportColumnKind.Number, 0.8f),
                new(L.T("Attendance rate"), ReportColumnKind.Percent, 1f), new(L.T("Absences (all lessons)"), ReportColumnKind.Number, 1.1f),
                new(L.T("Absences left"), ReportColumnKind.Number, 0.9f), new(L.T("Absence status"), ReportColumnKind.Text, 1.3f)
            ];
            var data = rows.Select(r => (IReadOnlyList<object?>)new object?[]
            {
                Course(r.CourseCode, r.CourseName), r.StudentNumber, r.FullName, r.Present, r.Absent, r.Excused,
                DashboardService.Rate(r.Present, r.Present + r.Absent + r.Excused), r.TotalAbsences,
                Math.Max(0, AbsencePolicy.RemainingAbsences(r.TotalAbsences)), AbsenceStatus(r.TotalAbsences)
            }).ToList();
            return new ReportTable(ReportKind.StudentSummary, Title(ReportKind.StudentSummary),
                subtitle,
                now, columns, data,
                L.F("Present, absent and excused count the lessons of the period. Absences (all lessons) count every saved lesson of the course; more than {0} absences fail the course. Excused absences do not count.",
                    AbsencePolicy.MaxAllowedAbsences));
        }

        private static ReportTable CourseSummary(List<ReportCourseRow> rows, List<ReportStudentRow> students, IReadOnlyList<string> subtitle, DateTime now)
        {
            var failed = students.Where(s => AbsencePolicy.IsFailed(s.TotalAbsences)).GroupBy(s => s.CourseID).ToDictionary(g => g.Key, g => g.Count());
            ReportColumn[] columns =
            [
                new(L.T("Course code"), ReportColumnKind.Text, 1f), new(L.T("Course"), ReportColumnKind.Text, 2.2f), new(L.T("Instructor"), ReportColumnKind.Text, 1.6f),
                new(L.T("Students"), ReportColumnKind.Number, 0.8f), new(L.T("Lessons"), ReportColumnKind.Number, 0.8f), new(L.T("Present"), ReportColumnKind.Number, 0.8f),
                new(L.T("Absent"), ReportColumnKind.Number, 0.8f), new(L.T("Excused"), ReportColumnKind.Number, 0.8f),
                new(L.T("Attendance rate"), ReportColumnKind.Percent, 1f), new(L.T("Students failed"), ReportColumnKind.Number, 1f)
            ];
            var data = rows.Select(r => (IReadOnlyList<object?>)new object?[]
            {
                r.CourseCode, r.CourseName, r.InstructorName, r.EnrolledStudents, r.Lessons, r.Present, r.Absent, r.Excused,
                DashboardService.Rate(r.Present, r.Present + r.Absent + r.Excused), failed.GetValueOrDefault(r.CourseID)
            }).ToList();
            return new ReportTable(ReportKind.CourseSummary, Title(ReportKind.CourseSummary),
                subtitle,
                now, columns, data,
                L.F("Lessons and statuses count the period. Students failed counts every saved lesson (more than {0} absences).", AbsencePolicy.MaxAllowedAbsences));
        }

        private static ReportTable Records(List<ReportRecordRow> rows, IReadOnlyList<string> subtitle, DateTime now)
        {
            ReportColumn[] columns =
            [
                new(L.T("Date"), ReportColumnKind.Date, 1f), new(L.T("Course"), ReportColumnKind.Text, 2.4f), new(L.T("Student number"), ReportColumnKind.Text, 1.2f),
                new(L.T("Full name"), ReportColumnKind.Text, 2.2f), new(L.T("Status"), ReportColumnKind.Text, 1f, IsStatus: true)
            ];
            var data = rows.Select(r => (IReadOnlyList<object?>)new object?[]
            {
                r.Date, Course(r.CourseCode, r.CourseName), r.StudentNumber, r.FullName, L.T(r.Status)
            }).ToList();
            return new ReportTable(ReportKind.AttendanceRecords, Title(ReportKind.AttendanceRecords),
                subtitle,
                now, columns, data);
        }
    }
}
