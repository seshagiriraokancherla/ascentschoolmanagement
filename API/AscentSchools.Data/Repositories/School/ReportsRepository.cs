using AscentSchools.Core.DTOs.School.Reports;
using AscentSchools.Data.ConnectionFactory;
using Dapper;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AscentSchools.Data.Repositories.School
{
    public class ReportsRepository
    {
        private readonly IConnectionFactory _db;

        // Grade-only subjects (class_subjects.grade_only) print a grade on the marks card and are
        // left out of every marks total — so their marks never reach the toppers / failed reports.
        // Keyed on the student's own class + year: a subject can be grade-only in one class only.
        private const string ExcludeGradeOnly =
            @" AND NOT EXISTS (SELECT 1 FROM class_subjects gcs
                               JOIN students gs ON gs.student_id = sm.student_id
                               WHERE gcs.school_id = sm.school_id
                                 AND gcs.academic_year_id = sm.academic_year_id
                                 AND gcs.class_id = gs.class_id
                                 AND gcs.subject_id = sm.subject_id
                                 AND gcs.grade_only = 1 AND gcs.status = 'Active')";
        public ReportsRepository(IConnectionFactory db) { _db = db; }

        public IEnumerable<StrengthRowDto> GetStrength(string tenantDbName, int schoolId, int academicYearId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Query<StrengthRowDto>(
                    @"SELECT
                        c.class_name                                              ClassName,
                        ISNULL(sec.section_name, '-')                             SectionName,
                        SUM(CASE WHEN UPPER(s.gender) IN ('MALE','M','BOY','BOYS')
                                 THEN 1 ELSE 0 END)                              Boys,
                        SUM(CASE WHEN UPPER(s.gender) IN ('FEMALE','F','GIRL','GIRLS')
                                 THEN 1 ELSE 0 END)                              Girls,
                        SUM(CASE WHEN UPPER(ISNULL(s.gender,'')) NOT IN
                                      ('MALE','M','BOY','BOYS','FEMALE','F','GIRL','GIRLS')
                                 THEN 1 ELSE 0 END)                              Others,
                        COUNT(*)                                                  Total
                      FROM students s
                      LEFT JOIN classes  c   ON c.class_id   = s.class_id
                      LEFT JOIN sections sec ON sec.section_id = s.section_id
                      WHERE s.school_id        = @schoolId
                        AND s.academic_year_id = @academicYearId
                        AND s.status IN ('Active', 'Y')
                      GROUP BY s.class_id, c.class_name, c.sequence_no, s.section_id, sec.section_name
                      ORDER BY c.sequence_no, sec.section_name",
                    new { schoolId, academicYearId });
        }

        public IEnumerable<AbsentRowDto> GetAbsents(
            string tenantDbName, int schoolId,
            DateTime dateFrom, DateTime dateTo,
            int? classId, int? sectionId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Query<AbsentRowDto>(
                    @"SELECT
                        CONVERT(VARCHAR(10), sa.attendance_date, 105) AttendanceDate,
                        s.admission_no   AdmissionNo,
                        s.student_name   StudentName,
                        c.class_name     ClassName,
                        ISNULL(sec.section_name, '-') SectionName,
                        s.father_name    FatherName,
                        s.father_mobile  FatherMobile
                      FROM student_attendance sa
                      JOIN students s   ON s.student_id   = sa.student_id
                      LEFT JOIN classes  c   ON c.class_id   = s.class_id
                      LEFT JOIN sections sec ON sec.section_id = s.section_id
                      WHERE sa.school_id      = @schoolId
                        AND sa.status         = 'Absent'
                        AND sa.attendance_date BETWEEN @dateFrom AND @dateTo
                        AND (@classId   IS NULL OR s.class_id   = @classId)
                        AND (@sectionId IS NULL OR s.section_id = @sectionId)
                      ORDER BY sa.attendance_date, c.class_name, s.student_name",
                    new { schoolId, dateFrom, dateTo, classId, sectionId });
        }

        public AttendanceSheetDto GetAttendanceSheet(
            string tenantDbName, int schoolId, int classId, int sectionId, int month, int year)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var meta = conn.QueryFirstOrDefault<ClassMeta>(
                    @"SELECT c.class_name ClassName, sec.section_name SectionName
                      FROM classes c
                      JOIN sections sec ON sec.section_id = @sectionId
                      WHERE c.class_id = @classId",
                    new { classId, sectionId });

                // Scope to the current academic year — this report has no year picker, and
                // without this the multi-year student model (classes/sections shared across
                // years) returns prior-year/promoted students too.
                var students = conn.Query<StudentMeta>(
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

                var records = conn.Query<DayRecord>(
                    @"SELECT student_id StudentId,
                             DAY(attendance_date) DayNo,
                             status Status
                      FROM student_attendance
                      WHERE school_id = @schoolId
                        AND MONTH(attendance_date) = @month
                        AND YEAR(attendance_date)  = @year
                        AND student_id IN @ids",
                    new { schoolId, month, year, ids = students.Select(s => s.StudentId).ToList() })
                    .ToLookup(r => r.StudentId);

                int daysInMonth = DateTime.DaysInMonth(year, month);

                var rows = students.Select(s =>
                {
                    var dayMap = new Dictionary<int, string>();
                    int p = 0, a = 0, l = 0, h = 0;
                    foreach (var rec in records[s.StudentId])
                    {
                        dayMap[rec.DayNo] = rec.Status == "Present" ? "P"
                                          : rec.Status == "Absent"  ? "A"
                                          : rec.Status == "Late"    ? "L"
                                          : rec.Status == "HalfDay" ? "HD"
                                          : rec.Status == "Holiday" ? "H"
                                          : rec.Status?.Substring(0, 1).ToUpper() ?? "";
                        if (rec.Status == "Present") p++;
                        else if (rec.Status == "Absent") a++;
                        else if (rec.Status == "Late")   l++;
                        else if (rec.Status == "HalfDay") h++;
                    }
                    return new AttendanceSheetRowDto
                    {
                        StudentId   = s.StudentId,
                        AdmissionNo = s.AdmissionNo,
                        StudentName = s.StudentName,
                        Days        = dayMap,
                        Present     = p,
                        Absent      = a,
                        Late        = l,
                        HalfDay     = h,
                    };
                });

                return new AttendanceSheetDto
                {
                    Month       = month,
                    Year        = year,
                    DaysInMonth = daysInMonth,
                    ClassName   = meta?.ClassName   ?? "",
                    SectionName = meta?.SectionName ?? "",
                    Rows        = rows,
                };
            }
        }

        public IEnumerable<TransportStudentRowDto> GetTransportStudents(
            string tenantDbName, int schoolId, int academicYearId, int? busRouteId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Query<TransportStudentRowDto>(
                    @"SELECT
                        s.admission_no              AdmissionNo,
                        s.student_name              StudentName,
                        c.class_name                ClassName,
                        ISNULL(sec.section_name,'-') SectionName,
                        br.route_name               RouteName,
                        b.bus_name                  BusName,
                        s.bus_trip                  BusTrip,
                        s.father_name               FatherName,
                        s.father_mobile             FatherMobile
                      FROM students s
                      LEFT JOIN classes    c   ON c.class_id    = s.class_id
                      LEFT JOIN sections   sec ON sec.section_id = s.section_id
                      LEFT JOIN bus_routes br  ON br.route_id     = s.bus_route_id
                      LEFT JOIN buses      b   ON b.bus_id       = s.bus_id
                      WHERE s.school_id        = @schoolId
                        AND s.academic_year_id = @academicYearId
                        AND s.transport_type   = 'Bus'
                        AND s.status IN ('Active','Y')
                        AND (@busRouteId IS NULL OR s.bus_route_id = @busRouteId)
                      ORDER BY br.route_name, c.class_name, s.student_name",
                    new { schoolId, academicYearId, busRouteId });
        }

        public FailedStudentsDto GetFailedStudents(
            string tenantDbName, int schoolId, int academicYearId,
            int examTypeId, int? classId, int? sectionId, int passMarkPct)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var examName = conn.ExecuteScalar<string>(
                    "SELECT exam_type_name FROM exam_types WHERE exam_type_id = @examTypeId AND school_id = @schoolId",
                    new { examTypeId, schoolId }) ?? "";

                var academicYear = conn.ExecuteScalar<string>(
                    "SELECT academic_year FROM academic_years WHERE academic_year_id = @academicYearId",
                    new { academicYearId }) ?? "";

                var subjects = conn.Query<SubjectMeta>(
                    @"SELECT subject_id SubjectId, subject_name SubjectName
                      FROM subjects
                      WHERE school_id = @schoolId AND ISNULL(status, 'Active') = 'Active'
                      ORDER BY subject_name",
                    new { schoolId }).ToList();

                var students = conn.Query<TopperStudentMeta>(
                    @"SELECT s.student_id StudentId, s.admission_no AdmissionNo, s.student_name StudentName,
                             c.class_name ClassName, ISNULL(sec.section_name,'-') SectionName,
                             s.class_id ClassId, ISNULL(s.section_id,0) SectionId
                      FROM students s
                      LEFT JOIN classes  c   ON c.class_id    = s.class_id
                      LEFT JOIN sections sec ON sec.section_id = s.section_id
                      WHERE s.school_id        = @schoolId
                        AND s.academic_year_id = @academicYearId
                        AND s.status IN ('Active','Y')
                        AND (@classId   IS NULL OR s.class_id   = @classId)
                        AND (@sectionId IS NULL OR s.section_id = @sectionId)
                      ORDER BY c.class_name, sec.section_name, s.student_name",
                    new { schoolId, academicYearId, classId, sectionId }).ToList();

                var ids = students.Select(s => s.StudentId).ToList();

                var marksLookup = ids.Any()
                    ? conn.Query<TopperMarkRow>(
                        @"SELECT sm.student_id StudentId, sm.subject_id SubjectId,
                                 sm.marks_obtained MarksObtained, sm.max_marks MaxMarks, sm.is_absent IsAbsent,
                                 sm.activity_marks ActivityMarks, sm.activity_max_marks ActivityMaxMarks,
                                 em.subject_min_marks SubjectMinMarks
                          FROM student_marks sm
                          LEFT JOIN exam_master em ON em.id = sm.exam_id
                          WHERE sm.school_id        = @schoolId
                            AND sm.exam_type_id     = @examTypeId
                            AND sm.academic_year_id = @academicYearId
                            AND sm.student_id IN @ids" + ExcludeGradeOnly,
                        new { schoolId, examTypeId, academicYearId, ids })
                      .ToLookup(m => m.StudentId)
                    : Enumerable.Empty<TopperMarkRow>().ToLookup(m => m.StudentId);

                decimal threshold = passMarkPct / 100m;

                var rows = students
                    .Where(s => marksLookup[s.StudentId].Any())
                    .Select(s =>
                    {
                        var subjMarks    = new Dictionary<string, string>();
                        var failedSubjs  = new List<string>();
                        decimal obtained = 0, max = 0;

                        foreach (var sub in subjects)
                        {
                            var m = marksLookup[s.StudentId].FirstOrDefault(x => x.SubjectId == sub.SubjectId);
                            if (m == null)
                            {
                                subjMarks[sub.SubjectName] = "—";
                            }
                            else if (m.IsAbsent)
                            {
                                // Absent = written test only; internal (activity) marks still count.
                                subjMarks[sub.SubjectName] = AbsentCell(m.ActivityMarks);
                                failedSubjs.Add(sub.SubjectName);
                                obtained += m.ActivityMarks ?? 0;
                                max += m.MaxMarks + (m.ActivityMaxMarks ?? 0);
                            }
                            else
                            {
                                // Total = written + activity (activity is 0 when the subject has none).
                                var subObt = m.MarksObtained + (m.ActivityMarks ?? 0);
                                var subMax = m.MaxMarks + (m.ActivityMaxMarks ?? 0);
                                subjMarks[sub.SubjectName] = $"{subObt}/{subMax}";
                                obtained += subObt;
                                max      += subMax;
                                // Pass mark from the exam definition (exam_master.subject_min_marks via exam_id)
                                // when available; otherwise the global percentage threshold.
                                var passMark = (m.SubjectMinMarks.HasValue && m.SubjectMinMarks.Value > 0)
                                    ? (decimal)m.SubjectMinMarks.Value
                                    : subMax * threshold;
                                if (subMax > 0 && subObt < passMark)
                                    failedSubjs.Add(sub.SubjectName);
                            }
                        }

                        return new FailedStudentRowDto
                        {
                            AdmissionNo   = s.AdmissionNo,
                            StudentName   = s.StudentName,
                            ClassName     = s.ClassName,
                            SectionName   = s.SectionName,
                            FailedCount   = failedSubjs.Count,
                            TotalObtained = obtained,
                            TotalMax      = max,
                            Percentage    = max > 0 ? Math.Round(obtained / max * 100, 1) : 0m,
                            SubjectMarks  = subjMarks,
                            FailedSubjects = failedSubjs,
                        };
                    })
                    .Where(r => r.FailedCount > 0)
                    .OrderByDescending(r => r.FailedCount)
                    .ThenBy(r => r.ClassName)
                    .ThenBy(r => r.StudentName);

                return new FailedStudentsDto
                {
                    ExamName     = examName,
                    AcademicYear = academicYear,
                    PassMarkPct  = passMarkPct,
                    Subjects     = subjects.Select(s => s.SubjectName).ToList(),
                    Rows         = rows,
                };
            }
        }

        public ClassToppersDto GetClassToppers(
            string tenantDbName, int schoolId, int academicYearId,
            int classId, int sectionId, int topN)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var meta = conn.QueryFirstOrDefault<ClassMeta>(
                    @"SELECT c.class_name ClassName, sec.section_name SectionName
                      FROM classes c JOIN sections sec ON sec.section_id = @sectionId
                      WHERE c.class_id = @classId",
                    new { classId, sectionId });

                var academicYear = conn.ExecuteScalar<string>(
                    "SELECT academic_year FROM academic_years WHERE academic_year_id = @academicYearId",
                    new { academicYearId }) ?? "";

                var examTypes = conn.Query<ExamTypeMeta>(
                    @"SELECT exam_type_id ExamTypeId, exam_type_name ExamTypeName
                      FROM exam_types
                      WHERE school_id = @schoolId AND academic_year_id = @academicYearId
                        AND status = 'Active'
                      ORDER BY ISNULL(display_order, 999), exam_type_name",
                    new { schoolId, academicYearId }).ToList();

                var subjects = conn.Query<SubjectMeta>(
                    @"SELECT subject_id SubjectId, subject_name SubjectName
                      FROM subjects
                      WHERE school_id = @schoolId AND ISNULL(status, 'Active') = 'Active'
                      ORDER BY subject_name",
                    new { schoolId }).ToList();

                var students = conn.Query<StudentMeta>(
                    @"SELECT student_id StudentId, admission_no AdmissionNo, student_name StudentName
                      FROM students
                      WHERE class_id = @classId AND section_id = @sectionId
                        AND school_id = @schoolId AND academic_year_id = @academicYearId
                        AND status IN ('Active','Y')
                      ORDER BY student_name",
                    new { classId, sectionId, schoolId, academicYearId }).ToList();

                var ids = students.Select(s => s.StudentId).ToList();

                // Fetch ALL marks for this class across all exams in one query
                var marksByExam = ids.Any()
                    ? conn.Query<TopperMarkRowWithExam>(
                        @"SELECT student_id StudentId, subject_id SubjectId, exam_type_id ExamTypeId,
                                 marks_obtained MarksObtained, max_marks MaxMarks, is_absent IsAbsent,
                                 activity_marks ActivityMarks, activity_max_marks ActivityMaxMarks
                          FROM student_marks sm
                          WHERE school_id        = @schoolId
                            AND academic_year_id = @academicYearId
                            AND student_id IN @ids" + ExcludeGradeOnly,
                        new { schoolId, academicYearId, ids })
                      .ToLookup(m => m.ExamTypeId)
                    : Enumerable.Empty<TopperMarkRowWithExam>().ToLookup(m => m.ExamTypeId);

                var subjectNames = subjects.Select(s => s.SubjectName).ToList();

                var exams = examTypes
                    .Where(et => marksByExam[et.ExamTypeId].Any())
                    .Select(et =>
                    {
                        var examMarks = marksByExam[et.ExamTypeId].ToLookup(m => m.StudentId);

                        var computed = students
                            .Where(s => examMarks[s.StudentId].Any())
                            .Select(s =>
                            {
                                var subjMarks = new Dictionary<string, string>();
                                decimal obtained = 0, max = 0;
                                foreach (var sub in subjects)
                                {
                                    var m = examMarks[s.StudentId].FirstOrDefault(x => x.SubjectId == sub.SubjectId);
                                    if (m == null)       { subjMarks[sub.SubjectName] = "—"; }
                                    else if (m.IsAbsent) { subjMarks[sub.SubjectName] = AbsentCell(m.ActivityMarks); obtained += m.ActivityMarks ?? 0; max += m.MaxMarks + (m.ActivityMaxMarks ?? 0); }
                                    else
                                    {
                                        var subObt = m.MarksObtained + (m.ActivityMarks ?? 0);
                                        var subMax = m.MaxMarks + (m.ActivityMaxMarks ?? 0);
                                        subjMarks[sub.SubjectName] = $"{subObt}/{subMax}"; obtained += subObt; max += subMax;
                                    }
                                }
                                return new
                                {
                                    s.AdmissionNo, s.StudentName,
                                    TotalObtained = obtained,
                                    TotalMax      = max,
                                    Percentage    = max > 0 ? Math.Round(obtained / max * 100, 1) : 0m,
                                    SubjectMarks  = subjMarks,
                                };
                            })
                            .OrderByDescending(r => r.Percentage)
                            .ThenByDescending(r => r.TotalObtained)
                            .ToList();

                        int rank = 1;
                        var ranked = computed.Select((r, i) =>
                        {
                            if (i > 0 && r.Percentage != computed[i - 1].Percentage) rank++;   // dense: 1, 1, 2
                            return new ExamTopperRowDto
                            {
                                Rank          = rank,
                                AdmissionNo   = r.AdmissionNo,
                                StudentName   = r.StudentName,
                                TotalObtained = r.TotalObtained,
                                TotalMax      = r.TotalMax,
                                Percentage    = r.Percentage,
                                SubjectMarks  = r.SubjectMarks,
                            };
                        }).ToList();

                        var topRows = topN > 0 ? ranked.Where(r => r.Rank <= topN).ToList() : ranked;

                        return new ClassTopperExamDto { ExamName = et.ExamTypeName, Rows = topRows };
                    })
                    .Where(e => e.Rows.Any());

                return new ClassToppersDto
                {
                    ClassName    = meta?.ClassName   ?? "",
                    SectionName  = meta?.SectionName ?? "",
                    AcademicYear = academicYear,
                    Subjects     = subjectNames,
                    Exams        = exams,
                };
            }
        }

        public ExamToppersDto GetExamToppers(
            string tenantDbName, int schoolId, int academicYearId,
            int examTypeId, int? classId, int topN)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var examName = conn.ExecuteScalar<string>(
                    "SELECT exam_type_name FROM exam_types WHERE exam_type_id = @examTypeId AND school_id = @schoolId",
                    new { examTypeId, schoolId }) ?? "";

                var academicYear = conn.ExecuteScalar<string>(
                    "SELECT academic_year FROM academic_years WHERE academic_year_id = @academicYearId",
                    new { academicYearId }) ?? "";

                var subjects = conn.Query<SubjectMeta>(
                    @"SELECT subject_id SubjectId, subject_name SubjectName
                      FROM subjects
                      WHERE school_id = @schoolId AND ISNULL(status, 'Active') = 'Active'
                      ORDER BY subject_name",
                    new { schoolId }).ToList();

                var students = conn.Query<TopperStudentMeta>(
                    @"SELECT s.student_id StudentId, s.admission_no AdmissionNo, s.student_name StudentName,
                             c.class_name ClassName, ISNULL(sec.section_name, '-') SectionName,
                             s.class_id ClassId, ISNULL(s.section_id, 0) SectionId
                      FROM students s
                      LEFT JOIN classes  c   ON c.class_id    = s.class_id
                      LEFT JOIN sections sec ON sec.section_id = s.section_id
                      WHERE s.school_id        = @schoolId
                        AND s.academic_year_id = @academicYearId
                        AND s.status IN ('Active','Y')
                        AND (@classId IS NULL OR s.class_id = @classId)
                      ORDER BY c.class_name, sec.section_name, s.student_name",
                    new { schoolId, academicYearId, classId }).ToList();

                var ids = students.Select(s => s.StudentId).ToList();

                var marksLookup = ids.Any()
                    ? conn.Query<TopperMarkRow>(
                        @"SELECT student_id StudentId, subject_id SubjectId,
                                 marks_obtained MarksObtained, max_marks MaxMarks, is_absent IsAbsent,
                                 activity_marks ActivityMarks, activity_max_marks ActivityMaxMarks
                          FROM student_marks sm
                          WHERE school_id        = @schoolId
                            AND exam_type_id     = @examTypeId
                            AND academic_year_id = @academicYearId
                            AND student_id IN @ids" + ExcludeGradeOnly,
                        new { schoolId, examTypeId, academicYearId, ids })
                      .ToLookup(m => m.StudentId)
                    : Enumerable.Empty<TopperMarkRow>().ToLookup(m => m.StudentId);

                var subjectNames = subjects.Select(s => s.SubjectName).ToList();

                // Build per-student totals
                var studentRows = students
                    .Where(s => marksLookup[s.StudentId].Any())
                    .Select(s =>
                    {
                        var subjMarks = new Dictionary<string, string>();
                        decimal obtained = 0, max = 0;
                        foreach (var sub in subjects)
                        {
                            var m = marksLookup[s.StudentId].FirstOrDefault(x => x.SubjectId == sub.SubjectId);
                            if (m == null)             { subjMarks[sub.SubjectName] = "—"; }
                            else if (m.IsAbsent)       { subjMarks[sub.SubjectName] = AbsentCell(m.ActivityMarks); obtained += m.ActivityMarks ?? 0; max += m.MaxMarks + (m.ActivityMaxMarks ?? 0); }
                            else
                            {
                                var subObt = m.MarksObtained + (m.ActivityMarks ?? 0);
                                var subMax = m.MaxMarks + (m.ActivityMaxMarks ?? 0);
                                subjMarks[sub.SubjectName] = $"{subObt}/{subMax}"; obtained += subObt; max += subMax;
                            }
                        }
                        return new
                        {
                            s.StudentId, s.AdmissionNo, s.StudentName,
                            s.ClassName, s.SectionName, s.ClassId, s.SectionId,
                            TotalObtained = obtained,
                            TotalMax      = max,
                            Percentage    = max > 0 ? Math.Round(obtained / max * 100, 1) : 0m,
                            SubjectMarks  = subjMarks,
                        };
                    }).ToList();

                // Group by class+section, rank, take topN
                var classes = studentRows
                    .GroupBy(r => new { r.ClassId, r.SectionId, r.ClassName, r.SectionName })
                    .OrderBy(g => g.Key.ClassName).ThenBy(g => g.Key.SectionName)
                    .Select(g =>
                    {
                        var sorted = g.OrderByDescending(r => r.Percentage)
                                      .ThenByDescending(r => r.TotalObtained)
                                      .ToList();
                        int displayRank = 1;
                        var ranked = sorted.Select((r, i) =>
                        {
                            if (i > 0 && r.Percentage != sorted[i - 1].Percentage)
                                displayRank++;   // dense: 1, 1, 2
                            return new ExamTopperRowDto
                            {
                                Rank          = displayRank,
                                AdmissionNo   = r.AdmissionNo,
                                StudentName   = r.StudentName,
                                TotalObtained = r.TotalObtained,
                                TotalMax      = r.TotalMax,
                                Percentage    = r.Percentage,
                                SubjectMarks  = r.SubjectMarks,
                            };
                        }).ToList();

                        var topRows = topN > 0
                            ? ranked.Where(r => r.Rank <= topN).ToList()
                            : ranked;

                        return new ExamTopperClassDto
                        {
                            ClassName   = g.Key.ClassName,
                            SectionName = g.Key.SectionName,
                            Rows        = topRows,
                        };
                    })
                    .Where(g => g.Rows.Any());

                return new ExamToppersDto
                {
                    ExamName     = examName,
                    AcademicYear = academicYear,
                    Subjects     = subjectNames,
                    Classes      = classes,
                };
            }
        }

        public AttendanceRegisterDto GetAttendanceRegister(
            string tenantDbName, int schoolId, int academicYearId,
            int classId, int sectionId, DateTime dateFrom, DateTime dateTo)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var meta = conn.QueryFirstOrDefault<ClassMeta>(
                    @"SELECT c.class_name ClassName, sec.section_name SectionName
                      FROM classes c
                      JOIN sections sec ON sec.section_id = @sectionId
                      WHERE c.class_id = @classId",
                    new { classId, sectionId });

                var students = conn.Query<StudentMeta>(
                    @"SELECT student_id StudentId, admission_no AdmissionNo, student_name StudentName
                      FROM students
                      WHERE class_id = @classId AND section_id = @sectionId
                        AND school_id = @schoolId AND academic_year_id = @academicYearId
                        AND status IN ('Active','Y')
                      ORDER BY student_name",
                    new { classId, sectionId, schoolId, academicYearId }).ToList();

                var ids = students.Select(s => s.StudentId).ToList();

                // Fetch all attendance rows in range; only dates that were actually marked
                var records = ids.Any()
                    ? conn.Query<DateRecord>(
                        @"SELECT student_id StudentId,
                                 CONVERT(VARCHAR(10), attendance_date, 120) DateKey,
                                 status Status
                          FROM student_attendance
                          WHERE school_id = @schoolId
                            AND attendance_date BETWEEN @dateFrom AND @dateTo
                            AND student_id IN @ids",
                        new { schoolId, dateFrom, dateTo, ids })
                      .ToLookup(r => r.StudentId)
                    : Enumerable.Empty<DateRecord>().ToLookup(r => r.StudentId);

                // Working days = distinct dates that appear in ANY student's record
                var dates = records
                    .SelectMany(g => g)
                    .Select(r => r.DateKey)
                    .Distinct()
                    .OrderBy(d => d)
                    .ToList();

                int serial = 1;
                var rows = students.Select(s =>
                {
                    var dateMap = new Dictionary<string, string>();
                    int p = 0, a = 0, l = 0, h = 0;
                    foreach (var rec in records[s.StudentId])
                    {
                        var v = rec.Status == "Present" ? "P"
                              : rec.Status == "Absent"  ? "A"
                              : rec.Status == "Late"    ? "L"
                              : rec.Status == "HalfDay" ? "H"
                              : rec.Status?.Substring(0, 1).ToUpper() ?? "";
                        dateMap[rec.DateKey] = v;
                        if (v == "P") p++;
                        else if (v == "A") a++;
                        else if (v == "L") l++;
                        else if (v == "H") h++;
                    }
                    return new AttendanceRegisterRowDto
                    {
                        SerialNo    = serial++,
                        AdmissionNo = s.AdmissionNo,
                        StudentName = s.StudentName,
                        Present     = p,
                        Absent      = a,
                        Late        = l,
                        HalfDay     = h,
                        DateData    = dateMap,
                    };
                });

                return new AttendanceRegisterDto
                {
                    ClassName   = meta?.ClassName   ?? "",
                    SectionName = meta?.SectionName ?? "",
                    Dates       = dates,
                    Rows        = rows,
                };
            }
        }

        public MonthlyAttendanceSheetDto GetMonthlyAttendanceSheet(
            string tenantDbName, int schoolId, int academicYearId, int classId, int sectionId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var meta = conn.QueryFirstOrDefault<ClassMeta>(
                    @"SELECT c.class_name ClassName, sec.section_name SectionName
                      FROM classes c
                      JOIN sections sec ON sec.section_id = @sectionId
                      WHERE c.class_id = @classId",
                    new { classId, sectionId });

                var academicYear = conn.ExecuteScalar<string>(
                    "SELECT academic_year FROM academic_years WHERE academic_year_id = @academicYearId",
                    new { academicYearId });

                var students = conn.Query<StudentMeta>(
                    @"SELECT student_id StudentId, admission_no AdmissionNo, student_name StudentName
                      FROM students
                      WHERE class_id = @classId AND section_id = @sectionId
                        AND school_id = @schoolId AND academic_year_id = @academicYearId
                        AND status IN ('Active','Y')
                      ORDER BY student_name",
                    new { classId, sectionId, schoolId, academicYearId }).ToList();

                var ids = students.Select(s => s.StudentId).ToList();

                var records = ids.Any()
                    ? conn.Query<MonthRecord>(
                        @"SELECT student_id StudentId,
                                 YEAR(attendance_date)  Yr,
                                 MONTH(attendance_date) Mo,
                                 status Status
                          FROM student_attendance
                          WHERE school_id = @schoolId
                            AND student_id IN @ids",
                        new { schoolId, ids })
                      .ToLookup(r => r.StudentId)
                    : Enumerable.Empty<MonthRecord>().ToLookup(r => r.StudentId);

                // Collect ordered month keys
                var allMonths = records
                    .SelectMany(g => g)
                    .Select(r => new { r.Yr, r.Mo })
                    .Distinct()
                    .OrderBy(m => m.Yr).ThenBy(m => m.Mo)
                    .Select(m => $"{m.Yr:D4}-{m.Mo:D2}")
                    .ToList();

                var rows = students.Select(s =>
                {
                    var monthData = new Dictionary<string, MonthCounts>();
                    int tp = 0, ta = 0, tl = 0, th = 0;

                    foreach (var rec in records[s.StudentId])
                    {
                        var key = $"{rec.Yr:D4}-{rec.Mo:D2}";
                        if (!monthData.ContainsKey(key))
                            monthData[key] = new MonthCounts();
                        if      (rec.Status == "Present") { monthData[key].Present++; tp++; }
                        else if (rec.Status == "Absent")  { monthData[key].Absent++;  ta++; }
                        else if (rec.Status == "Late")    { monthData[key].Late++;    tl++; }
                        else if (rec.Status == "HalfDay") { monthData[key].HalfDay++; th++; }
                    }

                    return new MonthlyAttendanceRowDto
                    {
                        AdmissionNo  = s.AdmissionNo,
                        StudentName  = s.StudentName,
                        TotalPresent = tp,
                        TotalAbsent  = ta,
                        TotalLate    = tl,
                        TotalHalfDay = th,
                        MonthData    = monthData,
                    };
                });

                return new MonthlyAttendanceSheetDto
                {
                    ClassName    = meta?.ClassName   ?? "",
                    SectionName  = meta?.SectionName ?? "",
                    AcademicYear = academicYear      ?? "",
                    Months       = allMonths,
                    Rows         = rows,
                };
            }
        }

        public IEnumerable<DailyAttendanceSummaryRowDto> GetDailyAttendanceSummary(
            string tenantDbName, int schoolId,
            DateTime dateFrom, DateTime dateTo,
            int? classId, int? sectionId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Query<DailyAttendanceSummaryRowDto>(
                    @"SELECT
                        CONVERT(VARCHAR(10), sa.attendance_date, 105)  AttendanceDate,
                        c.class_name                                   ClassName,
                        ISNULL(sec.section_name, '-')                  SectionName,
                        COUNT(DISTINCT s.student_id)                   TotalStudents,
                        SUM(CASE WHEN sa.status = 'Present' THEN 1 ELSE 0 END) Present,
                        SUM(CASE WHEN sa.status = 'Absent'  THEN 1 ELSE 0 END) Absent,
                        SUM(CASE WHEN sa.status = 'Late'    THEN 1 ELSE 0 END) Late,
                        SUM(CASE WHEN sa.status = 'HalfDay' THEN 1 ELSE 0 END) HalfDay
                      FROM student_attendance sa
                      JOIN students  s   ON s.student_id   = sa.student_id
                      LEFT JOIN classes   c   ON c.class_id    = s.class_id
                      LEFT JOIN sections  sec ON sec.section_id = s.section_id
                      WHERE sa.school_id          = @schoolId
                        AND sa.attendance_date BETWEEN @dateFrom AND @dateTo
                        AND (@classId   IS NULL OR s.class_id   = @classId)
                        AND (@sectionId IS NULL OR s.section_id = @sectionId)
                        AND s.academic_year_id = (
                            SELECT TOP 1 academic_year_id FROM academic_years
                            WHERE school_id = @schoolId AND status = 'Active'
                            ORDER BY is_current DESC, academic_year_id DESC)
                      GROUP BY sa.attendance_date, s.class_id, c.class_name,
                               s.section_id, sec.section_name
                      ORDER BY sa.attendance_date, c.class_name, sec.section_name",
                    new { schoolId, dateFrom, dateTo, classId, sectionId });
        }

        public IEnumerable<HomeworkStatementRowDto> GetHomeworkStatement(
            string tenantDbName, int schoolId,
            DateTime dateFrom, DateTime dateTo, int? classId, int? subjectId = null)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Query<HomeworkStatementRowDto>(
                    @"SELECT
                        CONVERT(VARCHAR(10), h.assigned_date, 105) AssignedDate,
                        ISNULL(c.class_name, '-')    ClassName,
                        ISNULL(sub.subject_name, '-') SubjectName,
                        h.title        Title,
                        ISNULL(h.description, '') Description,
                        h.created_by   AssignedBy
                      FROM homework h
                      LEFT JOIN classes  c   ON c.class_id    = h.class_id
                      LEFT JOIN subjects sub ON sub.subject_id = h.subject_id
                      WHERE h.school_id = @schoolId
                        AND h.status   != 'Cancelled'
                        AND h.assigned_date BETWEEN @dateFrom AND @dateTo
                        AND (@classId   IS NULL OR h.class_id   = @classId)
                        AND (@subjectId IS NULL OR h.subject_id = @subjectId)
                      ORDER BY sub.subject_name, h.assigned_date, c.class_name",
                    new { schoolId, dateFrom, dateTo, classId, subjectId });
        }

        public AcademicYearToppersDto GetAcademicYearToppers(
            string tenantDbName, int schoolId, int academicYearId,
            int? classId, int? sectionId, int topN)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var academicYear = conn.ExecuteScalar<string>(
                    "SELECT academic_year FROM academic_years WHERE academic_year_id = @academicYearId",
                    new { academicYearId }) ?? "";

                var examTypes = conn.Query<ExamTypeMeta>(
                    @"SELECT exam_type_id ExamTypeId, exam_type_name ExamTypeName
                      FROM exam_types
                      WHERE school_id = @schoolId AND academic_year_id = @academicYearId
                        AND status = 'Active'
                      ORDER BY ISNULL(display_order, 999), exam_type_name",
                    new { schoolId, academicYearId }).ToList();

                var students = conn.Query<TopperStudentMeta>(
                    @"SELECT s.student_id StudentId, s.admission_no AdmissionNo, s.student_name StudentName,
                             c.class_name ClassName, ISNULL(sec.section_name, '-') SectionName,
                             s.class_id ClassId, ISNULL(s.section_id, 0) SectionId
                      FROM students s
                      LEFT JOIN classes  c   ON c.class_id    = s.class_id
                      LEFT JOIN sections sec ON sec.section_id = s.section_id
                      WHERE s.school_id        = @schoolId
                        AND s.academic_year_id = @academicYearId
                        AND s.status IN ('Active','Y')
                        AND (@classId   IS NULL OR s.class_id   = @classId)
                        AND (@sectionId IS NULL OR s.section_id = @sectionId)
                      ORDER BY c.class_name, sec.section_name, s.student_name",
                    new { schoolId, academicYearId, classId, sectionId }).ToList();

                var ids = students.Select(s => s.StudentId).ToList();

                // Fetch all marks across all exam types in one query
                var allMarksByStudent = ids.Any()
                    ? conn.Query<TopperMarkRowWithExam>(
                        @"SELECT student_id StudentId, subject_id SubjectId, exam_type_id ExamTypeId,
                                 marks_obtained MarksObtained, max_marks MaxMarks, is_absent IsAbsent,
                                 activity_marks ActivityMarks, activity_max_marks ActivityMaxMarks
                          FROM student_marks sm
                          WHERE school_id        = @schoolId
                            AND academic_year_id = @academicYearId
                            AND student_id IN @ids" + ExcludeGradeOnly,
                        new { schoolId, academicYearId, ids })
                      .ToLookup(m => m.StudentId)
                    : Enumerable.Empty<TopperMarkRowWithExam>().ToLookup(m => m.StudentId);

                var examNames = examTypes.Select(e => e.ExamTypeName).ToList();

                // Build per-student totals
                var studentRows = students
                    .Where(s => allMarksByStudent[s.StudentId].Any())
                    .Select(s =>
                    {
                        var examTotals  = new Dictionary<string, string>();
                        decimal grandObt = 0, grandMax = 0;

                        foreach (var et in examTypes)
                        {
                            var examMarks = allMarksByStudent[s.StudentId]
                                .Where(m => m.ExamTypeId == et.ExamTypeId).ToList();

                            if (!examMarks.Any())
                            {
                                examTotals[et.ExamTypeName] = "—";
                                continue;
                            }

                            decimal eObt = 0, eMax = 0;
                            foreach (var m in examMarks)
                            {
                                eMax += m.MaxMarks + (m.ActivityMaxMarks ?? 0);
                                eObt += m.IsAbsent ? (m.ActivityMarks ?? 0) : m.MarksObtained + (m.ActivityMarks ?? 0);
                            }
                            examTotals[et.ExamTypeName] = $"{eObt}/{eMax}";
                            grandObt += eObt;
                            grandMax += eMax;
                        }

                        return new
                        {
                            s.StudentId, s.AdmissionNo, s.StudentName,
                            s.ClassName, s.SectionName, s.ClassId, s.SectionId,
                            TotalObtained = grandObt,
                            TotalMax      = grandMax,
                            Percentage    = grandMax > 0 ? Math.Round(grandObt / grandMax * 100, 1) : 0m,
                            ExamTotals    = examTotals,
                        };
                    }).ToList();

                var classes = studentRows
                    .GroupBy(r => new { r.ClassId, r.SectionId, r.ClassName, r.SectionName })
                    .OrderBy(g => g.Key.ClassName).ThenBy(g => g.Key.SectionName)
                    .Select(g =>
                    {
                        var sorted = g.OrderByDescending(r => r.Percentage)
                                      .ThenByDescending(r => r.TotalObtained)
                                      .ToList();
                        int displayRank = 1;
                        var ranked = sorted.Select((r, i) =>
                        {
                            if (i > 0 && r.Percentage != sorted[i - 1].Percentage)
                                displayRank++;   // dense: 1, 1, 2
                            return new AcademicYearTopperRowDto
                            {
                                Rank          = displayRank,
                                AdmissionNo   = r.AdmissionNo,
                                StudentName   = r.StudentName,
                                TotalObtained = r.TotalObtained,
                                TotalMax      = r.TotalMax,
                                Percentage    = r.Percentage,
                                ExamTotals    = r.ExamTotals,
                            };
                        }).ToList();

                        var topRows = topN > 0
                            ? ranked.Where(r => r.Rank <= topN).ToList()
                            : ranked;

                        return new AcademicYearTopperClassDto
                        {
                            ClassName   = g.Key.ClassName,
                            SectionName = g.Key.SectionName,
                            Rows        = topRows,
                        };
                    })
                    .Where(g => g.Rows.Any());

                return new AcademicYearToppersDto
                {
                    AcademicYear = academicYear,
                    ExamNames    = examNames,
                    Classes      = classes,
                };
            }
        }

        private class SubjectMeta            { public int SubjectId { get; set; } public string SubjectName { get; set; } }
        private class ExamTypeMeta           { public int ExamTypeId { get; set; } public string ExamTypeName { get; set; } }
        // ── Detained Students ─────────────────────────────────────────────

        public IEnumerable<DetainedStudentRowDto> GetDetainedStudents(
            string tenantDbName, int schoolId, int? academicYearId, int? classId, int? sectionId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Query<DetainedStudentRowDto>(
                    @"SELECT s.student_id                       StudentId,
                             s.admission_no                     AdmissionNo,
                             s.student_name                     StudentName,
                             ISNULL(c.class_name,    '')        ClassName,
                             ISNULL(sec.section_name,'')        SectionName,
                             ISNULL(ay.academic_year,'')        AcademicYear,
                             ISNULL(s.father_name,   '')        FatherName,
                             ISNULL(s.father_mobile, '')        FatherMobile,
                             ISNULL(s.detained_reason,'')       DetainedReason
                      FROM   students s
                      LEFT JOIN classes       c   ON c.class_id         = s.class_id
                      LEFT JOIN sections      sec ON sec.section_id      = s.section_id
                      LEFT JOIN academic_years ay  ON ay.academic_year_id = s.academic_year_id
                      WHERE  s.school_id           = @schoolId
                        AND  ISNULL(s.is_detained, 0) = 1
                        AND  (@academicYearId IS NULL OR s.academic_year_id = @academicYearId)
                        AND  (@classId        IS NULL OR s.class_id         = @classId)
                        AND  (@sectionId      IS NULL OR s.section_id       = @sectionId)
                      ORDER BY ay.academic_year DESC, c.class_name, sec.section_name, s.student_name",
                    new { schoolId, academicYearId, classId, sectionId });
        }

        // ── Regular Absentees ─────────────────────────────────────────────

        public IEnumerable<RegularAbsenteeRowDto> GetRegularAbsentees(
            string tenantDbName, int schoolId,
            DateTime dateFrom, DateTime dateTo,
            int minDays, int? classId, int? sectionId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Query<RegularAbsenteeRowDto>(
                    @"SELECT s.student_id                                       StudentId,
                             s.admission_no                                     AdmissionNo,
                             s.student_name                                     StudentName,
                             ISNULL(c.class_name,    '')                        ClassName,
                             ISNULL(sec.section_name,'')                        SectionName,
                             ISNULL(s.father_name,   '')                        FatherName,
                             ISNULL(s.father_mobile, '')                        FatherMobile,
                             COUNT(*)                                           AbsentDays,
                             CONVERT(VARCHAR(10), MAX(sa.attendance_date), 105) LastAbsentDate,
                             s.status                                           Status
                      FROM   students s
                      JOIN   student_attendance sa
                             ON  sa.student_id       = s.student_id
                             AND sa.school_id        = s.school_id
                             AND sa.status           = 'Absent'
                             AND sa.attendance_date BETWEEN @dateFrom AND @dateTo
                      LEFT JOIN classes  c   ON c.class_id    = s.class_id
                      LEFT JOIN sections sec ON sec.section_id = s.section_id
                      WHERE  s.school_id = @schoolId
                        AND  (@classId   IS NULL OR s.class_id   = @classId)
                        AND  (@sectionId IS NULL OR s.section_id = @sectionId)
                      GROUP BY s.student_id, s.admission_no, s.student_name,
                               c.class_name, sec.section_name,
                               s.father_name, s.father_mobile, s.status,
                               s.class_id, sec.section_id
                      HAVING COUNT(*) >= @minDays
                      ORDER BY COUNT(*) DESC, c.class_name, sec.section_name, s.student_name",
                    new { schoolId, dateFrom, dateTo, minDays, classId, sectionId });
        }

        // ── Mobile App Adoption ───────────────────────────────────────────
        // Tenant roster + master-DB parent_children (link exists = parent has completed
        // OTP login at least once) merged in C#, since parent_children lives in ascent_master
        // while students lives per-tenant. Matches primarily by student_unique_id (stable
        // across promotions); falls back to admission_no for links that predate that column
        // or haven't been refreshed by a re-login yet — see [[parent-children-student-unique-id]].
        // ── Fee Outstanding ────────────────────────────────────────────────────
        // Same arithmetic as the fee collection screens (FeeRepository.GetCrossYearFeeSummary):
        // per line = structure − paid − concession, school fees from fee_structures (admission_type
        // aware), transport from bus_fee_structures on the student's route, hostel from
        // hostel_fee_structures on the student's hostel. Set-based so a whole school loads in one go.
        // Students: the selected year only, status Active/'Y' (Blocked / TC / Inactive excluded;
        // detained students stay — they are still Active).
        public FeeOutstandingReportDto GetFeeOutstanding(
            string tenantDbName, int schoolId, int academicYearId,
            int? classId, int? sectionId, string category, bool onlyDues)
        {
            var cat = (category ?? "all").Trim().ToLowerInvariant();
            bool wantSchoolFees = cat != "transport" && cat != "hostel";
            bool wantTransport  = cat == "all" || cat == "transport";
            bool wantHostel     = cat == "all" || cat == "hostel";

            // fee_structures rows whose fee type is transport/hostel are ignored everywhere
            // (those fees come from bus/hostel structures) — "all" = admission + school + other.
            string feeWhere = cat == "all"
                ? "NOT (" + FeeRepository.BuildCategoryFilter("transport") + ") AND NOT (" +
                  FeeRepository.BuildCategoryFilter("hostel") + ")"
                : FeeRepository.BuildCategoryFilter(cat == "school" || cat == "admission" ? cat : "other");

            const string studentFilter =
                @"s.school_id = @schoolId AND s.academic_year_id = @academicYearId
                  AND s.status IN ('Active','Y')
                  AND (@classId   IS NULL OR s.class_id   = @classId)
                  AND (@sectionId IS NULL OR s.section_id = @sectionId)";

            var args = new { schoolId, academicYearId, classId, sectionId };

            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var students = conn.Query<FeeOutstandingRowDto>(
                    $@"SELECT s.student_id StudentId, s.admission_no AdmissionNo, s.student_name StudentName,
                              s.class_id ClassId, c.class_name ClassName,
                              ISNULL(sec.section_name, '') SectionName,
                              s.father_mobile FatherMobile
                       FROM students s
                       LEFT JOIN classes  c   ON c.class_id     = s.class_id
                       LEFT JOIN sections sec ON sec.section_id = s.section_id
                       WHERE {studentFilter}
                       ORDER BY ISNULL(c.sequence_no, 9999), c.class_name,
                                ISNULL(sec.section_name, ''), s.student_name",
                    args).ToList();

                var lines = new List<FeeOutstandingLine>();

                if (wantSchoolFees)
                    lines.AddRange(conn.Query<FeeOutstandingLine>(
                        $@"SELECT s.student_id StudentId, fs.term_id TermId, fs.fee_period_id FeePeriodId,
                                  fs.amount Amount,
                                  ISNULL(pd.paid, 0) Paid, ISNULL(cn.conc, 0) Concession
                           FROM students s
                           JOIN fee_structures fs
                             ON fs.class_id = s.class_id AND fs.fee_category_id = s.fee_category_id
                            AND fs.academic_year_id = s.academic_year_id AND fs.school_id = s.school_id
                            AND ISNULL(fs.status, 'Active') <> 'Inactive'
                            AND (fs.admission_type IS NULL OR fs.admission_type = s.join_type)
                           JOIN fee_types ft ON ft.fee_type_id = fs.fee_type_id
                           OUTER APPLY (
                               SELECT SUM(ri.net_amount) paid
                               FROM fee_receipt_items ri
                               JOIN fee_receipts r ON r.receipt_id = ri.receipt_id
                               WHERE ri.fee_type_id = fs.fee_type_id
                                 AND ISNULL(ri.term_id, 0)       = ISNULL(fs.term_id, 0)
                                 AND ISNULL(ri.fee_period_id, 0) = ISNULL(fs.fee_period_id, 0)
                                 AND r.student_id = s.student_id AND r.status = 'Active'
                                 AND ri.school_id = @schoolId) pd
                           OUTER APPLY (
                               SELECT SUM(fc.amount) conc
                               FROM fee_concessions fc
                               WHERE fc.student_id = s.student_id AND fc.fee_type_id = fs.fee_type_id
                                 AND fc.school_id = @schoolId AND fc.status = 'Active'
                                 AND ISNULL(fc.term_id, 0)       = ISNULL(fs.term_id, 0)
                                 AND ISNULL(fc.fee_period_id, 0) = ISNULL(fs.fee_period_id, 0)) cn
                           WHERE {studentFilter} AND ({feeWhere})",
                        args));

                if (wantTransport)
                    lines.AddRange(conn.Query<FeeOutstandingLine>(
                        $@"SELECT s.student_id StudentId, bfs.term_id TermId, bfs.fee_period_id FeePeriodId,
                                  bfs.amount Amount,
                                  ISNULL(pd.paid, 0) Paid, ISNULL(cn.conc, 0) Concession
                           FROM students s
                           JOIN bus_fee_structures bfs
                             ON bfs.route_id = s.bus_route_id AND bfs.academic_year_id = s.academic_year_id
                            AND bfs.school_id = s.school_id
                           OUTER APPLY (
                               SELECT SUM(fri.net_amount) paid
                               FROM fee_receipt_items fri
                               JOIN fee_receipts fr ON fr.receipt_id = fri.receipt_id
                               WHERE fri.bus_route_id = bfs.route_id
                                 AND ISNULL(fri.term_id, 0)       = ISNULL(bfs.term_id, 0)
                                 AND ISNULL(fri.fee_period_id, 0) = ISNULL(bfs.fee_period_id, 0)
                                 AND fr.student_id = s.student_id AND fr.status = 'Active'
                                 AND fri.school_id = @schoolId) pd
                           OUTER APPLY (
                               SELECT SUM(fc.amount) conc
                               FROM fee_concessions fc
                               WHERE fc.student_id = s.student_id AND fc.bus_route_id = bfs.route_id
                                 AND fc.school_id = @schoolId AND fc.status = 'Active'
                                 AND ISNULL(fc.term_id, 0)       = ISNULL(bfs.term_id, 0)
                                 AND ISNULL(fc.fee_period_id, 0) = ISNULL(bfs.fee_period_id, 0)) cn
                           WHERE {studentFilter} AND s.bus_route_id IS NOT NULL",
                        args));

                if (wantHostel)
                    lines.AddRange(conn.Query<FeeOutstandingLine>(
                        $@"SELECT s.student_id StudentId, hfs.term_id TermId, hfs.fee_period_id FeePeriodId,
                                  hfs.amount Amount,
                                  ISNULL(pd.paid, 0) Paid, ISNULL(cn.conc, 0) Concession
                           FROM students s
                           JOIN hostel_fee_structures hfs
                             ON hfs.hostel_id = s.hostel_id AND hfs.academic_year_id = s.academic_year_id
                            AND hfs.school_id = s.school_id
                           OUTER APPLY (
                               SELECT SUM(fri.net_amount) paid
                               FROM fee_receipt_items fri
                               JOIN fee_receipts fr ON fr.receipt_id = fri.receipt_id
                               WHERE fri.hostel_id = hfs.hostel_id
                                 AND ISNULL(fri.term_id, 0)       = ISNULL(hfs.term_id, 0)
                                 AND ISNULL(fri.fee_period_id, 0) = ISNULL(hfs.fee_period_id, 0)
                                 AND fr.student_id = s.student_id AND fr.status = 'Active'
                                 AND fri.school_id = @schoolId) pd
                           OUTER APPLY (
                               SELECT SUM(fc.amount) conc
                               FROM fee_concessions fc
                               WHERE fc.student_id = s.student_id AND fc.hostel_id = hfs.hostel_id
                                 AND fc.school_id = @schoolId AND fc.status = 'Active'
                                 AND ISNULL(fc.term_id, 0)       = ISNULL(hfs.term_id, 0)
                                 AND ISNULL(fc.fee_period_id, 0) = ISNULL(hfs.fee_period_id, 0)) cn
                           WHERE {studentFilter} AND s.hostel_id IS NOT NULL",
                        args));

                // Term / month columns: only those that actually carry a fee line — terms first
                // (order_no), then months (sequence_no), then lines with neither.
                var termIds   = lines.Where(l => l.TermId.HasValue).Select(l => l.TermId.Value).Distinct().ToList();
                var periodIds = lines.Where(l => !l.TermId.HasValue && l.FeePeriodId.HasValue)
                                     .Select(l => l.FeePeriodId.Value).Distinct().ToList();

                var columns = new List<FeeOutstandingColumnDto>();
                if (termIds.Count > 0)
                    columns.AddRange(conn.Query<FeeOutstandingColumnDto>(
                        @"SELECT 'T' + CAST(term_id AS VARCHAR(10)) [Key], term_name Label
                          FROM terms WHERE term_id IN @termIds
                          ORDER BY ISNULL(order_no, 9999), term_name",
                        new { termIds }));
                if (periodIds.Count > 0)
                    columns.AddRange(conn.Query<FeeOutstandingColumnDto>(
                        @"SELECT 'P' + CAST(fee_period_id AS VARCHAR(10)) [Key], period_label Label
                          FROM fee_periods WHERE fee_period_id IN @periodIds
                          ORDER BY ISNULL(sequence_no, 9999), year_no, month_no",
                        new { periodIds }));
                if (lines.Any(l => !l.TermId.HasValue && !l.FeePeriodId.HasValue))
                    columns.Add(new FeeOutstandingColumnDto { Key = "X", Label = "No Term" });

                var colIndex  = columns.Select((c, i) => new { c.Key, i }).ToDictionary(x => x.Key, x => x.i);
                var byStudent = lines.ToLookup(l => l.StudentId);

                var result = new FeeOutstandingReportDto { Columns = columns };
                foreach (var st in students)
                {
                    var due = new decimal?[columns.Count];
                    foreach (var l in byStudent[st.StudentId])
                    {
                        // Clamped at 0: an over-paid line never offsets another line's dues.
                        var lineDue = Math.Max(0m, l.Amount - l.Paid - l.Concession);
                        st.TotalFee    += l.Amount;
                        st.Concession  += l.Concession;
                        st.Paid        += l.Paid;
                        st.Outstanding += lineDue;

                        var key = l.TermId.HasValue ? "T" + l.TermId
                                : l.FeePeriodId.HasValue ? "P" + l.FeePeriodId : "X";
                        int idx;
                        if (colIndex.TryGetValue(key, out idx))
                            due[idx] = (due[idx] ?? 0m) + lineDue;
                    }
                    st.TermDue = due.ToList();
                    if (onlyDues && st.Outstanding <= 0) continue;
                    result.Rows.Add(st);
                }
                return result;
            }
        }

        private class FeeOutstandingLine
        {
            public long    StudentId   { get; set; }
            public int?    TermId      { get; set; }
            public int?    FeePeriodId { get; set; }
            public decimal Amount      { get; set; }
            public decimal Paid        { get; set; }
            public decimal Concession  { get; set; }
        }

        public IEnumerable<MobileAppAdoptionRowDto> GetMobileAppAdoption(
            string tenantDbName, int groupId, int schoolId, int? academicYearId, int? classId, int? sectionId)
        {
            List<AdoptionRosterRow> roster;
            using (var conn = _db.GetTenantConnection(tenantDbName))
                roster = conn.Query<AdoptionRosterRow>(
                    @"SELECT s.student_id                 StudentId,
                             s.student_unique_id           StudentUniqueId,
                             s.admission_no                AdmissionNo,
                             s.student_name                StudentName,
                             ISNULL(c.class_name,   '')     ClassName,
                             ISNULL(sec.section_name,'')    SectionName
                      FROM   students s
                      LEFT JOIN classes  c   ON c.class_id    = s.class_id
                      LEFT JOIN sections sec ON sec.section_id = s.section_id
                      WHERE  s.school_id = @schoolId
                        AND  s.status IN ('Active', 'Y')
                        AND  (@academicYearId IS NULL OR s.academic_year_id = @academicYearId)
                        AND  (@classId        IS NULL OR s.class_id         = @classId)
                        AND  (@sectionId      IS NULL OR s.section_id       = @sectionId)
                      ORDER BY c.sequence_no, sec.section_name, s.student_name",
                    new { schoolId, academicYearId, classId, sectionId }).AsList();

            List<AdoptionLinkRow> links;
            Dictionary<int, DateTime> lastActiveByParent;
            using (var conn = _db.GetMasterConnection())
            {
                links = conn.Query<AdoptionLinkRow>(
                    @"SELECT parent_id ParentId, student_unique_id StudentUniqueId, admission_no AdmissionNo, linked_at LinkedAt
                      FROM   parent_children
                      WHERE  group_id = @groupId AND school_id = @schoolId AND is_active = 1",
                    new { groupId, schoolId }).AsList();

                lastActiveByParent = conn.Query<AdoptionPushRow>(
                    @"SELECT parent_id ParentId, MAX(updated_at) LastActive
                      FROM   device_push_tokens
                      WHERE  group_id = @groupId AND school_id = @schoolId AND parent_id IS NOT NULL
                      GROUP BY parent_id",
                    new { groupId, schoolId })
                    .Where(r => r.LastActive.HasValue)
                    .ToDictionary(r => r.ParentId, r => r.LastActive.Value);
            }

            var byUniqueId  = links.Where(l => l.StudentUniqueId.HasValue)
                                    .GroupBy(l => l.StudentUniqueId.Value)
                                    .ToDictionary(g => g.Key, g => g.OrderByDescending(l => l.LinkedAt).First());
            var byAdmission = links.Where(l => !string.IsNullOrWhiteSpace(l.AdmissionNo))
                                    .GroupBy(l => l.AdmissionNo.Trim(), StringComparer.OrdinalIgnoreCase)
                                    .ToDictionary(g => g.Key, g => g.OrderByDescending(l => l.LinkedAt).First(), StringComparer.OrdinalIgnoreCase);

            var result = new List<MobileAppAdoptionRowDto>();
            foreach (var s in roster)
            {
                AdoptionLinkRow match = null;
                if (s.StudentUniqueId.HasValue && byUniqueId.TryGetValue(s.StudentUniqueId.Value, out var m1))
                    match = m1;
                else if (!string.IsNullOrWhiteSpace(s.AdmissionNo) && byAdmission.TryGetValue(s.AdmissionNo.Trim(), out var m2))
                    match = m2;

                DateTime? lastActive = null;
                if (match != null && lastActiveByParent.TryGetValue(match.ParentId, out var la)) lastActive = la;

                result.Add(new MobileAppAdoptionRowDto
                {
                    StudentId    = s.StudentId,
                    AdmissionNo  = s.AdmissionNo,
                    StudentName  = s.StudentName,
                    ClassName    = s.ClassName,
                    SectionName  = s.SectionName,
                    HasApp       = match != null,
                    LinkedAt     = match?.LinkedAt,
                    LastActiveAt = lastActive
                });
            }
            return result;
        }

        private class AdoptionRosterRow { public long StudentId { get; set; } public int? StudentUniqueId { get; set; } public string AdmissionNo { get; set; } public string StudentName { get; set; } public string ClassName { get; set; } public string SectionName { get; set; } }
        private class AdoptionLinkRow   { public int ParentId { get; set; } public int? StudentUniqueId { get; set; } public string AdmissionNo { get; set; } public DateTime LinkedAt { get; set; } }
        private class AdoptionPushRow   { public int ParentId { get; set; } public DateTime? LastActive { get; set; } }

        // Absent = absent for the written test only: show any internal marks as "8 (AB)".
        private static string AbsentCell(decimal? activityMarks)
            => activityMarks.HasValue ? $"{activityMarks.Value:0.##} (AB)" : "AB";

        private class TopperMarkRowWithExam  { public long StudentId { get; set; } public int SubjectId { get; set; } public int ExamTypeId { get; set; } public decimal MarksObtained { get; set; } public decimal MaxMarks { get; set; } public bool IsAbsent { get; set; } public decimal? ActivityMarks { get; set; } public decimal? ActivityMaxMarks { get; set; } }
        private class TopperStudentMeta  { public long StudentId { get; set; } public string AdmissionNo { get; set; } public string StudentName { get; set; } public string ClassName { get; set; } public string SectionName { get; set; } public int ClassId { get; set; } public int SectionId { get; set; } }
        private class TopperMarkRow      { public long StudentId { get; set; } public int SubjectId { get; set; } public decimal MarksObtained { get; set; } public decimal MaxMarks { get; set; } public bool IsAbsent { get; set; } public decimal? ActivityMarks { get; set; } public decimal? ActivityMaxMarks { get; set; } public int? SubjectMinMarks { get; set; } }
        private class ClassMeta   { public string ClassName { get; set; } public string SectionName { get; set; } }
        private class StudentMeta { public long StudentId { get; set; } public string AdmissionNo { get; set; } public string StudentName { get; set; } }
        private class DayRecord   { public long StudentId { get; set; } public int DayNo { get; set; } public string Status { get; set; } }
        private class MonthRecord  { public long StudentId { get; set; } public int Yr { get; set; } public int Mo { get; set; } public string Status { get; set; } }
        private class DateRecord   { public long StudentId { get; set; } public string DateKey { get; set; } public string Status { get; set; } }
    }
}
