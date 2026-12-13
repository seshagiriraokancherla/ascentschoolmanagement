using AscentSchools.Core.DTOs.School.Enquiry;
using AscentSchools.Core.DTOs.School.Master;
using AscentSchools.Data.ConnectionFactory;
using Dapper;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AscentSchools.Data.Repositories.School
{
    /// <summary>
    /// Admission enquiries (Phase 159): the public form (create only) and the staff follow-up page.
    /// Tables: admission_enquiries, admission_enquiry_siblings.
    /// </summary>
    public class EnquiryRepository
    {
        private const string IstNow = "CAST(SYSDATETIMEOFFSET() AT TIME ZONE 'India Standard Time' AS DATETIME)";

        private readonly IConnectionFactory _db;
        public EnquiryRepository(IConnectionFactory db) { _db = db; }

        public bool TablesExist(string tenantDbName)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.ExecuteScalar<int>(
                    "SELECT CASE WHEN OBJECT_ID('admission_enquiries', 'U') IS NULL THEN 0 ELSE 1 END") == 1;
        }

        // ── Public form lookups ───────────────────────────────────────────

        public List<EnquiryOptionDto> GetClasses(string tenantDbName, int schoolId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Query<EnquiryOptionDto>(
                    @"SELECT class_id Id, class_name Label
                      FROM   classes
                      WHERE  school_id = @schoolId AND ISNULL(status, 'Active') IN ('Active', 'Y')
                      ORDER BY ISNULL(sequence_no, 9999), class_name", new { schoolId }).AsList();
        }

        /// <summary>The school's current year label — the year marked Current, else the latest Active year.</summary>
        public string GetCurrentYearLabel(string tenantDbName, int schoolId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.QueryFirstOrDefault<string>(
                    @"SELECT TOP 1 LTRIM(RTRIM(academic_year)) FROM academic_years
                      WHERE  school_id = @schoolId AND status = 'Active'
                      ORDER BY is_current DESC, academic_year_id DESC", new { schoolId });
        }

        /// <summary>The academic_years row for a label, if the school has created it (any status).</summary>
        public int? FindYearIdByLabel(string tenantDbName, int schoolId, string label)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.QueryFirstOrDefault<int?>(
                    @"SELECT TOP 1 academic_year_id FROM academic_years
                      WHERE  school_id = @schoolId AND LTRIM(RTRIM(academic_year)) = @label
                      ORDER BY CASE WHEN status = 'Active' THEN 0 ELSE 1 END, academic_year_id DESC",
                    new { schoolId, label });
        }

        // ── Abuse checks (all counted from the enquiries table itself) ──────

        public int CountByIpSince(string tenantDbName, string ip, DateTime since)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.ExecuteScalar<int>(
                    "SELECT COUNT(1) FROM admission_enquiries WHERE submitted_ip = @ip AND created_at >= @since",
                    new { ip, since });
        }

        public int CountByMobileSince(string tenantDbName, int schoolId, string mobile, DateTime since)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.ExecuteScalar<int>(
                    @"SELECT COUNT(1) FROM admission_enquiries
                      WHERE school_id = @schoolId AND contact_mobile = @mobile AND created_at >= @since",
                    new { schoolId, mobile, since });
        }

        public int CountBySchoolSince(string tenantDbName, int schoolId, DateTime since)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.ExecuteScalar<int>(
                    "SELECT COUNT(1) FROM admission_enquiries WHERE school_id = @schoolId AND created_at >= @since",
                    new { schoolId, since });
        }

        /// <summary>True when staff marked an earlier enquiry from this IP or mobile as Spam (last 180 days).</summary>
        public bool IsBlocked(string tenantDbName, string ip, string mobile, DateTime since)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.ExecuteScalar<int>(
                    @"SELECT COUNT(1) FROM admission_enquiries
                      WHERE status = 'Spam' AND created_at >= @since
                        AND (submitted_ip = @ip OR contact_mobile = @mobile)",
                    new { ip, mobile, since }) > 0;
        }

        /// <summary>Same mobile + same student name recently → the existing enquiry number.</summary>
        public string FindRecentDuplicate(string tenantDbName, int schoolId, string mobile, string studentName, DateTime since)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.QueryFirstOrDefault<string>(
                    @"SELECT TOP 1 enquiry_no FROM admission_enquiries
                      WHERE school_id = @schoolId AND contact_mobile = @mobile
                        AND LOWER(LTRIM(RTRIM(student_name))) = LOWER(LTRIM(RTRIM(@studentName)))
                        AND created_at >= @since
                      ORDER BY enquiry_id DESC",
                    new { schoolId, mobile, studentName, since });
        }

        public bool ClassBelongsToSchool(string tenantDbName, int schoolId, int classId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.ExecuteScalar<int>(
                    "SELECT COUNT(1) FROM classes WHERE class_id = @classId AND school_id = @schoolId",
                    new { classId, schoolId }) > 0;
        }

        // ── Create (public) ──────────────────────────────────────────────

        /// <summary>
        /// Inserts the enquiry + siblings in one transaction and returns its number, ENQ{yyyy}-{00001}
        /// (counter per school per calendar year, IST). The counter row is locked so two
        /// simultaneous submissions can't get the same number.
        /// </summary>
        public string Create(string tenantDbName, SubmitEnquiryRequest r, DateTime? dob,
                             List<(EnquirySiblingDto Sibling, DateTime? Dob)> siblings,
                             string ip, string userAgent, int istYear)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
            using (var tx = conn.BeginTransaction())
            {
                var prefix = $"ENQ{istYear}-";
                var last = conn.ExecuteScalar<int?>(
                    @"SELECT MAX(TRY_CAST(SUBSTRING(enquiry_no, LEN(@prefix) + 1, 10) AS INT))
                      FROM   admission_enquiries WITH (UPDLOCK, HOLDLOCK)
                      WHERE  school_id = @SchoolId AND enquiry_no LIKE @pattern",
                    new { prefix, r.SchoolId, pattern = prefix + "%" }, tx) ?? 0;
                var enquiryNo = prefix + (last + 1).ToString("D5");

                var id = conn.ExecuteScalar<int>(
                    @"INSERT INTO admission_enquiries
                        (enquiry_no, school_id, academic_year_id, academic_year_label, class_id, enquiry_for, enquiry_for_other,
                         student_name, father_name, mother_name, gender, date_of_birth,
                         father_mobile, father_email, mother_mobile, mother_email,
                         guardian_name, guardian_mobile, guardian_email, primary_contact, contact_mobile,
                         address, area, city, state, pin_code, country,
                         present_school, present_grade, present_board, present_board_other, present_school_city,
                         sources, employee_reference, source_other,
                         sibling_count, consent, status, submitted_ip, user_agent)
                      VALUES
                        (@enquiryNo, @SchoolId, @AcademicYearId, @AcademicYearLabel, @ClassId, @EnquiryFor, @EnquiryForOther,
                         @StudentName, @FatherName, @MotherName, @Gender, @dob,
                         @FatherMobile, @FatherEmail, @MotherMobile, @MotherEmail,
                         @GuardianName, @GuardianMobile, @GuardianEmail, @PrimaryContact, @ContactMobile,
                         @Address, @Area, @City, @State, @PinCode, @Country,
                         @PresentSchool, @PresentGrade, @PresentBoard, @PresentBoardOther, @PresentSchoolCity,
                         @sources, @EmployeeReference, @SourceOther,
                         @siblingCount, @Consent, 'Application', @ip, @userAgent);
                      SELECT CAST(SCOPE_IDENTITY() AS INT);",
                    new
                    {
                        enquiryNo, r.SchoolId, r.AcademicYearId, r.AcademicYearLabel, r.ClassId, r.EnquiryFor, r.EnquiryForOther,
                        r.StudentName, r.FatherName, r.MotherName, r.Gender, dob,
                        r.FatherMobile, r.FatherEmail, r.MotherMobile, r.MotherEmail,
                        r.GuardianName, r.GuardianMobile, r.GuardianEmail, r.PrimaryContact, r.ContactMobile,
                        r.Address, r.Area, r.City, r.State, r.PinCode, r.Country,
                        r.PresentSchool, r.PresentGrade, r.PresentBoard, r.PresentBoardOther, r.PresentSchoolCity,
                        sources = r.Sources != null && r.Sources.Count > 0 ? string.Join(", ", r.Sources) : null,
                        r.EmployeeReference, r.SourceOther,
                        siblingCount = siblings.Count, r.Consent, ip, userAgent,
                    }, tx);

                foreach (var s in siblings)
                    conn.Execute(
                        @"INSERT INTO admission_enquiry_siblings
                            (enquiry_id, full_name, gender, date_of_birth, current_school, grade)
                          VALUES (@id, @FullName, @Gender, @dob, @CurrentSchool, @Grade)",
                        new { id, s.Sibling.FullName, s.Sibling.Gender, dob = s.Dob, s.Sibling.CurrentSchool, s.Sibling.Grade }, tx);

                tx.Commit();
                return enquiryNo;
            }
        }

        // ── Staff ────────────────────────────────────────────────────────

        public List<EnquiryListItemDto> GetList(string tenantDbName, int schoolId, DateTime? dateFrom, DateTime? dateTo,
                                                string status, int? classId, string search)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var rows = conn.Query<EnquiryListItemDto>(
                    @"SELECT TOP 2000
                             e.enquiry_id EnquiryId, e.enquiry_no EnquiryNo, e.created_at CreatedAt,
                             e.student_name StudentName, e.primary_contact PrimaryContact,
                             CASE e.primary_contact WHEN 'Mother' THEN e.mother_name
                                                    WHEN 'Guardian' THEN e.guardian_name
                                                    ELSE e.father_name END ContactName,
                             ISNULL(e.contact_mobile, e.father_mobile) ContactMobile,
                             c.class_name ClassName, ISNULL(e.academic_year_label, ay.academic_year) AcademicYear,
                             e.enquiry_for EnquiryFor, e.sources Sources, e.status Status, e.attended_by AttendedBy,
                             e.date_of_birth DateOfBirth, ay.age_as_on AgeAsOn
                      FROM   admission_enquiries e
                      LEFT   JOIN classes c         ON c.class_id = e.class_id
                      LEFT   JOIN academic_years ay ON ay.academic_year_id = e.academic_year_id
                      WHERE  e.school_id = @schoolId
                        AND  (@dateFrom IS NULL OR e.created_at >= @dateFrom)
                        AND  (@dateTo   IS NULL OR e.created_at <  DATEADD(DAY, 1, @dateTo))
                        AND  (@status   IS NULL OR e.status = @status)
                        AND  (@classId  IS NULL OR e.class_id = @classId)
                        AND  (@search   IS NULL OR e.student_name LIKE @like OR e.father_name LIKE @like
                              OR e.mother_name LIKE @like OR e.guardian_name LIKE @like
                              OR e.contact_mobile LIKE @like OR e.father_mobile LIKE @like
                              OR e.mother_mobile LIKE @like OR e.guardian_mobile LIKE @like OR e.enquiry_no LIKE @like)
                      ORDER BY e.enquiry_id DESC",
                    new
                    {
                        schoolId, dateFrom = dateFrom?.Date, dateTo = dateTo?.Date, status, classId,
                        search, like = "%" + (search ?? "") + "%",
                    }).AsList();

                // Age as on the year's age_as_on; an enquiry for a year the school hasn't
                // created yet (or one without the date) uses 2 June of the label's start year.
                foreach (var r in rows)
                {
                    r.AgeAsOn = r.AgeAsOn ?? AcademicYearDto.DefaultAgeAsOn(r.AcademicYear);
                    r.Age     = AcademicYearDto.FormatAge(r.DateOfBirth, r.AgeAsOn);
                }
                return rows;
            }
        }

        public EnquiryDto GetById(string tenantDbName, int schoolId, int id)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var e = conn.QueryFirstOrDefault<EnquiryDto>(
                    @"SELECT e.enquiry_id EnquiryId, e.enquiry_no EnquiryNo, e.school_id SchoolId,
                             e.academic_year_id AcademicYearId, ISNULL(e.academic_year_label, ay.academic_year) AcademicYear,
                             e.class_id ClassId, c.class_name ClassName,
                             e.enquiry_for EnquiryFor, e.enquiry_for_other EnquiryForOther,
                             e.student_name StudentName, e.father_name FatherName, e.mother_name MotherName,
                             e.gender Gender, e.date_of_birth DateOfBirth,
                             e.father_mobile FatherMobile, e.father_email FatherEmail,
                             e.mother_mobile MotherMobile, e.mother_email MotherEmail,
                             e.guardian_name GuardianName, e.guardian_mobile GuardianMobile, e.guardian_email GuardianEmail,
                             e.primary_contact PrimaryContact, ISNULL(e.contact_mobile, e.father_mobile) ContactMobile,
                             e.address Address, e.area Area, e.city City, e.state State,
                             e.pin_code PinCode, e.country Country,
                             e.present_school PresentSchool, e.present_grade PresentGrade,
                             e.present_board PresentBoard, e.present_board_other PresentBoardOther,
                             e.present_school_city PresentSchoolCity,
                             e.sources Sources, e.employee_reference EmployeeReference, e.source_other SourceOther,
                             e.sibling_count SiblingCount, e.consent Consent, e.status Status,
                             e.enquiry_date EnquiryDate, e.attended_by AttendedBy, e.counselor_remarks CounselorRemarks,
                             e.registered Registered, e.registration_no RegistrationNo,
                             e.assessment_date AssessmentDate, e.assessment_attended_by AssessmentAttendedBy,
                             e.principal_remarks PrincipalRemarks, e.submitted_ip SubmittedIp,
                             e.created_at CreatedAt, e.updated_by UpdatedBy, e.updated_at UpdatedAt
                      FROM   admission_enquiries e
                      LEFT   JOIN classes c         ON c.class_id = e.class_id
                      LEFT   JOIN academic_years ay ON ay.academic_year_id = e.academic_year_id
                      WHERE  e.enquiry_id = @id AND e.school_id = @schoolId",
                    new { id, schoolId });
                if (e == null) return null;

                e.Siblings = conn.Query<EnquirySiblingRowDto>(
                    @"SELECT sibling_id SiblingId, enquiry_id EnquiryId, full_name FullName, gender Gender,
                             date_of_birth DateOfBirth, current_school CurrentSchool, grade Grade
                      FROM   admission_enquiry_siblings WHERE enquiry_id = @id ORDER BY sibling_id",
                    new { id }).AsList();
                return e;
            }
        }

        public bool UpdateOffice(string tenantDbName, int schoolId, int id, UpdateEnquiryOfficeRequest r, string updatedBy)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Execute(
                    $@"UPDATE admission_enquiries SET
                          status = @Status, enquiry_date = @EnquiryDate, attended_by = @AttendedBy,
                          counselor_remarks = @CounselorRemarks, registered = @Registered,
                          registration_no = @RegistrationNo, assessment_date = @AssessmentDate,
                          assessment_attended_by = @AssessmentAttendedBy, principal_remarks = @PrincipalRemarks,
                          updated_by = @updatedBy, updated_at = {IstNow}
                       WHERE enquiry_id = @id AND school_id = @schoolId",
                    new
                    {
                        id, schoolId, r.Status, EnquiryDate = r.EnquiryDate?.Date, r.AttendedBy,
                        r.CounselorRemarks, r.Registered, r.RegistrationNo,
                        AssessmentDate = r.AssessmentDate?.Date, r.AssessmentAttendedBy, r.PrincipalRemarks,
                        updatedBy,
                    }) > 0;
        }
    }
}
