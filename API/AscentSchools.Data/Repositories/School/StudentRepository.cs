using AscentSchools.Core.DTOs.School.Students;
using AscentSchools.Data.ConnectionFactory;
using Dapper;
using System.Collections.Generic;
using System.Text;

namespace AscentSchools.Data.Repositories.School
{
    public class StudentRepository
    {
        private readonly IConnectionFactory _db;
        public StudentRepository(IConnectionFactory db) { _db = db; }

        // ── List ──────────────────────────────────────────────────────────

        public IEnumerable<StudentListDto> GetAll(
            string tenantDbName, int schoolId,
            string search, int? classId, int? sectionId, int? academicYearId, string status,
            string bloodGroup = null, string joinType = null, int? busRouteId = null,
            int? hostelId = null, bool latestOnly = false)
        {
            var where = new StringBuilder("s.school_id = @schoolId");
            if (!string.IsNullOrWhiteSpace(search))
                where.Append(" AND (s.student_name LIKE @search OR s.admission_no LIKE @search)");
            if (classId.HasValue)
                where.Append(" AND s.class_id = @classId");
            if (sectionId.HasValue)
                where.Append(" AND s.section_id = @sectionId");
            if (academicYearId.HasValue)
                where.Append(" AND s.academic_year_id = @academicYearId");
            if (!string.IsNullOrWhiteSpace(status))
                where.Append(" AND s.status = @status");
            if (!string.IsNullOrWhiteSpace(bloodGroup))
                where.Append(" AND s.blood_group = @bloodGroup");
            if (!string.IsNullOrWhiteSpace(joinType))
                where.Append(" AND s.join_type = @joinType");
            if (busRouteId.HasValue)
                where.Append(" AND s.bus_route_id = @busRouteId");
            if (hostelId.HasValue)
                where.Append(" AND s.hostel_id = @hostelId");

            const string cols = @"
                       s.student_id StudentId, s.student_unique_id StudentUniqueId,
                       s.admission_no AdmissionNo,
                       s.student_name StudentName, c.class_name ClassName,
                       sec.section_name SectionName,
                       s.gender Gender, s.status Status,
                       s.photo_path PhotoPath, s.school_id SchoolId,
                       s.date_of_birth DateOfBirth,
                       s.father_name FatherName,
                       s.father_mobile FatherMobile,
                       s.blood_group BloodGroup,
                       s.blocked_reason BlockedReason,
                       ISNULL(s.is_detained, 0) IsDetained,
                       s.detained_reason DetainedReason,
                       s.join_type JoinType";

            string sql;
            if (latestOnly)
            {
                // Return only the latest academic year row per student (by admission_no)
                sql = $@"
                    SELECT {cols}
                    FROM (
                        SELECT s.*,
                               ROW_NUMBER() OVER (
                                   PARTITION BY s.admission_no, s.school_id
                                   ORDER BY s.academic_year_id DESC
                               ) rn
                        FROM students s
                        WHERE {where}
                    ) s
                    LEFT JOIN classes  c   ON c.class_id    = s.class_id
                    LEFT JOIN sections sec ON sec.section_id = s.section_id
                    WHERE s.rn = 1
                    ORDER BY s.student_name";
            }
            else
            {
                sql = $@"
                    SELECT {cols}
                    FROM students s
                    LEFT JOIN classes  c   ON c.class_id    = s.class_id
                    LEFT JOIN sections sec ON sec.section_id = s.section_id
                    WHERE {where}
                    ORDER BY s.student_name";
            }

            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Query<StudentListDto>(sql, new
                {
                    schoolId,
                    search        = $"%{search}%",
                    classId,
                    sectionId,
                    academicYearId,
                    status,
                    bloodGroup,
                    joinType,
                    busRouteId,
                    hostelId
                });
        }

        // ── Unique-ID helpers (used by parent portal fee lookup) ──────────

        public int? GetStudentUniqueId(string tenantDbName, int schoolId, long studentId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.QueryFirstOrDefault<int?>(
                    "SELECT student_unique_id FROM students WHERE student_id = @studentId AND school_id = @schoolId",
                    new { studentId, schoolId });
        }

        public long? GetStudentIdForYear(string tenantDbName, int schoolId, int studentUniqueId, int academicYearId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.QueryFirstOrDefault<long?>(
                    @"SELECT student_id FROM students
                      WHERE student_unique_id = @studentUniqueId AND academic_year_id = @academicYearId
                        AND school_id = @schoolId",
                    new { studentUniqueId, academicYearId, schoolId });
        }

        // ── Detail ────────────────────────────────────────────────────────

        public StudentDto GetById(string tenantDbName, int schoolId, long studentId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.QueryFirstOrDefault<StudentDto>(
                    @"SELECT
                        s.student_id StudentId, s.admission_no AdmissionNo,
                        s.school_unique_id SchoolUniqueId, s.student_name StudentName,
                        s.short_name ShortName, s.join_type JoinType,
                        s.gender Gender, s.date_of_birth DateOfBirth,
                        s.blood_group BloodGroup, s.status Status, s.photo_path PhotoPath,
                        s.academic_year_id AcademicYearId, ay.academic_year AcademicYear,
                        s.class_id ClassId, c.class_name ClassName,
                        s.branch_name BranchName, s.section_id SectionId,
                        sec.section_name SectionName, s.roll_no RollNo,
                        s.date_of_joining DateOfJoining, s.admission_date AdmissionDate,
                        s.fee_category_id FeeCategoryId, s.joining_class JoiningClass,
                        s.join_term JoinTerm,
                        s.guardian_type GuardianType,
                        s.father_name FatherName, s.father_qualification FatherQualification,
                        s.father_occupation FatherOccupation,
                        s.father_employment_type FatherEmploymentType,
                        s.father_mobile FatherMobile,
                        s.mother_name MotherName, s.mother_qualification MotherQualification,
                        s.mother_occupation MotherOccupation, s.mother_mobile MotherMobile,
                        s.annual_income AnnualIncome, s.family_children_count FamilyChildrenCount,
                        s.door_no DoorNo, s.address_area AddressArea,
                        s.address_city AddressCity, s.address_state AddressState,
                        s.permanent_address PermanentAddress, s.email Email,
                        s.caste Caste, s.caste_code CasteCode,
                        s.religion Religion, s.nationality Nationality,
                        s.aadhar_no AadharNo, s.udise_no UdiseNo,
                        s.dob_proof_submitted DobProofSubmitted,
                        s.caste_cert_submitted CasteCertSubmitted,
                        s.other_certificates OtherCertificates,
                        s.disability_status DisabilityStatus,
                        s.disability_type DisabilityType,
                        s.biometric_id BiometricId,
                        s.transport_type TransportType,
                        s.bus_route_id BusRouteId, s.bus_id BusId, s.bus_trip BusTrip,
                        s.student_type StudentType,
                        s.hostel_id HostelId, h.hostel_name HostelName,
                        s.scholarship_status ScholarshipStatus,
                        s.scholarship_description ScholarshipDescription,
                        s.mother_tongue MotherTongue,
                        s.first_language FirstLanguage, s.second_language SecondLanguage,
                        s.third_language ThirdLanguage,
                        s.reference_name ReferenceName, s.remarks Remarks,
                        s.spare_field_1 SpareField1, s.spare_field_2 SpareField2,
                        s.school_id SchoolId,
                        s.created_by CreatedBy, s.created_at CreatedAt,
                        s.updated_by UpdatedBy, s.updated_at UpdatedAt
                    FROM students s
                    LEFT JOIN classes        c   ON c.class_id         = s.class_id
                    LEFT JOIN sections      sec ON sec.section_id      = s.section_id
                    LEFT JOIN academic_years ay  ON ay.academic_year_id = s.academic_year_id
                    LEFT JOIN hostels        h   ON h.hostel_id        = s.hostel_id
                    WHERE s.student_id = @studentId AND s.school_id = @schoolId",
                    new { studentId, schoolId });
        }

        // ── History (temporal audit trail, Phase 79) ──────────────────────
        // Returns every version of the student row (current + history), newest first.
        public System.Collections.Generic.IEnumerable<StudentHistoryDto> GetHistory(
            string tenantDbName, int schoolId, long studentId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Query<StudentHistoryDto>(
                    @"SELECT
                        s.valid_from ValidFrom, s.valid_to ValidTo,
                        s.created_by CreatedBy, s.updated_by UpdatedBy, s.updated_at UpdatedAt,
                        s.admission_no AdmissionNo, s.student_name StudentName,
                        s.gender Gender, s.date_of_birth DateOfBirth, s.blood_group BloodGroup,
                        s.status Status, ay.academic_year AcademicYear,
                        c.class_name ClassName, sec.section_name SectionName, s.roll_no RollNo,
                        s.father_name FatherName, s.father_mobile FatherMobile,
                        s.mother_name MotherName, s.mother_mobile MotherMobile,
                        s.email Email, s.aadhar_no AadharNo
                      FROM students FOR SYSTEM_TIME ALL AS s
                      LEFT JOIN classes        c   ON c.class_id         = s.class_id
                      LEFT JOIN sections       sec ON sec.section_id     = s.section_id
                      LEFT JOIN academic_years ay  ON ay.academic_year_id = s.academic_year_id
                      WHERE s.student_id = @studentId AND s.school_id = @schoolId
                      ORDER BY s.valid_from DESC",
                    new { studentId, schoolId });
        }

        // ── Student 360 overview ──────────────────────────────────────────
        // studentId = any year's row; academicYearId picks the year (null = that row's year).
        // Years / Receipts / Sms span every year via student_unique_id. Returns null if not found.
        public StudentOverviewDto GetOverview(
            string tenantDbName, int groupId, int schoolId, long studentId, int? academicYearId)
        {
            StudentOverviewDto o;
            List<long> allIds;
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var uniqueId = conn.QueryFirstOrDefault<int?>(
                    "SELECT student_unique_id FROM students WHERE student_id = @studentId AND school_id = @schoolId",
                    new { studentId, schoolId });

                // Resolve the selected year's row (falls back to the requested row itself)
                long rowId = studentId;
                if (uniqueId.HasValue && academicYearId.HasValue)
                {
                    var yearRow = conn.QueryFirstOrDefault<long?>(
                        @"SELECT TOP 1 student_id FROM students
                          WHERE student_unique_id = @uniqueId AND academic_year_id = @academicYearId
                            AND school_id = @schoolId",
                        new { uniqueId, academicYearId, schoolId });
                    if (yearRow.HasValue) rowId = yearRow.Value;
                }

                o = conn.QueryFirstOrDefault<StudentOverviewDto>(
                    @"SELECT s.student_id StudentId, s.student_unique_id StudentUniqueId,
                             s.academic_year_id AcademicYearId, ay.academic_year AcademicYear,
                             s.is_detained IsDetained, s.detained_reason DetainedReason,
                             s.blocked_reason BlockedReason,
                             br.route_name RouteName, b.bus_name BusName
                      FROM students s
                      LEFT JOIN academic_years ay ON ay.academic_year_id = s.academic_year_id
                      LEFT JOIN bus_routes     br ON br.route_id         = s.bus_route_id
                      LEFT JOIN buses          b  ON b.bus_id            = s.bus_id
                      WHERE s.student_id = @rowId AND s.school_id = @schoolId",
                    new { rowId, schoolId });
                if (o == null) return null;

                // Every enrolled year (one row per academic year)
                o.Years = conn.Query<StudentEnrollmentDto>(
                    @"SELECT s.student_id StudentId, s.academic_year_id AcademicYearId,
                             ay.academic_year AcademicYear, c.class_name ClassName,
                             sec.section_name SectionName, s.roll_no RollNo,
                             s.status Status, s.is_detained IsDetained
                      FROM students s
                      LEFT JOIN academic_years ay  ON ay.academic_year_id = s.academic_year_id
                      LEFT JOIN classes        c   ON c.class_id          = s.class_id
                      LEFT JOIN sections       sec ON sec.section_id      = s.section_id
                      WHERE s.school_id = @schoolId
                        AND (s.student_id = @rowId OR (@uniqueId IS NOT NULL AND s.student_unique_id = @uniqueId))
                      ORDER BY s.academic_year_id DESC",
                    new { rowId, uniqueId, schoolId }).AsList();
                allIds = o.Years.ConvertAll(y => y.StudentId);
                if (!allIds.Contains(rowId)) allIds.Add(rowId);

                // Attendance per month for the selected year's row
                o.Attendance = conn.Query<StudentAttendanceMonthDto>(
                    @"SELECT YEAR(attendance_date) [Year], MONTH(attendance_date) [Month],
                             SUM(CASE WHEN status <> 'Holiday' THEN 1 ELSE 0 END) WorkingDays,
                             SUM(CASE WHEN status = 'Present' THEN 1 ELSE 0 END) Present,
                             SUM(CASE WHEN status = 'Absent'  THEN 1 ELSE 0 END) Absent,
                             SUM(CASE WHEN status = 'Late'    THEN 1 ELSE 0 END) Late,
                             SUM(CASE WHEN status = 'HalfDay' THEN 1 ELSE 0 END) HalfDay
                      FROM student_attendance
                      WHERE student_id = @rowId AND school_id = @schoolId
                      GROUP BY YEAR(attendance_date), MONTH(attendance_date)
                      ORDER BY [Year], [Month]",
                    new { rowId, schoolId }).AsList();

                o.RecentAbsences = conn.Query<StudentAbsenceDto>(
                    @"SELECT TOP 15 attendance_date AttendanceDate, status Status, remarks Remarks
                      FROM student_attendance
                      WHERE student_id = @rowId AND school_id = @schoolId
                        AND status IN ('Absent', 'HalfDay')
                      ORDER BY attendance_date DESC",
                    new { rowId, schoolId }).AsList();

                // Exam totals + competition rank within the selected year's class + section.
                // Grade-only subjects (class_subjects.grade_only) are left out, as on the marks card.
                o.Exams = conn.Query<StudentExamSummaryDto>(
                    @";WITH me AS (
                          SELECT class_id, section_id, academic_year_id
                          FROM students WHERE student_id = @rowId AND school_id = @schoolId
                      ), t AS (
                          SELECT sm.student_id, sm.exam_type_id,
                                 SUM(CASE WHEN sm.is_absent = 1 THEN ISNULL(sm.activity_marks, 0)   -- absent = written only
                                          ELSE sm.marks_obtained + ISNULL(sm.activity_marks, 0) END) Total,
                                 SUM(sm.max_marks + ISNULL(sm.activity_max_marks, 0))            MaxTotal,
                                 COUNT(1)                                                          SubjectCount,
                                 SUM(CASE WHEN sm.is_absent = 1 THEN 1 ELSE 0 END)                AbsentSubjects
                          FROM student_marks sm
                          JOIN students s ON s.student_id = sm.student_id
                          JOIN me ON s.class_id = me.class_id
                                 AND ISNULL(s.section_id, 0) = ISNULL(me.section_id, 0)
                                 AND s.academic_year_id = me.academic_year_id
                          WHERE sm.school_id = @schoolId
                            AND sm.academic_year_id = me.academic_year_id" + ExcludeGradeOnly + @"
                          GROUP BY sm.student_id, sm.exam_type_id
                      ), r AS (
                          SELECT t.*,
                                 DENSE_RANK() OVER (PARTITION BY exam_type_id ORDER BY Total DESC) [Rank],
                                 COUNT(1) OVER (PARTITION BY exam_type_id)                     RankOutOf
                          FROM t
                      )
                      SELECT r.exam_type_id ExamTypeId, et.exam_type_name ExamTypeName,
                             r.Total, r.MaxTotal, r.SubjectCount, r.AbsentSubjects, r.[Rank], r.RankOutOf
                      FROM r
                      JOIN exam_types et ON et.exam_type_id = r.exam_type_id
                      WHERE r.student_id = @rowId
                      ORDER BY ISNULL(et.display_order, 9999), et.exam_type_id",
                    new { rowId, schoolId }).AsList();

                o.Receipts = conn.Query<StudentReceiptSummaryDto>(
                    @"SELECT fr.receipt_id ReceiptId, fr.receipt_no ReceiptNo,
                             fr.payment_date PaymentDate, fr.total_amount TotalAmount,
                             pm.mode_name PaymentMode, fr.status Status,
                             ay.academic_year AcademicYear, fr.created_by CreatedBy
                      FROM fee_receipts fr
                      LEFT JOIN payment_modes  pm ON pm.payment_mode_id  = fr.payment_mode_id
                      LEFT JOIN academic_years ay ON ay.academic_year_id = fr.academic_year_id
                      WHERE fr.school_id = @schoolId
                        AND (fr.student_id IN @allIds
                             OR (@uniqueId IS NOT NULL AND fr.student_unique_id = @uniqueId))
                      ORDER BY fr.payment_date DESC, fr.receipt_id DESC",
                    new { allIds, uniqueId, schoolId }).AsList();

                o.Sms = conn.Query<StudentSmsDto>(
                    @"SELECT TOP 50 sent_at SentAt, sms_type SmsType, mobile Mobile,
                             message Message, status Status, sent_by SentBy
                      FROM sms_logs
                      WHERE school_id = @schoolId AND student_id IN @allIds
                      ORDER BY sent_at DESC",
                    new { allIds, schoolId }).AsList();
            }

            // Mobile app: a parent_children link (master DB) for any of this student's rows
            using (var conn = _db.GetMasterConnection())
            {
                var uid = o.StudentUniqueId;
                o.AppLinkedOn = conn.QueryFirstOrDefault<System.DateTime?>(
                    @"SELECT MIN(linked_at) FROM parent_children
                      WHERE group_id = @groupId AND school_id = @schoolId AND is_active = 1
                        AND (student_id IN @allIds OR (@uid IS NOT NULL AND student_unique_id = @uid))",
                    new { groupId, schoolId, allIds, uid });
                o.HasMobileApp = o.AppLinkedOn.HasValue;
            }
            return o;
        }

        // Same filter as ReportsRepository: drop marks of a class's grade-only subjects.
        private const string ExcludeGradeOnly =
            @" AND NOT EXISTS (SELECT 1 FROM class_subjects gcs
                               JOIN students gs ON gs.student_id = sm.student_id
                               WHERE gcs.school_id = sm.school_id
                                 AND gcs.academic_year_id = sm.academic_year_id
                                 AND gcs.class_id = gs.class_id
                                 AND gcs.subject_id = sm.subject_id
                                 AND gcs.grade_only = 1 AND gcs.status = 'Active')";

        // ── Create ────────────────────────────────────────────────────────

        public long Create(string tenantDbName, int schoolId, SaveStudentRequest r, string createdBy = null)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.QuerySingle<long>(
                    @"INSERT INTO students (
                        student_unique_id,
                        admission_no, school_unique_id, student_name, short_name, join_type,
                        gender, date_of_birth, blood_group, status,
                        academic_year_id, class_id, branch_name, section_id, roll_no,
                        date_of_joining, admission_date, fee_category_id,
                        joining_class, join_term,
                        guardian_type,
                        father_name, father_qualification, father_occupation,
                        father_employment_type, father_mobile,
                        mother_name, mother_qualification, mother_occupation, mother_mobile,
                        annual_income, family_children_count,
                        door_no, address_area, address_city, address_state,
                        permanent_address, email,
                        caste, caste_code, religion, nationality,
                        aadhar_no, udise_no,
                        dob_proof_submitted, caste_cert_submitted, other_certificates,
                        disability_status, disability_type, biometric_id,
                        transport_type, bus_route_id, bus_id, bus_trip,
                        student_type, hostel_id,
                        scholarship_status, scholarship_description,
                        mother_tongue, first_language, second_language, third_language,
                        reference_name, remarks, spare_field_1, spare_field_2,
                        school_id, created_by
                      ) VALUES (
                        (SELECT ISNULL(MAX(student_unique_id), 0) + 1 FROM students WHERE school_id = @schoolId),
                        @AdmissionNo, @SchoolUniqueId, @StudentName, @ShortName, @JoinType,
                        @Gender, @DateOfBirth, @BloodGroup, @Status,
                        @AcademicYearId, @ClassId, @BranchName, @SectionId, @RollNo,
                        @DateOfJoining, @AdmissionDate, @FeeCategoryId,
                        @JoiningClass, @JoinTerm,
                        @GuardianType,
                        @FatherName, @FatherQualification, @FatherOccupation,
                        @FatherEmploymentType, @FatherMobile,
                        @MotherName, @MotherQualification, @MotherOccupation, @MotherMobile,
                        @AnnualIncome, @FamilyChildrenCount,
                        @DoorNo, @AddressArea, @AddressCity, @AddressState,
                        @PermanentAddress, @Email,
                        @Caste, @CasteCode, @Religion, @Nationality,
                        @AadharNo, @UdiseNo,
                        @DobProofSubmitted, @CasteCertSubmitted, @OtherCertificates,
                        @DisabilityStatus, @DisabilityType, @BiometricId,
                        @TransportType, @BusRouteId, @BusId, @BusTrip,
                        @StudentType, @HostelId,
                        @ScholarshipStatus, @ScholarshipDescription,
                        @MotherTongue, @FirstLanguage, @SecondLanguage, @ThirdLanguage,
                        @ReferenceName, @Remarks, @SpareField1, @SpareField2,
                        @schoolId, @createdBy
                      );
                      SELECT CAST(SCOPE_IDENTITY() AS BIGINT)",
                    new
                    {
                        r.AdmissionNo, r.SchoolUniqueId, r.StudentName, r.ShortName, r.JoinType,
                        r.Gender, r.DateOfBirth, r.BloodGroup, r.Status,
                        r.AcademicYearId, r.ClassId, r.BranchName, r.SectionId, r.RollNo,
                        r.DateOfJoining, r.AdmissionDate, r.FeeCategoryId,
                        r.JoiningClass, r.JoinTerm,
                        r.GuardianType,
                        r.FatherName, r.FatherQualification, r.FatherOccupation,
                        r.FatherEmploymentType, r.FatherMobile,
                        r.MotherName, r.MotherQualification, r.MotherOccupation, r.MotherMobile,
                        r.AnnualIncome, r.FamilyChildrenCount,
                        r.DoorNo, r.AddressArea, r.AddressCity, r.AddressState,
                        r.PermanentAddress, r.Email,
                        r.Caste, r.CasteCode, r.Religion, r.Nationality,
                        r.AadharNo, r.UdiseNo,
                        r.DobProofSubmitted, r.CasteCertSubmitted, r.OtherCertificates,
                        r.DisabilityStatus, r.DisabilityType, r.BiometricId,
                        r.TransportType, r.BusRouteId, r.BusId, r.BusTrip,
                        r.StudentType, r.HostelId,
                        r.ScholarshipStatus, r.ScholarshipDescription,
                        r.MotherTongue, r.FirstLanguage, r.SecondLanguage, r.ThirdLanguage,
                        r.ReferenceName, r.Remarks, r.SpareField1, r.SpareField2,
                        schoolId, createdBy
                    });
        }

        // ── Update ────────────────────────────────────────────────────────

        public void Update(string tenantDbName, int schoolId, long studentId, SaveStudentRequest r, string updatedBy = null)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                conn.Execute(
                    @"UPDATE students SET
                        admission_no = @AdmissionNo,
                        student_name = @StudentName, short_name = @ShortName,
                        join_type = @JoinType, gender = @Gender,
                        date_of_birth = @DateOfBirth, blood_group = @BloodGroup, status = @Status,
                        academic_year_id = @AcademicYearId, class_id = @ClassId,
                        branch_name = @BranchName, section_id = @SectionId, roll_no = @RollNo,
                        date_of_joining = @DateOfJoining, admission_date = @AdmissionDate,
                        fee_category_id = @FeeCategoryId,
                        joining_class = @JoiningClass, join_term = @JoinTerm,
                        guardian_type = @GuardianType,
                        father_name = @FatherName, father_qualification = @FatherQualification,
                        father_occupation = @FatherOccupation,
                        father_employment_type = @FatherEmploymentType,
                        father_mobile = @FatherMobile,
                        mother_name = @MotherName, mother_qualification = @MotherQualification,
                        mother_occupation = @MotherOccupation, mother_mobile = @MotherMobile,
                        annual_income = @AnnualIncome, family_children_count = @FamilyChildrenCount,
                        door_no = @DoorNo, address_area = @AddressArea,
                        address_city = @AddressCity, address_state = @AddressState,
                        permanent_address = @PermanentAddress, email = @Email,
                        caste = @Caste, caste_code = @CasteCode,
                        religion = @Religion, nationality = @Nationality,
                        aadhar_no = @AadharNo, udise_no = @UdiseNo,
                        dob_proof_submitted = @DobProofSubmitted,
                        caste_cert_submitted = @CasteCertSubmitted,
                        other_certificates = @OtherCertificates,
                        disability_status = @DisabilityStatus, disability_type = @DisabilityType,
                        biometric_id = @BiometricId,
                        transport_type = @TransportType,
                        bus_route_id = @BusRouteId, bus_id = @BusId, bus_trip = @BusTrip,
                        student_type = @StudentType, hostel_id = @HostelId,
                        scholarship_status = @ScholarshipStatus,
                        scholarship_description = @ScholarshipDescription,
                        mother_tongue = @MotherTongue,
                        first_language = @FirstLanguage, second_language = @SecondLanguage,
                        third_language = @ThirdLanguage,
                        reference_name = @ReferenceName, remarks = @Remarks,
                        spare_field_1 = @SpareField1, spare_field_2 = @SpareField2,
                        updated_by = @updatedBy, updated_at = GETDATE()
                      WHERE student_id = @studentId AND school_id = @schoolId",
                    new
                    {
                        r.AdmissionNo, r.StudentName, r.ShortName, r.JoinType,
                        r.Gender, r.DateOfBirth, r.BloodGroup, r.Status,
                        r.AcademicYearId, r.ClassId, r.BranchName, r.SectionId, r.RollNo,
                        r.DateOfJoining, r.AdmissionDate, r.FeeCategoryId,
                        r.JoiningClass, r.JoinTerm,
                        r.GuardianType,
                        r.FatherName, r.FatherQualification, r.FatherOccupation,
                        r.FatherEmploymentType, r.FatherMobile,
                        r.MotherName, r.MotherQualification, r.MotherOccupation, r.MotherMobile,
                        r.AnnualIncome, r.FamilyChildrenCount,
                        r.DoorNo, r.AddressArea, r.AddressCity, r.AddressState,
                        r.PermanentAddress, r.Email,
                        r.Caste, r.CasteCode, r.Religion, r.Nationality,
                        r.AadharNo, r.UdiseNo,
                        r.DobProofSubmitted, r.CasteCertSubmitted, r.OtherCertificates,
                        r.DisabilityStatus, r.DisabilityType, r.BiometricId,
                        r.TransportType, r.BusRouteId, r.BusId, r.BusTrip,
                        r.StudentType, r.HostelId,
                        r.ScholarshipStatus, r.ScholarshipDescription,
                        r.MotherTongue, r.FirstLanguage, r.SecondLanguage, r.ThirdLanguage,
                        r.ReferenceName, r.Remarks, r.SpareField1, r.SpareField2,
                        studentId, schoolId, updatedBy
                    });
        }

        // ── Change Section ────────────────────────────────────────────────

        public void ChangeSection(string tenantDbName, int schoolId, long studentId, int sectionId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                conn.Execute(
                    "UPDATE students SET section_id = @sectionId WHERE student_id = @studentId AND school_id = @schoolId",
                    new { sectionId, studentId, schoolId });
        }

        // ── Photo ─────────────────────────────────────────────────────────

        public void UpdatePhotoPath(string tenantDbName, int schoolId, long studentId, string photoPath)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                conn.Execute(
                    "UPDATE students SET photo_path = @photoPath WHERE student_id = @studentId AND school_id = @schoolId",
                    new { photoPath, studentId, schoolId });
        }

        // ── Promotion ─────────────────────────────────────────────────────────

        public IEnumerable<PromotePreviewDto> GetForPromotion(
            string tenantDbName, int schoolId, int fromYearId, int fromClassId, int? fromSectionId)
        {
            var where = new StringBuilder(
                "s.school_id = @schoolId AND s.academic_year_id = @fromYearId AND s.class_id = @fromClassId AND s.status IN ('Active','Y') AND ISNULL(s.is_detained,0) = 0");
            if (fromSectionId.HasValue)
                where.Append(" AND s.section_id = @fromSectionId");

            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Query<PromotePreviewDto>($@"
                    SELECT s.student_id StudentId, s.admission_no AdmissionNo,
                           s.student_name StudentName, c.class_name ClassName,
                           sec.section_name SectionName
                    FROM students s
                    LEFT JOIN classes  c   ON c.class_id    = s.class_id
                    LEFT JOIN sections sec ON sec.section_id = s.section_id
                    WHERE {where}
                    ORDER BY s.student_name",
                    new { schoolId, fromYearId, fromClassId, fromSectionId });
        }

        public int CountDetained(
            string tenantDbName, int schoolId, int fromYearId, int fromClassId, int? fromSectionId)
        {
            var where = new StringBuilder(
                "school_id = @schoolId AND academic_year_id = @fromYearId AND class_id = @fromClassId AND status IN ('Active','Y') AND ISNULL(is_detained,0) = 1");
            if (fromSectionId.HasValue)
                where.Append(" AND section_id = @fromSectionId");

            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.QuerySingle<int>(
                    $"SELECT COUNT(*) FROM students WHERE {where}",
                    new { schoolId, fromYearId, fromClassId, fromSectionId });
        }

        public PromoteStudentsResult Promote(
            string tenantDbName, int schoolId, PromoteStudentsRequest req)
        {
            var result = new PromoteStudentsResult();

            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var students = GetForPromotion(
                    tenantDbName, schoolId, req.FromAcademicYearId, req.FromClassId, req.FromSectionId);


                foreach (var s in students)
                {
                    result.Total++;

                    // Skip if already promoted (row for this admission_no + target year exists)
                    var exists = conn.ExecuteScalar<int>(
                        @"SELECT COUNT(1) FROM students
                          WHERE admission_no = @admNo AND school_id = @schoolId
                            AND academic_year_id = @toYearId",
                        new { admNo = s.AdmissionNo, schoolId, toYearId = req.ToAcademicYearId });

                    if (exists > 0) { result.Skipped++; continue; }

                    int? resolvedSectionId = req.ToSectionId;

                    // Copy all personal fields; set new academic placement
                    conn.Execute(@"
                        INSERT INTO students (
                            school_id, student_unique_id, admission_no, school_unique_id, student_name, short_name,
                            join_type, guardian_type,
                            father_name, father_qualification, father_occupation,
                            father_employment_type, father_mobile,
                            mother_name, mother_qualification, mother_occupation, mother_mobile,
                            date_of_birth, date_of_joining, admission_date,
                            gender, blood_group, caste, caste_code, religion, nationality,
                            door_no, address_area, address_city, address_state, permanent_address,
                            email, annual_income, family_children_count,
                            aadhar_no, dob_proof_submitted, caste_cert_submitted, other_certificates,
                            transport_type, bus_route_id, bus_id, bus_trip,
                            joining_class, join_term, remarks, photo_path,
                            disability_status, disability_type, reference_name,
                            student_type, scholarship_status, scholarship_description,
                            hostel_name, biometric_id, mother_tongue,
                            first_language, second_language, third_language,
                            udise_no, spare_field_1, spare_field_2, branch_name,
                            fee_category_id,
                            academic_year_id, class_id, section_id, roll_no, status, created_by
                        )
                        SELECT
                            school_id, student_unique_id, admission_no, school_unique_id, student_name, short_name,
                            join_type, guardian_type,
                            father_name, father_qualification, father_occupation,
                            father_employment_type, father_mobile,
                            mother_name, mother_qualification, mother_occupation, mother_mobile,
                            date_of_birth, date_of_joining, admission_date,
                            gender, blood_group, caste, caste_code, religion, nationality,
                            door_no, address_area, address_city, address_state, permanent_address,
                            email, annual_income, family_children_count,
                            aadhar_no, dob_proof_submitted, caste_cert_submitted, other_certificates,
                            transport_type, bus_route_id, bus_id, bus_trip,
                            joining_class, join_term, remarks, photo_path,
                            disability_status, disability_type, reference_name,
                            student_type, scholarship_status, scholarship_description,
                            hostel_name, biometric_id, mother_tongue,
                            first_language, second_language, third_language,
                            udise_no, spare_field_1, spare_field_2, branch_name,
                            fee_category_id,
                            @toYearId, @toClassId, @resolvedSectionId, NULL, 'Active', @promotedBy
                        FROM students
                        WHERE student_id = @studentId",
                        new {
                            studentId         = s.StudentId,
                            toYearId          = req.ToAcademicYearId,
                            toClassId         = req.ToClassId,
                            resolvedSectionId,
                            promotedBy        = "promotion"
                        });

                    result.Promoted++;
                }
            }

            return result;
        }

        // ── Bulk import ───────────────────────────────────────────────────────

        public BulkImportResult BulkCreate(string tenantDbName, int schoolId, BulkStudentImportRequest request, string createdBy = null)
        {
            var result = new BulkImportResult { Total = request.Rows.Count };
            bool isSync = string.Equals(createdBy, "synctool", System.StringComparison.OrdinalIgnoreCase);

            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                // Default fee category for sync inserts ('General'; NULL if the school has none)
                var generalFeeCategoryId = conn.ExecuteScalar<int?>(
                    "SELECT TOP 1 fee_category_id FROM fee_categories WHERE category_name = 'General' AND school_id = @schoolId ORDER BY fee_category_id",
                    new { schoolId });

                // Build lookup maps once
                var years    = conn.Query<BulkLookup>("SELECT academic_year_id AS Id, academic_year AS Name FROM academic_years WHERE school_id = @schoolId", new { schoolId });
                var classes  = conn.Query<BulkLookup>("SELECT class_id AS Id, class_name AS Name FROM classes WHERE school_id = @schoolId", new { schoolId });
                var sections = conn.Query<BulkSectionLookup>("SELECT section_id AS SectionId, class_id AS ClassId, section_name AS SectionName FROM sections WHERE school_id = @schoolId", new { schoolId });
                var cats     = conn.Query<BulkLookup>("SELECT fee_category_id AS Id, category_name AS Name FROM fee_categories WHERE school_id = @schoolId", new { schoolId });
                // Routes/buses: Active row wins on a duplicate name (same convention the
                // migration tool uses for the same lookup).
                var routes   = conn.Query<BulkStatusLookup>("SELECT route_id AS Id, route_name AS Name, status AS Status FROM bus_routes WHERE school_id = @schoolId", new { schoolId });
                var buses    = conn.Query<BulkStatusLookup>("SELECT bus_id AS Id, bus_name AS Name, status AS Status FROM buses WHERE school_id = @schoolId", new { schoolId });

                var yearMap    = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);
                var classMap   = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);
                var sectionMap = new System.Collections.Generic.Dictionary<string, int>(); // key: "classId|sectionName"
                var catMap     = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);
                var routeMap   = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);
                var busMap     = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);

                foreach (var y in years)   yearMap[y.Name]  = y.Id;
                foreach (var c in classes)  classMap[c.Name] = c.Id;
                foreach (var s in sections) sectionMap[$"{s.ClassId}|{s.SectionName.ToLower()}"] = s.SectionId;
                foreach (var c in cats)     catMap[c.Name]   = c.Id;
                AddActiveWins(routeMap, routes);
                AddActiveWins(busMap, buses);

                // Track admission numbers seen in this batch (duplicate detection within the file)
                var seenInBatch = new System.Collections.Generic.HashSet<string>(System.StringComparer.OrdinalIgnoreCase);

                foreach (var row in request.Rows)
                {
                    // ── Validate required fields ──────────────────────────────
                    if (string.IsNullOrWhiteSpace(row.AdmissionNo))
                    { AddError(result, row, null, "AdmissionNo is required"); continue; }

                    if (string.IsNullOrWhiteSpace(row.StudentName))
                    { AddError(result, row, row.AdmissionNo, "StudentName is required"); continue; }

                    // ── Duplicate within batch ────────────────────────────────
                    if (!seenInBatch.Add(row.AdmissionNo.Trim()))
                    { AddError(result, row, row.AdmissionNo, "Duplicate AdmissionNo in file"); continue; }

                    // ── Duplicate in DB ───────────────────────────────────────
                    // Non-upsert: any existing admission_no (any year) is an error.
                    // Upsert: handled after lookups, matching on admission_no + academic_year.
                    if (!request.Upsert)
                    {
                        var exists = conn.ExecuteScalar<int>(
                            "SELECT COUNT(1) FROM students WHERE admission_no = @admNo AND school_id = @schoolId",
                            new { admNo = row.AdmissionNo.Trim(), schoolId });
                        if (exists > 0)
                        { AddError(result, row, row.AdmissionNo, "AdmissionNo already exists"); continue; }
                    }

                    // ── Resolve lookups ───────────────────────────────────────
                    int? academicYearId = null;
                    if (!string.IsNullOrWhiteSpace(row.AcademicYear))
                    {
                        if (!yearMap.TryGetValue(row.AcademicYear.Trim(), out var yid))
                        { AddError(result, row, row.AdmissionNo, $"Academic year '{row.AcademicYear}' not found"); continue; }
                        academicYearId = yid;
                    }

                    int? classId = null;
                    if (!string.IsNullOrWhiteSpace(row.ClassName))
                    {
                        if (!classMap.TryGetValue(row.ClassName.Trim(), out var cid))
                        { AddError(result, row, row.AdmissionNo, $"Class '{row.ClassName}' not found"); continue; }
                        classId = cid;
                    }

                    int? sectionId = null;
                    if (!string.IsNullOrWhiteSpace(row.SectionName) && classId.HasValue)
                    {
                        var skey = $"{classId.Value}|{row.SectionName.Trim().ToLower()}";
                        if (!sectionMap.TryGetValue(skey, out var sid))
                        { AddError(result, row, row.AdmissionNo, $"Section '{row.SectionName}' not found for class '{row.ClassName}'"); continue; }
                        sectionId = sid;
                    }

                    int? feeCategoryId = null;
                    if (!string.IsNullOrWhiteSpace(row.FeeCategory))
                    {
                        if (!catMap.TryGetValue(row.FeeCategory.Trim(), out var fcid))
                        { AddError(result, row, row.AdmissionNo, $"Fee category '{row.FeeCategory}' not found"); continue; }
                        feeCategoryId = fcid;
                    }
                    // Sync inserts with no explicit category default to 'General' (NULL if none exists).
                    if (isSync && feeCategoryId == null)
                        feeCategoryId = generalFeeCategoryId;

                    // Transport — matched by name; a name that doesn't match anything is left
                    // NULL rather than failing the row (same lenient posture as the optional
                    // date fields below — a bad route/bus name shouldn't block the whole import).
                    int? busRouteId = null;
                    if (!string.IsNullOrWhiteSpace(row.RouteName) && routeMap.TryGetValue(row.RouteName.Trim(), out var rid))
                        busRouteId = rid;
                    int? busId = null;
                    if (!string.IsNullOrWhiteSpace(row.BusName) && busMap.TryGetValue(row.BusName.Trim(), out var bid))
                        busId = bid;

                    // Extended optional dates (lenient — unparseable → NULL, row not failed)
                    System.DateTime? doj     = TryParseDate(row.DateOfJoining);
                    System.DateTime? admDate = TryParseDate(row.AdmissionDate);

                    // ── Parse optional date ───────────────────────────────────
                    System.DateTime? dob = null;
                    if (!string.IsNullOrWhiteSpace(row.DateOfBirth))
                    {
                        System.DateTime parsed;
                        string[] formats = { "dd/MM/yyyy", "yyyy-MM-dd", "dd-MM-yyyy", "MM/dd/yyyy" };
                        if (!System.DateTime.TryParseExact(row.DateOfBirth.Trim(), formats,
                                System.Globalization.CultureInfo.InvariantCulture,
                                System.Globalization.DateTimeStyles.None, out parsed))
                        { AddError(result, row, row.AdmissionNo, $"Invalid DateOfBirth '{row.DateOfBirth}'. Use dd/MM/yyyy"); continue; }
                        dob = parsed;
                    }

                    var status = string.IsNullOrWhiteSpace(row.Status) ? "Active" : row.Status.Trim();

                    // ── Field lengths ─────────────────────────────
                    // Legacy VB6 columns are wider than several of ours (nationality,
                    // transport_type, blood_group ... are VARCHAR(10)). Check up front so the
                    // operator gets "Nationality too long (13 chars, max 10)" naming the field,
                    // rather than SQL Server's "String or binary data would be truncated",
                    // which only names the offending column on SQL Server 2019+.
                    var tooLong = FindOverlongField(row, status);
                    if (tooLong != null)
                    { AddError(result, row, row.AdmissionNo, tooLong); continue; }

                    // Every DB write below is per-row guarded: one bad row must not abort the
                    // whole batch. An unhandled exception here reaches the caller as an opaque
                    // 500 "An error has occurred." and takes every good row in the batch with it.
                    try
                    {

                    // ── Upsert: update existing row for this student + academic year ──
                    // Match on the STABLE student_unique_id + academic_year when the caller
                    // provides it (sync tool) — this catches students whose admission_no
                    // changed on promotion in the legacy system (UKG→1st etc.), which the
                    // old admission_no match missed → duplicate inserts. When no unique id is
                    // supplied (web CSV import), fall back to admission_no + academic_year.
                    // On match we update personal/contact fields AND admission_no (it may have
                    // changed); year-specific fields (class, section, roll, fee category,
                    // status) are left untouched (managed elsewhere).
                    if (request.Upsert)
                    {
                        long? existingId;
                        if (row.StudentUniqueId.HasValue)
                            existingId = conn.ExecuteScalar<long?>(
                                @"SELECT TOP 1 student_id FROM students
                                  WHERE student_unique_id = @uniqueId AND academic_year_id = @yearId AND school_id = @schoolId
                                  ORDER BY student_id",
                                new { uniqueId = row.StudentUniqueId.Value, yearId = academicYearId, schoolId });
                        else
                            existingId = conn.ExecuteScalar<long?>(
                                @"SELECT TOP 1 student_id FROM students
                                  WHERE admission_no = @admNo AND academic_year_id = @yearId AND school_id = @schoolId
                                  ORDER BY student_id",
                                new { admNo = row.AdmissionNo.Trim(), yearId = academicYearId, schoolId });

                        if (existingId.HasValue)
                        {
                            conn.Execute(@"
                                UPDATE students SET
                                    admission_no           = @admissionNo,
                                    student_name           = @studentName,
                                    gender                 = @gender,
                                    date_of_birth          = @dob,
                                    father_name            = @fatherName,
                                    mother_name            = @motherName,
                                    father_mobile          = @fatherMobile,
                                    mother_mobile          = @motherMobile,
                                    aadhar_no              = @aadharNo,
                                    caste                  = @caste,
                                    caste_code             = @casteCode,
                                    religion               = @religion,
                                    mother_tongue          = @motherTongue,
                                    join_type              = @joinType,
                                    father_occupation      = @fatherOccupation,
                                    father_employment_type = @fatherEmploymentType,
                                    mother_occupation      = @motherOccupation,
                                    date_of_joining        = @doj,
                                    fee_category_id        = @feeCategoryId,
                                    nationality            = @nationality,
                                    door_no                = @doorNo,
                                    address_area           = @addressArea,
                                    address_city           = @addressCity,
                                    address_state          = @addressState,
                                    permanent_address      = @permanentAddress,
                                    email                  = @email,
                                    annual_income          = @annualIncome,
                                    family_children_count  = @familyChildrenCount,
                                    dob_proof_submitted    = @dobProofSubmitted,
                                    caste_cert_submitted   = @casteCertSubmitted,
                                    transport_type         = @transportType,
                                    bus_route_id           = @busRouteId,
                                    bus_id                 = @busId,
                                    admission_date         = @admDate,
                                    student_type           = @studentType,
                                    blood_group            = @bloodGroup,
                                    join_term              = @joinTerm,
                                    first_language         = @firstLanguage,
                                    third_language         = @thirdLanguage,
                                    udise_no               = @udiseNo
                                WHERE student_id = @existingId AND school_id = @schoolId",
                                new {
                                    admissionNo  = row.AdmissionNo.Trim(),
                                    studentName  = row.StudentName.Trim(),
                                    gender       = row.Gender,
                                    dob,
                                    fatherName   = row.FatherName,
                                    motherName   = row.MotherName,
                                    fatherMobile = row.FatherMobile,
                                    motherMobile = row.MotherMobile,
                                    aadharNo     = row.AadharNo,
                                    caste        = row.Caste,
                                    casteCode    = row.CasteCode,
                                    religion     = row.Religion,
                                    motherTongue = row.MotherTongue,
                                    joinType             = row.JoinType,
                                    fatherOccupation     = row.FatherOccupation,
                                    fatherEmploymentType = row.FatherEmploymentType,
                                    motherOccupation     = row.MotherOccupation,
                                    doj,
                                    feeCategoryId,
                                    nationality          = row.Nationality,
                                    doorNo               = row.DoorNo,
                                    addressArea          = row.AddressArea,
                                    addressCity          = row.AddressCity,
                                    addressState         = row.AddressState,
                                    permanentAddress     = row.PermanentAddress,
                                    email                = row.Email,
                                    annualIncome         = row.AnnualIncome,
                                    familyChildrenCount  = row.FamilyChildrenCount,
                                    dobProofSubmitted    = row.DobProofSubmitted,
                                    casteCertSubmitted   = row.CasteCertSubmitted,
                                    transportType        = row.TransportType,
                                    busRouteId,
                                    busId,
                                    admDate,
                                    studentType          = row.StudentType,
                                    bloodGroup           = row.BloodGroup,
                                    joinTerm             = row.JoinTerm,
                                    firstLanguage        = row.FirstLanguage,
                                    thirdLanguage        = row.ThirdLanguage,
                                    udiseNo              = row.UdiseNo,
                                    existingId   = existingId.Value,
                                    schoolId
                                });
                            result.Updated++;
                            continue;
                        }
                    }

                    // ── Insert ────────────────────────────────────────────────
                    conn.Execute(@"
                        INSERT INTO students
                            (student_unique_id,
                             school_id, admission_no, student_name, gender, date_of_birth,
                             academic_year_id, class_id, section_id, roll_no,
                             fee_category_id, father_name, mother_name,
                             father_mobile, mother_mobile,
                             aadhar_no, caste, caste_code, religion,
                             joining_class, mother_tongue, status,
                             join_type, father_occupation, father_employment_type, mother_occupation,
                             date_of_joining, nationality, door_no, address_area, address_city, address_state,
                             permanent_address, email, annual_income, family_children_count,
                             dob_proof_submitted, caste_cert_submitted, transport_type, bus_route_id, bus_id,
                             admission_date,
                             student_type, blood_group, join_term, first_language, third_language, udise_no,
                             created_by)
                        VALUES
                            (ISNULL(@providedUniqueId,
                                 ISNULL(
                                     (SELECT TOP 1 su.student_unique_id FROM students su
                                      WHERE su.admission_no = @admissionNo AND su.school_id = @schoolId
                                        AND su.student_unique_id IS NOT NULL
                                      ORDER BY su.academic_year_id DESC),
                                     (SELECT ISNULL(MAX(student_unique_id), 0) + 1 FROM students WHERE school_id = @schoolId))),
                             @schoolId, @admissionNo, @studentName, @gender, @dob,
                             @academicYearId, @classId, @sectionId, @rollNo,
                             @feeCategoryId, @fatherName, @motherName,
                             @fatherMobile, @motherMobile,
                             @aadharNo, @caste, @casteCode, @religion,
                             @joiningClass, @motherTongue, @status,
                             @joinType, @fatherOccupation, @fatherEmploymentType, @motherOccupation,
                             @doj, @nationality, @doorNo, @addressArea, @addressCity, @addressState,
                             @permanentAddress, @email, @annualIncome, @familyChildrenCount,
                             @dobProofSubmitted, @casteCertSubmitted, @transportType, @busRouteId, @busId,
                             @admDate,
                             @studentType, @bloodGroup, @joinTerm, @firstLanguage, @thirdLanguage, @udiseNo,
                             @createdBy)",
                        new {
                            schoolId,
                            providedUniqueId = row.StudentUniqueId,
                            admissionNo   = row.AdmissionNo.Trim(),
                            studentName   = row.StudentName.Trim(),
                            gender        = row.Gender,
                            dob,
                            academicYearId,
                            classId,
                            sectionId,
                            rollNo        = row.RollNo,
                            feeCategoryId,
                            fatherName    = row.FatherName,
                            motherName    = row.MotherName,
                            fatherMobile  = row.FatherMobile,
                            motherMobile  = row.MotherMobile,
                            aadharNo      = row.AadharNo,
                            caste         = row.Caste,
                            casteCode     = row.CasteCode,
                            religion      = row.Religion,
                            joiningClass  = row.JoiningClass,
                            motherTongue  = row.MotherTongue,
                            joinType             = row.JoinType,
                            fatherOccupation     = row.FatherOccupation,
                            fatherEmploymentType = row.FatherEmploymentType,
                            motherOccupation     = row.MotherOccupation,
                            doj,
                            nationality          = row.Nationality,
                            doorNo               = row.DoorNo,
                            addressArea          = row.AddressArea,
                            addressCity          = row.AddressCity,
                            addressState         = row.AddressState,
                            permanentAddress     = row.PermanentAddress,
                            email                = row.Email,
                            annualIncome         = row.AnnualIncome,
                            familyChildrenCount  = row.FamilyChildrenCount,
                            dobProofSubmitted    = row.DobProofSubmitted,
                            casteCertSubmitted   = row.CasteCertSubmitted,
                            transportType        = row.TransportType,
                            busRouteId,
                            busId,
                            admDate,
                            studentType          = row.StudentType,
                            bloodGroup           = row.BloodGroup,
                            joinTerm             = row.JoinTerm,
                            firstLanguage        = row.FirstLanguage,
                            thirdLanguage        = row.ThirdLanguage,
                            udiseNo              = row.UdiseNo,
                            createdBy,
                            status
                        });

                    result.Imported++;
                    }
                    catch (System.Exception ex)
                    {
                        // Report the row and carry on. The innermost message carries the real
                        // SQL reason (truncation, FK violation, numeric overflow ...).
                        var reason = ex;
                        while (reason.InnerException != null) reason = reason.InnerException;
                        AddError(result, row, row.AdmissionNo, reason.Message);
                    }
                }
            }

            result.Failed = result.Total - result.Imported - result.Updated;
            return result;
        }

        // ── Date of birth bulk update (AscentSyncTool) ─────────────────────
        // Narrow repair tool — touches ONLY date_of_birth, nothing else on the row.
        // Matches student_unique_id + academic year first (stable across
        // promotions), falling back to admission_no + academic year.
        public DobUpdateResult BulkUpdateDateOfBirth(string tenantDbName, int schoolId, DobUpdateRequest request)
        {
            var result = new DobUpdateResult { Total = request.Rows.Count };

            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var years = conn.Query<BulkLookup>(
                    "SELECT academic_year_id AS Id, academic_year AS Name FROM academic_years WHERE school_id = @schoolId",
                    new { schoolId });
                var yearMap = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);
                foreach (var y in years) yearMap[y.Name] = y.Id;

                var rowNum = 0;
                foreach (var row in request.Rows)
                {
                    rowNum++;
                    try
                    {
                        // A blank legacy DOB means there's nothing to copy — never null out an
                        // existing value just because the source row happens to be empty.
                        if (!row.DateOfBirth.HasValue)
                        { result.NoLegacyDob++; continue; }

                        if (string.IsNullOrWhiteSpace(row.AcademicYear) || !yearMap.TryGetValue(row.AcademicYear.Trim(), out var academicYearId))
                        {
                            AddDobError(result, rowNum, row.AdmissionNo, $"Academic year '{row.AcademicYear}' not found");
                            result.Failed++;
                            continue;
                        }

                        long? existingId = null;
                        if (row.StudentUniqueId.HasValue)
                            existingId = conn.ExecuteScalar<long?>(
                                @"SELECT TOP 1 student_id FROM students
                                  WHERE student_unique_id = @uniqueId AND academic_year_id = @academicYearId AND school_id = @schoolId
                                  ORDER BY student_id",
                                new { uniqueId = row.StudentUniqueId.Value, academicYearId, schoolId });

                        if (!existingId.HasValue && !string.IsNullOrWhiteSpace(row.AdmissionNo))
                            existingId = conn.ExecuteScalar<long?>(
                                @"SELECT TOP 1 student_id FROM students
                                  WHERE admission_no = @admNo AND academic_year_id = @academicYearId AND school_id = @schoolId
                                  ORDER BY student_id",
                                new { admNo = row.AdmissionNo.Trim(), academicYearId, schoolId });

                        if (!existingId.HasValue)
                        { result.NotFound++; continue; }

                        var currentDob = conn.ExecuteScalar<System.DateTime?>(
                            "SELECT date_of_birth FROM students WHERE student_id = @existingId AND school_id = @schoolId",
                            new { existingId = existingId.Value, schoolId });

                        if (currentDob.HasValue && currentDob.Value.Date == row.DateOfBirth.Value.Date)
                        { result.Unchanged++; continue; }

                        conn.Execute(
                            "UPDATE students SET date_of_birth = @dob WHERE student_id = @existingId AND school_id = @schoolId",
                            new { dob = row.DateOfBirth.Value, existingId = existingId.Value, schoolId });
                        result.Updated++;
                    }
                    catch (System.Exception ex)
                    {
                        var reason = ex;
                        while (reason.InnerException != null) reason = reason.InnerException;
                        AddDobError(result, rowNum, row.AdmissionNo, reason.Message);
                        result.Failed++;
                    }
                }
            }

            return result;
        }

        private static void AddDobError(DobUpdateResult result, int row, string admNo, string reason)
        {
            result.Errors.Add(new BulkRowError { Row = row, AdmissionNo = admNo, Reason = reason });
        }

        // ── Block / Unblock ───────────────────────────────────────────────

        public void BlockStudent(string tenantDbName, int schoolId, long studentId, string reason)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                conn.Execute(
                    @"UPDATE students
                      SET status = 'Blocked', blocked_reason = @reason
                      WHERE student_id = @studentId AND school_id = @schoolId",
                    new { studentId, schoolId, reason });
        }

        public void UnblockStudent(string tenantDbName, int schoolId, long studentId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                conn.Execute(
                    @"UPDATE students
                      SET status = 'Active', blocked_reason = NULL
                      WHERE student_id = @studentId AND school_id = @schoolId",
                    new { studentId, schoolId });
        }

        // ── Detain / Release ──────────────────────────────────────────────

        public void DetainStudent(string tenantDbName, int schoolId, long studentId, string reason)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                conn.Execute(
                    @"UPDATE students
                      SET is_detained = 1, detained_reason = @reason
                      WHERE student_id = @studentId AND school_id = @schoolId",
                    new { studentId, schoolId, reason });
        }

        public void ReleaseStudent(string tenantDbName, int schoolId, long studentId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                conn.Execute(
                    @"UPDATE students
                      SET is_detained = 0, detained_reason = NULL
                      WHERE student_id = @studentId AND school_id = @schoolId",
                    new { studentId, schoolId });
        }

        private static void AddError(BulkImportResult result, StudentBulkRow row, string admNo, string reason)
        {
            result.Errors.Add(new BulkRowError
            {
                Row         = row.RowNumber,
                AdmissionNo = admNo,
                Identifier  = admNo,
                Reason      = reason
            });
        }

        // Destination column widths for the string fields a bulk row can write.
        // Keep in sync with the students table in tenant_tables.sql.
        private static readonly System.Tuple<string, int>[] StudentFieldWidths =
        {
            System.Tuple.Create("AdmissionNo", 20),       System.Tuple.Create("StudentName", 105),
            System.Tuple.Create("Gender", 10),            System.Tuple.Create("RollNo", 10),
            System.Tuple.Create("FatherName", 50),        System.Tuple.Create("MotherName", 50),
            System.Tuple.Create("FatherMobile", 20),      System.Tuple.Create("MotherMobile", 20),
            System.Tuple.Create("AadharNo", 25),          System.Tuple.Create("Caste", 25),
            System.Tuple.Create("CasteCode", 10),         System.Tuple.Create("Religion", 20),
            System.Tuple.Create("JoiningClass", 20),      System.Tuple.Create("MotherTongue", 25),
            System.Tuple.Create("Status", 10),            System.Tuple.Create("JoinType", 10),
            System.Tuple.Create("FatherOccupation", 50),  System.Tuple.Create("FatherEmploymentType", 50),
            System.Tuple.Create("MotherOccupation", 50),  System.Tuple.Create("Nationality", 10),
            System.Tuple.Create("DoorNo", 50),            System.Tuple.Create("AddressArea", 50),
            System.Tuple.Create("AddressCity", 50),       System.Tuple.Create("AddressState", 50),
            System.Tuple.Create("PermanentAddress", 150), System.Tuple.Create("Email", 50),
            System.Tuple.Create("DobProofSubmitted", 10), System.Tuple.Create("CasteCertSubmitted", 10),
            System.Tuple.Create("TransportType", 10),     System.Tuple.Create("StudentType", 15),
            System.Tuple.Create("BloodGroup", 10),        System.Tuple.Create("JoinTerm", 20),
            System.Tuple.Create("FirstLanguage", 25),     System.Tuple.Create("ThirdLanguage", 25),
            System.Tuple.Create("UdiseNo", 35)
        };

        /// <summary>First field whose value exceeds its column width, described for the operator; null when all fit.</summary>
        private static string FindOverlongField(StudentBulkRow row, string status)
        {
            foreach (var f in StudentFieldWidths)
            {
                var value = f.Item1 == "Status" ? status : GetStudentField(row, f.Item1);
                if (string.IsNullOrWhiteSpace(value)) continue;

                var trimmed = value.Trim();
                if (trimmed.Length > f.Item2)
                    return string.Format("{0} too long ({1} chars, max {2}): '{3}'",
                        f.Item1, trimmed.Length, f.Item2, trimmed);
            }
            return null;
        }

        private static string GetStudentField(StudentBulkRow row, string name)
        {
            switch (name)
            {
                case "AdmissionNo":          return row.AdmissionNo;
                case "StudentName":          return row.StudentName;
                case "Gender":               return row.Gender;
                case "RollNo":               return row.RollNo;
                case "FatherName":           return row.FatherName;
                case "MotherName":           return row.MotherName;
                case "FatherMobile":         return row.FatherMobile;
                case "MotherMobile":         return row.MotherMobile;
                case "AadharNo":             return row.AadharNo;
                case "Caste":                return row.Caste;
                case "CasteCode":            return row.CasteCode;
                case "Religion":             return row.Religion;
                case "JoiningClass":         return row.JoiningClass;
                case "MotherTongue":         return row.MotherTongue;
                case "JoinType":             return row.JoinType;
                case "FatherOccupation":     return row.FatherOccupation;
                case "FatherEmploymentType": return row.FatherEmploymentType;
                case "MotherOccupation":     return row.MotherOccupation;
                case "Nationality":          return row.Nationality;
                case "DoorNo":               return row.DoorNo;
                case "AddressArea":          return row.AddressArea;
                case "AddressCity":          return row.AddressCity;
                case "AddressState":         return row.AddressState;
                case "PermanentAddress":     return row.PermanentAddress;
                case "Email":                return row.Email;
                case "DobProofSubmitted":    return row.DobProofSubmitted;
                case "CasteCertSubmitted":   return row.CasteCertSubmitted;
                case "TransportType":        return row.TransportType;
                case "StudentType":          return row.StudentType;
                case "BloodGroup":           return row.BloodGroup;
                case "JoinTerm":             return row.JoinTerm;
                case "FirstLanguage":        return row.FirstLanguage;
                case "ThirdLanguage":        return row.ThirdLanguage;
                case "UdiseNo":              return row.UdiseNo;
                default:                     return null;
            }
        }

        // Lenient date parse for optional extended date fields — NULL when blank/unparseable.
        private static System.DateTime? TryParseDate(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            string[] formats = { "dd/MM/yyyy", "yyyy-MM-dd", "dd-MM-yyyy", "MM/dd/yyyy" };
            return System.DateTime.TryParseExact(s.Trim(), formats,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var d) ? d : (System.DateTime?)null;
        }

        // Builds a name → id map where an Active row wins over a non-Active one sharing the
        // same name (same convention the migration tool uses for route/bus name lookups).
        private static void AddActiveWins(System.Collections.Generic.Dictionary<string, int> map, System.Collections.Generic.IEnumerable<BulkStatusLookup> rows)
        {
            var mapStatus = new System.Collections.Generic.Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var r in rows)
            {
                var key = r.Name?.Trim() ?? "";
                if (string.IsNullOrEmpty(key)) continue;
                var status = r.Status?.Trim() ?? "";
                if (!map.ContainsKey(key))
                {
                    map[key] = r.Id;
                    mapStatus[key] = status;
                }
                else if (string.Equals(status, "Active", System.StringComparison.OrdinalIgnoreCase)
                      && !string.Equals(mapStatus[key], "Active", System.StringComparison.OrdinalIgnoreCase))
                {
                    map[key] = r.Id;
                    mapStatus[key] = status;
                }
            }
        }
    }

    internal class BulkLookup
    {
        public int    Id   { get; set; }
        public string Name { get; set; }
    }

    internal class BulkSectionLookup
    {
        public int    SectionId   { get; set; }
        public int    ClassId     { get; set; }
        public string SectionName { get; set; }
    }

    internal class BulkStatusLookup
    {
        public int    Id     { get; set; }
        public string Name   { get; set; }
        public string Status { get; set; }
    }
}
