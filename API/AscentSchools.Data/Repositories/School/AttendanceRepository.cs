using AscentSchools.Core.DTOs.School.Attendance;
using AscentSchools.Data.ConnectionFactory;
using Dapper;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AscentSchools.Data.Repositories.School
{
    public class AttendanceRepository
    {
        private readonly IConnectionFactory _db;
        public AttendanceRepository(IConnectionFactory db) { _db = db; }

        // ── Get attendance grid for a class on a date ─────────────────────────
        // Returns all active students in the class with their status for that date (null if not yet marked).

        // sectionId is optional: null → whole class across all sections (used by the
        // class-level Delete Attendance view). When provided, scopes to that section.
        public AttendanceGridDto GetAttendanceGrid(string tenantDbName, int schoolId, int classId, int? sectionId, string date)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var className = sectionId.HasValue
                    ? conn.QueryFirstOrDefault<string>(
                        @"SELECT c.class_name + ' - ' + sec.section_name
                          FROM classes c
                          JOIN sections sec ON sec.section_id = @sectionId
                          WHERE c.class_id = @classId AND c.school_id = @schoolId",
                        new { classId, sectionId, schoolId }) ?? ""
                    : conn.QueryFirstOrDefault<string>(
                        @"SELECT c.class_name
                          FROM classes c
                          WHERE c.class_id = @classId AND c.school_id = @schoolId",
                        new { classId, schoolId }) ?? "";

                // Scope to the current academic year. Without this, the multi-year student
                // model (one Active row per student per year, classes/sections shared across
                // years) returns prior-year/promoted students too → wrong roster.
                var students = conn.Query<StudentRow>(
                    @"SELECT s.student_id StudentId, s.student_name StudentName, s.admission_no AdmissionNo,
                             ISNULL(sec.section_name, '-') SectionName
                      FROM students s
                      LEFT JOIN sections sec ON sec.section_id = s.section_id
                      WHERE s.class_id = @classId AND (@sectionId IS NULL OR s.section_id = @sectionId)
                        AND s.school_id = @schoolId AND s.status = 'Active'
                        AND s.academic_year_id = (
                            SELECT TOP 1 academic_year_id FROM academic_years
                            WHERE school_id = @schoolId AND status = 'Active'
                            ORDER BY is_current DESC, academic_year_id DESC)
                      ORDER BY sec.section_name, s.student_name",
                    new { classId, sectionId, schoolId }).ToList();

                var existing = conn.Query<AttendanceRow>(
                    @"SELECT student_id StudentId, status Status, remarks Remarks
                      FROM student_attendance
                      WHERE school_id = @schoolId AND attendance_date = @date
                        AND student_id IN (
                            SELECT student_id FROM students
                            WHERE class_id = @classId AND (@sectionId IS NULL OR section_id = @sectionId)
                              AND school_id = @schoolId
                              AND academic_year_id = (
                                  SELECT TOP 1 academic_year_id FROM academic_years
                                  WHERE school_id = @schoolId AND status = 'Active'
                                  ORDER BY is_current DESC, academic_year_id DESC)
                        )",
                    new { schoolId, date, classId, sectionId })
                    .ToDictionary(a => a.StudentId);

                var rows = students.Select(s =>
                {
                    existing.TryGetValue(s.StudentId, out var att);
                    return new AttendanceStudentDto
                    {
                        StudentId   = s.StudentId,
                        StudentName = s.StudentName,
                        AdmissionNo = s.AdmissionNo,
                        SectionName = s.SectionName,
                        Status      = att?.Status,
                        Remarks     = att?.Remarks,
                    };
                });

                return new AttendanceGridDto
                {
                    ClassId   = classId,
                    ClassName = className,
                    Date      = date,
                    IsMarked  = existing.Count > 0,
                    Students  = rows,
                };
            }
        }

        // ── Save attendance (upsert per entry) ────────────────────────────────

        public void SaveAttendance(string tenantDbName, int schoolId, string markedBy, SaveAttendanceRequest req)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                foreach (var entry in req.Entries)
                {
                    conn.Execute(
                        @"MERGE student_attendance AS target
                          USING (VALUES (@studentId, @date, @schoolId))
                                AS source (student_id, attendance_date, school_id)
                          ON  target.student_id       = source.student_id
                          AND target.attendance_date  = source.attendance_date
                          AND target.school_id        = source.school_id
                          WHEN MATCHED THEN
                              UPDATE SET status = @status, remarks = @remarks,
                                         marked_by = @markedBy, marked_at = GETDATE()
                          WHEN NOT MATCHED THEN
                              INSERT (student_id, attendance_date, status, remarks, school_id, marked_by)
                              VALUES (@studentId, @date, @status, @remarks, @schoolId, @markedBy);",
                        new
                        {
                            entry.StudentId,
                            date      = req.Date,
                            schoolId,
                            status    = entry.Status ?? "Present",
                            remarks   = entry.Remarks,
                            markedBy,
                        });
                }
            }
        }

        // ── Monthly entry grid (Attendance → Monthly Entry) ───────────────────
        // Current-year active students of the section, every stored status in the
        // month, and the days covered by a Holiday calendar event.
        public MonthAttendanceDto GetMonthAttendance(
            string tenantDbName, int schoolId, int classId, int sectionId, int month, int year, string today)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var meta = conn.QueryFirstOrDefault<MonthMeta>(
                    @"SELECT c.class_name ClassName, sec.section_name SectionName
                      FROM classes c
                      JOIN sections sec ON sec.section_id = @sectionId
                      WHERE c.class_id = @classId",
                    new { classId, sectionId });

                var students = conn.Query<MonthAttendanceStudentDto>(
                    @"SELECT student_id StudentId, admission_no AdmissionNo, student_name StudentName
                      FROM students
                      WHERE class_id = @classId AND section_id = @sectionId
                        AND school_id = @schoolId AND status IN ('Active','Y')
                        AND academic_year_id = (
                            SELECT TOP 1 academic_year_id FROM academic_years
                            WHERE school_id = @schoolId AND status = 'Active'
                            ORDER BY is_current DESC, academic_year_id DESC)
                      ORDER BY student_name",
                    new { classId, sectionId, schoolId }).ToList();

                var first = new DateTime(year, month, 1);
                var last  = first.AddMonths(1).AddDays(-1);

                var records = students.Count == 0
                    ? Enumerable.Empty<MonthRecord>().ToLookup(r => r.StudentId)
                    : conn.Query<MonthRecord>(
                        @"SELECT student_id StudentId, DAY(attendance_date) DayNo, status Status
                          FROM student_attendance
                          WHERE school_id = @schoolId
                            AND attendance_date BETWEEN @first AND @last
                            AND student_id IN @ids",
                        new { schoolId, first, last, ids = students.Select(x => x.StudentId).ToList() })
                      .ToLookup(r => r.StudentId);

                foreach (var st in students)
                {
                    st.Days = new Dictionary<int, string>();
                    foreach (var r in records[st.StudentId]) st.Days[r.DayNo] = r.Status;
                }

                var holidayDays = new List<int>();
                var hasCalendar = conn.ExecuteScalar<int?>("SELECT OBJECT_ID('calendar_events')") != null;
                if (hasCalendar)
                {
                    var ranges = conn.Query<HolidayRange>(
                        @"SELECT start_date StartDate, end_date EndDate
                          FROM calendar_events
                          WHERE school_id = @schoolId AND status = 'Active' AND category = 'Holiday'
                            AND start_date <= @last AND end_date >= @first",
                        new { schoolId, first, last });
                    foreach (var r in ranges)
                    {
                        var from = r.StartDate < first ? first : r.StartDate.Date;
                        var to   = (r.EndDate ?? r.StartDate) > last ? last : (r.EndDate ?? r.StartDate).Date;
                        for (var d = from; d <= to; d = d.AddDays(1))
                            if (!holidayDays.Contains(d.Day)) holidayDays.Add(d.Day);
                    }
                    holidayDays.Sort();
                }

                return new MonthAttendanceDto
                {
                    Month = month, Year = year,
                    DaysInMonth = DateTime.DaysInMonth(year, month),
                    ClassName   = meta?.ClassName,
                    SectionName = meta?.SectionName,
                    Today       = today,
                    HolidayDays = holidayDays,
                    Students    = students,
                };
            }
        }

        // Student ids of the section (current year, active) — used to validate a monthly save.
        public HashSet<long> GetSectionStudentIds(string tenantDbName, int schoolId, int classId, int sectionId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return new HashSet<long>(conn.Query<long>(
                    @"SELECT student_id FROM students
                      WHERE class_id = @classId AND section_id = @sectionId
                        AND school_id = @schoolId AND status IN ('Active','Y')
                        AND academic_year_id = (
                            SELECT TOP 1 academic_year_id FROM academic_years
                            WHERE school_id = @schoolId AND status = 'Active'
                            ORDER BY is_current DESC, academic_year_id DESC)",
                    new { classId, sectionId, schoolId }));
        }

        // Saves a month of entries in ONE transaction: rows go into a temp table in
        // batches (≤ 500 rows → 1500 parameters, under SQL Server's 2100 limit), then a
        // single MERGE inserts new marks and updates existing ones.
        public int SaveMonthAttendance(string tenantDbName, int schoolId, string markedBy,
                                       int month, int year, IList<MonthAttendanceEntryDto> entries)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                if (conn.State != System.Data.ConnectionState.Open) conn.Open();
                using (var tx = conn.BeginTransaction())
                {
                    conn.Execute(
                        @"CREATE TABLE #month_att (student_id BIGINT NOT NULL, attendance_date DATE NOT NULL,
                                                   status VARCHAR(10) NOT NULL)", transaction: tx);

                    const int batch = 500;
                    for (int i = 0; i < entries.Count; i += batch)
                    {
                        var chunk = entries.Skip(i).Take(batch).ToList();
                        var p = new DynamicParameters();
                        var values = new List<string>();
                        for (int k = 0; k < chunk.Count; k++)
                        {
                            values.Add($"(@s{k}, @d{k}, @t{k})");
                            p.Add($"s{k}", chunk[k].StudentId);
                            p.Add($"d{k}", new DateTime(year, month, chunk[k].Day));
                            p.Add($"t{k}", chunk[k].Status);
                        }
                        conn.Execute("INSERT INTO #month_att (student_id, attendance_date, status) VALUES "
                                     + string.Join(",", values), p, tx);
                    }

                    var count = conn.Execute(
                        @"MERGE student_attendance AS target
                          USING #month_att AS source
                          ON  target.student_id      = source.student_id
                          AND target.attendance_date = source.attendance_date
                          AND target.school_id       = @schoolId
                          WHEN MATCHED THEN
                              UPDATE SET status = source.status, marked_by = @markedBy,
                                         marked_at = CAST(SYSDATETIMEOFFSET() AT TIME ZONE 'India Standard Time' AS DATETIME)
                          WHEN NOT MATCHED THEN
                              INSERT (student_id, attendance_date, status, school_id, marked_by, marked_at)
                              VALUES (source.student_id, source.attendance_date, source.status, @schoolId, @markedBy,
                                      CAST(SYSDATETIMEOFFSET() AT TIME ZONE 'India Standard Time' AS DATETIME));
                          DROP TABLE #month_att;",
                        new { schoolId, markedBy }, tx);

                    tx.Commit();
                    return count;
                }
            }
        }

        private class MonthMeta    { public string ClassName { get; set; } public string SectionName { get; set; } }
        private class MonthRecord  { public long StudentId { get; set; } public int DayNo { get; set; } public string Status { get; set; } }
        private class HolidayRange { public DateTime StartDate { get; set; } public DateTime? EndDate { get; set; } }

        // ── Delete attendance for a class+section on a date ───────────────────
        // Hard-deletes the rows for current-academic-year students of that class+section
        // (same scoping the mark grid uses, so prior-year stray rows aren't touched).
        // Returns the number of rows deleted.

        // sectionId is optional: null → delete for the whole class (every section).
        public int DeleteAttendance(string tenantDbName, int schoolId, int classId, int? sectionId, string date)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                return conn.Execute(
                    @"DELETE FROM student_attendance
                      WHERE school_id = @schoolId AND attendance_date = @date
                        AND student_id IN (
                            SELECT student_id FROM students
                            WHERE class_id = @classId AND (@sectionId IS NULL OR section_id = @sectionId)
                              AND school_id = @schoolId
                              AND academic_year_id = (
                                  SELECT TOP 1 academic_year_id FROM academic_years
                                  WHERE school_id = @schoolId AND status = 'Active'
                                  ORDER BY is_current DESC, academic_year_id DESC)
                        )",
                    new { schoolId, date, classId, sectionId });
            }
        }

        // ── Monthly summary (for reports / dashboard) ─────────────────────────

        public IEnumerable<AttendanceMonthlySummaryDto> GetMonthlySummary(
            string tenantDbName, int schoolId, int classId, int sectionId, int month, int year)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Query<AttendanceMonthlySummaryDto>(
                    @"SELECT s.student_name StudentName, s.admission_no AdmissionNo,
                             SUM(CASE WHEN a.status = 'Present'  THEN 1 ELSE 0 END) PresentDays,
                             SUM(CASE WHEN a.status = 'Absent'   THEN 1 ELSE 0 END) AbsentDays,
                             SUM(CASE WHEN a.status = 'Late'     THEN 1 ELSE 0 END) LateDays,
                             SUM(CASE WHEN a.status = 'HalfDay'  THEN 1 ELSE 0 END) HalfDayDays,
                             COUNT(a.attendance_id) TotalMarked
                      FROM students s
                      LEFT JOIN student_attendance a
                             ON a.student_id = s.student_id
                            AND a.school_id  = s.school_id
                            AND MONTH(a.attendance_date) = @month
                            AND YEAR(a.attendance_date)  = @year
                      WHERE s.class_id   = @classId
                        AND s.section_id = @sectionId
                        AND s.school_id  = @schoolId
                        AND s.status     = 'Active'
                        AND s.academic_year_id = (
                            SELECT TOP 1 academic_year_id FROM academic_years
                            WHERE school_id = @schoolId AND status = 'Active'
                            ORDER BY is_current DESC, academic_year_id DESC)
                      GROUP BY s.student_id, s.student_name, s.admission_no
                      ORDER BY s.student_name",
                    new { schoolId, classId, sectionId, month, year });
        }

        // ── Monthly present-days export (legacy sync) ─────────────────────────
        // One row per admission_no + academic year with the count of days marked
        // 'Present' in the month. Grouped by admission_no (not student_id) because
        // the legacy SAS_BulkAttendance table keys on the admission number.

        public IEnumerable<AttendanceMonthlyExportDto> GetMonthlyPresentExport(
            string tenantDbName, int schoolId, int month, int year)
        {
            var from = new DateTime(year, month, 1);
            var to   = from.AddMonths(1).AddDays(-1);

            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Query<AttendanceMonthlyExportDto>(
                    @"SELECT s.admission_no AdmissionNo,
                             COUNT(sa.status) NoOfDaysPresent,
                             a.academic_year  AcademicYear
                      FROM student_attendance sa
                      JOIN students s       ON s.student_id       = sa.student_id
                      JOIN academic_years a ON a.academic_year_id = s.academic_year_id
                      WHERE sa.attendance_date >= @from
                        AND sa.attendance_date <= @to
                        AND sa.status    = 'Present'
                        AND sa.school_id = @schoolId
                        AND s.school_id  = @schoolId
                      GROUP BY s.admission_no, a.academic_year
                      ORDER BY s.admission_no",
                    new { from, to, schoolId });
        }

        // ── Internal row types ────────────────────────────────────────────────

        private class StudentRow
        {
            public long   StudentId   { get; set; }
            public string StudentName { get; set; }
            public string AdmissionNo { get; set; }
            public string SectionName { get; set; }
        }

        private class AttendanceRow
        {
            public long   StudentId { get; set; }
            public string Status    { get; set; }
            public string Remarks   { get; set; }
        }
    }
}
