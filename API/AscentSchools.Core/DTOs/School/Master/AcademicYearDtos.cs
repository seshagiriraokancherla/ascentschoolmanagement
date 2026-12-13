using System;
using System.Text.RegularExpressions;

namespace AscentSchools.Core.DTOs.School.Master
{
    public class AcademicYearDto
    {
        public int    AcademicYearId            { get; set; }
        public string AcademicYear              { get; set; }
        public string StartMonth                { get; set; }
        public string EndMonth                  { get; set; }
        public string Status                    { get; set; }
        public string RegistrationFeeFrequency  { get; set; }
        public string TransportFeeFrequency     { get; set; }
        public string HostelFeeFrequency        { get; set; }
        public string BoardingType              { get; set; }
        public string NewAdmissionsEnabled      { get; set; }
        public int    SchoolId                  { get; set; }
        /// <summary>The school's current (operating) year: marked Current, else the latest Active year.</summary>
        public bool   IsCurrent                 { get; set; }
        /// <summary>Raw academic_years.is_current. Clients should use IsCurrent (it includes the fallback).</summary>
        public bool   IsCurrentFlag             { get; set; }
        /// <summary>Date a child's age is counted on for this year (admission enquiries). Usually 2 June of the start year.</summary>
        public DateTime? AgeAsOn                { get; set; }

        /// <summary>New students may be registered into this year (see IsAdmissionsOpen).</summary>
        public bool   AdmissionsOpen => IsAdmissionsOpen(NewAdmissionsEnabled);

        /// <summary>
        /// new_admissions_enabled: only an explicit "off" value closes admissions. Blank/NULL and
        /// unrecognised legacy values (migrated from SAS_AcdYear.NewAdminsStat) count as open, so
        /// existing years never become closed just because the column was never filled.
        /// </summary>
        /// <summary>
        /// Default "age as on" date for a year label: 2 June of its start year
        /// ("2027-2028" / "2027-28" → 2027-06-02). Null when the label has no 4-digit year.
        /// </summary>
        public static DateTime? DefaultAgeAsOn(string academicYearLabel)
        {
            var m = Regex.Match(academicYearLabel ?? "", @"(19|20)\d{2}");
            return m.Success ? new DateTime(int.Parse(m.Value), 6, 2) : (DateTime?)null;
        }

        /// <summary>Age on a date as "4Y 3M"; null when either date is missing or DOB is after the date.</summary>
        public static string FormatAge(DateTime? dateOfBirth, DateTime? asOn)
        {
            if (!dateOfBirth.HasValue || !asOn.HasValue) return null;
            var dob = dateOfBirth.Value.Date; var on = asOn.Value.Date;
            if (dob > on) return null;
            var months = (on.Year - dob.Year) * 12 + on.Month - dob.Month;
            if (on.Day < dob.Day) months--;
            return $"{months / 12}Y {months % 12}M";
        }

        public static bool IsAdmissionsOpen(string value)
        {
            switch ((value ?? "").Trim().ToUpperInvariant())
            {
                case "N": case "NO": case "D": case "DISABLE": case "DISABLED":
                case "0": case "FALSE": case "OFF":
                    return false;
                default:
                    return true;
            }
        }
    }

    public class SaveAcademicYearRequest
    {
        public string AcademicYear              { get; set; }
        public string StartMonth                { get; set; }
        public string EndMonth                  { get; set; }
        public string Status                    { get; set; }
        public string RegistrationFeeFrequency  { get; set; }
        public string TransportFeeFrequency     { get; set; }
        public string HostelFeeFrequency        { get; set; }
        public string BoardingType              { get; set; }
        public string NewAdmissionsEnabled      { get; set; }
        /// <summary>Null on create → 2 June of the label's start year.</summary>
        public DateTime? AgeAsOn                { get; set; }
    }
}
