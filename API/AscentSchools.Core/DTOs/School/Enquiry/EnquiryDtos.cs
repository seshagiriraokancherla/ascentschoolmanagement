using AscentSchools.Core.DTOs.Branding;
using System;
using System.Collections.Generic;

namespace AscentSchools.Core.DTOs.School.Enquiry
{
    // ── Public form (no login) ─────────────────────────────────────────────

    /// <summary>Everything the public enquiry page needs to render (Phase 159).</summary>
    public class PublicEnquiryFormDto
    {
        /// <summary>Null when the group has several branches and none was chosen — show <see cref="Branches"/>.</summary>
        public int?    SchoolId    { get; set; }
        public List<EnquiryBranchDto> Branches { get; set; } = new List<EnquiryBranchDto>();
        public BrandingResponse Branding { get; set; }
        public string  SchoolName  { get; set; }
        public string  Address     { get; set; }
        public string  Phone       { get; set; }
        public string  Email       { get; set; }
        public string  Website     { get; set; }
        public string  City        { get; set; }   // defaults for the address section
        public string  State       { get; set; }
        public List<EnquiryOptionDto> Classes       { get; set; } = new List<EnquiryOptionDto>();
        /// <summary>Exactly two: the current year and the next one (next is the default).</summary>
        public List<EnquiryYearOptionDto> AcademicYears { get; set; } = new List<EnquiryYearOptionDto>();
        /// <summary>Signed form ticket — must come back with the submission (timing + school binding).</summary>
        public string  Ticket          { get; set; }
        public string  TurnstileSiteKey { get; set; }
    }

    public class EnquiryBranchDto
    {
        public int    SchoolId   { get; set; }
        public string SchoolName { get; set; }
    }

    public class EnquiryOptionDto
    {
        public int    Id    { get; set; }
        public string Label { get; set; }
    }

    public class EnquiryYearOptionDto
    {
        public string Label  { get; set; }   // e.g. "2027-2028" (same format as the school's years)
        public bool   IsNext { get; set; }
    }

    public class SubmitEnquiryRequest
    {
        // Abuse control
        public string Ticket         { get; set; }
        public string TurnstileToken { get; set; }
        /// <summary>Honeypot — a hidden field real visitors never fill.</summary>
        public string Website        { get; set; }

        public int     SchoolId          { get; set; }
        public string  AcademicYearLabel { get; set; }   // one of the two offered by GET form
        public int?    ClassId           { get; set; }
        public string  EnquiryFor        { get; set; }   // New Admission | Other
        public string  EnquiryForOther   { get; set; }

        public string  StudentName  { get; set; }
        public string  Gender       { get; set; }   // Male | Female | null (prefer not to say)
        public string  DateOfBirth  { get; set; }   // yyyy-MM-dd (required)

        // Main contact (required) + optional second parent/guardian; the server files each
        // person under the columns of their relation (father_*, mother_*, guardian_*).
        public string  PrimaryContact { get; set; }   // Father | Mother | Guardian
        public string  ContactName    { get; set; }
        public string  ContactMobile  { get; set; }
        public string  ContactEmail   { get; set; }
        public string  SecondRelation { get; set; }   // Father | Mother | Guardian (≠ primary)
        public string  SecondName     { get; set; }
        public string  SecondMobile   { get; set; }
        public string  SecondEmail    { get; set; }

        // Filled by the server from the contacts above (not sent by the page).
        public string  FatherName     { get; set; }
        public string  FatherMobile   { get; set; }
        public string  FatherEmail    { get; set; }
        public string  MotherName     { get; set; }
        public string  MotherMobile   { get; set; }
        public string  MotherEmail    { get; set; }
        public string  GuardianName   { get; set; }
        public string  GuardianMobile { get; set; }
        public string  GuardianEmail  { get; set; }
        public int?    AcademicYearId { get; set; }

        public string  Address  { get; set; }
        public string  Area     { get; set; }
        public string  City     { get; set; }
        public string  State    { get; set; }
        public string  PinCode  { get; set; }
        public string  Country  { get; set; }

        public string  PresentSchool      { get; set; }
        public string  PresentGrade       { get; set; }
        public string  PresentBoard       { get; set; }
        public string  PresentBoardOther  { get; set; }
        public string  PresentSchoolCity  { get; set; }

        public List<string> Sources       { get; set; } = new List<string>();
        public string  EmployeeReference  { get; set; }
        public string  SourceOther        { get; set; }

        public List<EnquirySiblingDto> Siblings { get; set; } = new List<EnquirySiblingDto>();
        public bool    Consent { get; set; }
    }

    public class EnquirySiblingDto
    {
        public string FullName      { get; set; }
        public string Gender        { get; set; }
        public string DateOfBirth   { get; set; }   // yyyy-MM-dd
        public string CurrentSchool { get; set; }
        public string Grade         { get; set; }
    }

    public class SubmitEnquiryResultDto
    {
        public string EnquiryNo  { get; set; }
        public bool   Duplicate  { get; set; }
        public DateTime SubmittedAt { get; set; }
    }

    // ── Staff (school app) ─────────────────────────────────────────────────

    public class EnquiryListItemDto
    {
        public int       EnquiryId     { get; set; }
        public string    EnquiryNo     { get; set; }
        public DateTime  CreatedAt     { get; set; }
        public string    StudentName   { get; set; }
        public string    PrimaryContact { get; set; }
        public string    ContactName   { get; set; }
        public string    ContactMobile { get; set; }
        public string    ClassName     { get; set; }
        public string    AcademicYear  { get; set; }
        public string    EnquiryFor    { get; set; }
        public string    Sources       { get; set; }
        public string    Status        { get; set; }
        public string    AttendedBy    { get; set; }
        public DateTime? DateOfBirth   { get; set; }
        /// <summary>academic_years.age_as_on of the enquiry's year, else 2 June of the label's start year.</summary>
        public DateTime? AgeAsOn       { get; set; }
        /// <summary>Age on AgeAsOn, "4Y 3M".</summary>
        public string    Age           { get; set; }
    }

    public class EnquiryDto
    {
        public int       EnquiryId        { get; set; }
        public string    EnquiryNo        { get; set; }
        public int       SchoolId         { get; set; }
        public int?      AcademicYearId   { get; set; }
        public string    AcademicYear     { get; set; }
        public int?      ClassId          { get; set; }
        public string    ClassName        { get; set; }
        public string    EnquiryFor       { get; set; }
        public string    EnquiryForOther  { get; set; }
        public string    StudentName      { get; set; }
        public string    FatherName       { get; set; }
        public string    MotherName       { get; set; }
        public string    Gender           { get; set; }
        public DateTime? DateOfBirth      { get; set; }
        public string    FatherMobile     { get; set; }
        public string    FatherEmail      { get; set; }
        public string    MotherMobile     { get; set; }
        public string    MotherEmail      { get; set; }
        public string    GuardianName     { get; set; }
        public string    GuardianMobile   { get; set; }
        public string    GuardianEmail    { get; set; }
        public string    PrimaryContact   { get; set; }
        public string    ContactMobile    { get; set; }
        public string    Address          { get; set; }
        public string    Area             { get; set; }
        public string    City             { get; set; }
        public string    State            { get; set; }
        public string    PinCode          { get; set; }
        public string    Country          { get; set; }
        public string    PresentSchool     { get; set; }
        public string    PresentGrade      { get; set; }
        public string    PresentBoard      { get; set; }
        public string    PresentBoardOther { get; set; }
        public string    PresentSchoolCity { get; set; }
        public string    Sources           { get; set; }
        public string    EmployeeReference { get; set; }
        public string    SourceOther       { get; set; }
        public int       SiblingCount      { get; set; }
        public bool      Consent           { get; set; }
        public string    Status            { get; set; }
        public DateTime? EnquiryDate       { get; set; }
        public string    AttendedBy        { get; set; }
        public string    CounselorRemarks  { get; set; }
        public bool?     Registered        { get; set; }
        public string    RegistrationNo    { get; set; }
        public DateTime? AssessmentDate    { get; set; }
        public string    AssessmentAttendedBy { get; set; }
        public string    PrincipalRemarks  { get; set; }
        public string    SubmittedIp       { get; set; }
        public DateTime  CreatedAt         { get; set; }
        public string    UpdatedBy         { get; set; }
        public DateTime? UpdatedAt         { get; set; }
        public List<EnquirySiblingRowDto> Siblings { get; set; } = new List<EnquirySiblingRowDto>();
    }

    public class EnquirySiblingRowDto
    {
        public int       SiblingId     { get; set; }
        public int       EnquiryId     { get; set; }
        public string    FullName      { get; set; }
        public string    Gender        { get; set; }
        public DateTime? DateOfBirth   { get; set; }
        public string    CurrentSchool { get; set; }
        public string    Grade         { get; set; }
    }

    /// <summary>"Office use only" section, filled by staff.</summary>
    public class UpdateEnquiryOfficeRequest
    {
        public string    Status               { get; set; }
        public DateTime? EnquiryDate          { get; set; }
        public string    AttendedBy           { get; set; }
        public string    CounselorRemarks     { get; set; }
        public bool?     Registered           { get; set; }
        public string    RegistrationNo       { get; set; }
        public DateTime? AssessmentDate       { get; set; }
        public string    AssessmentAttendedBy { get; set; }
        public string    PrincipalRemarks     { get; set; }
    }
}
