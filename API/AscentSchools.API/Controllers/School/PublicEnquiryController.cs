using AscentSchools.API.Helpers;
using AscentSchools.Core.DTOs.School.Enquiry;
using AscentSchools.Core.Models;
using AscentSchools.Data.ConnectionFactory;
using AscentSchools.Data.Repositories.Control;
using AscentSchools.Data.Repositories.School;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Http;

namespace AscentSchools.API.Controllers.School
{
    /// <summary>
    /// Public admission enquiry form (Phase 159, redesigned Phase 160) — no login. The school is
    /// resolved from the X-Subdomain header exactly like GET /branding. CREATE ONLY: there is no
    /// public way to read, change or delete an enquiry; the response carries only the enquiry number.
    ///
    /// Abuse layers on POST (in order): body size cap → honeypot → signed form ticket (5 s – 2 h,
    /// bound to the school) → strict field validation → Cloudflare Turnstile → spam block list →
    /// rate limits (IP 5/h + 20/day, contact mobile 3/day, school 300/day) → 24 h duplicate check.
    /// </summary>
    [RoutePrefix("public/enquiry")]
    public class PublicEnquiryController : ApiController
    {
        private const int MaxBodyBytes = 20 * 1024;
        private const int IpPerHour    = 5;
        private const int IpPerDay     = 20;
        private const int MobilePerDay = 3;
        private const int SchoolPerDay = 300;

        private static readonly string[] Relations = { "Father", "Mother", "Guardian" };
        private static readonly string[] Boards    = { "CBSE", "ICSE", "State Board", "IB", "Cambridge", "Other" };
        private static readonly string[] Sources   =
        {
            "Existing parent referral", "Pre-school referral", "Website", "Google or social media",
            "Newspaper", "Hoarding or banner", "School bus", "Exhibition or seminar",
            "Corporate tie-up", "Staff referral", "Other",
        };
        private static readonly string[] ReferralSources = { "Existing parent referral", "Pre-school referral", "Staff referral" };

        private static readonly Regex MobileRx = new Regex(@"^[6-9]\d{9}$");
        private static readonly Regex EmailRx  = new Regex(@"^[^@\s]{1,64}@[^@\s]+\.[A-Za-z]{2,}$");
        private static readonly Regex PinRx    = new Regex(@"^\d{6}$");
        private static readonly Regex LinkRx   = new Regex(@"https?://|www\.|<|>|\[url", RegexOptions.IgnoreCase);
        private static readonly Regex YearRx   = new Regex(@"^(\d{4})(\s*[-–]\s*)(\d{2}|\d{4})$");

        private readonly SchoolGroupRepository    _groups;
        private readonly SchoolRepository         _schools;
        private readonly SchoolBrandingRepository _branding;
        private readonly SchoolSettingsRepository _settings;
        private readonly EnquiryRepository        _repo;

        public PublicEnquiryController()
        {
            var db    = new TenantConnectionFactory();
            _groups   = new SchoolGroupRepository(db);
            _schools  = new SchoolRepository(db);
            _branding = new SchoolBrandingRepository(db);
            _settings = new SchoolSettingsRepository(db);
            _repo     = new EnquiryRepository(db);
        }

        // GET public/enquiry/form?schoolId=   (X-Subdomain header)
        [HttpGet, Route("form"), AllowAnonymous]
        public HttpResponseMessage GetForm([FromUri] int? schoolId = null)
        {
            var tenant = ResolveTenant(out var subdomain);
            if (tenant == null) return Fail(HttpStatusCode.NotFound, "School not found.");
            if (!EnquiryGuard.IsConfigured || !_repo.TablesExist(tenant.DbName))
                return Fail(HttpStatusCode.ServiceUnavailable, "Online admission enquiry is not available for this school yet.");

            var branches = _schools.GetByGroupId(tenant.GroupId)
                .Where(s => string.IsNullOrEmpty(s.Status) || s.Status == "Active")
                .Select(s => new EnquiryBranchDto { SchoolId = s.SchoolId, SchoolName = s.SchoolName })
                .ToList();

            var dto = new PublicEnquiryFormDto { Branches = branches };
            int? chosen = schoolId;
            if (chosen == null && branches.Count == 1) chosen = branches[0].SchoolId;
            if (chosen != null && branches.All(b => b.SchoolId != chosen))
                return Fail(HttpStatusCode.NotFound, "School not found.");

            dto.Branding = _branding.GetBySubdomain(subdomain, chosen);
            if (chosen == null) return Ok(dto);   // several branches — the page shows a picker

            var sid = chosen.Value;
            var p = _settings.GetProfile(sid);
            dto.SchoolId   = sid;
            dto.SchoolName = p?.SchoolName;
            dto.Address    = JoinDistinct(p?.Address, p?.City, p?.District, p?.State, p?.PinCode);
            dto.Phone      = !string.IsNullOrWhiteSpace(p?.Mobile) ? p.Mobile : p?.Landline;
            dto.Email      = p?.Email;
            dto.Website    = p?.Website;
            dto.City       = p?.City?.Trim();
            dto.State      = p?.State?.Trim();
            dto.Classes    = _repo.GetClasses(tenant.DbName, sid);
            dto.AcademicYears = YearOptions(tenant.DbName, sid)
                .Select((l, i) => new EnquiryYearOptionDto { Label = l, IsNext = i == 1 }).ToList();
            dto.Ticket           = EnquiryGuard.CreateTicket(tenant.GroupId, sid);
            dto.TurnstileSiteKey = EnquiryGuard.SiteKey;
            return Ok(dto);
        }

        // POST public/enquiry   (X-Subdomain header)
        [HttpPost, Route(""), AllowAnonymous]
        public async Task<HttpResponseMessage> Submit([FromBody] SubmitEnquiryRequest r)
        {
            var len = Request.Content?.Headers?.ContentLength;
            if (len.HasValue && len.Value > MaxBodyBytes)
                return Fail(HttpStatusCode.RequestEntityTooLarge, "The form is too large.");
            if (r == null) return Fail(HttpStatusCode.BadRequest, "Please fill in the form.");

            var tenant = ResolveTenant(out _);
            if (tenant == null) return Fail(HttpStatusCode.NotFound, "School not found.");
            if (!EnquiryGuard.IsConfigured || !_repo.TablesExist(tenant.DbName))
                return Fail(HttpStatusCode.ServiceUnavailable, "Online admission enquiry is not available for this school yet.");

            // Honeypot: a real visitor never sees this field. Pretend success, store nothing.
            if (!string.IsNullOrEmpty(r.Website))
                return Ok(new SubmitEnquiryResultDto { EnquiryNo = null, SubmittedAt = TimeHelper.IstNow() });

            if (!_schools.GetByGroupId(tenant.GroupId).Any(s => s.SchoolId == r.SchoolId))
                return Fail(HttpStatusCode.BadRequest, "Please choose the school branch.");

            var ticketError = EnquiryGuard.ValidateTicket(r.Ticket, tenant.GroupId, r.SchoolId);
            if (ticketError != null)
            {
                Trace.TraceWarning($"Enquiry rejected ({tenant.DbName}): ticket {ticketError}");
                return Fail(HttpStatusCode.BadRequest, ticketError == "too fast"
                    ? "Please take a moment to check the form and submit again."
                    : "This form has expired. Please reload the page and fill it again.");
            }

            var error = Normalize(r, out var dob, out var siblings);
            if (error == null && !_repo.ClassBelongsToSchool(tenant.DbName, r.SchoolId, r.ClassId.Value))
                error = "Please choose the grade.";
            if (error == null)
            {
                var offered = YearOptions(tenant.DbName, r.SchoolId);
                var label   = offered.FirstOrDefault(l => string.Equals(l, r.AcademicYearLabel, StringComparison.OrdinalIgnoreCase));
                if (label == null) error = "Please choose the academic year.";
                else
                {
                    r.AcademicYearLabel = label;
                    r.AcademicYearId    = _repo.FindYearIdByLabel(tenant.DbName, r.SchoolId, label);
                }
            }
            if (error != null) return Fail(HttpStatusCode.BadRequest, error);

            var ip = EnquiryGuard.ClientIp();
            var captchaError = await EnquiryGuard.VerifyTurnstileAsync(r.TurnstileToken, ip);
            if (captchaError != null)
            {
                Trace.TraceWarning($"Enquiry rejected ({tenant.DbName}, {ip}): {captchaError}");
                return Fail(HttpStatusCode.BadRequest, "The security check failed. Please complete it again and resubmit.");
            }

            var now = TimeHelper.IstNow();
            if (_repo.IsBlocked(tenant.DbName, ip, r.ContactMobile, now.AddDays(-180)))
                return Fail((HttpStatusCode)429, "We could not accept this enquiry. Please contact the school office.");

            if (ip != null && (_repo.CountByIpSince(tenant.DbName, ip, now.AddHours(-1)) >= IpPerHour
                            || _repo.CountByIpSince(tenant.DbName, ip, now.AddDays(-1)) >= IpPerDay))
                return Fail((HttpStatusCode)429, "Too many enquiries from this network. Please try again later.");

            var existing = _repo.FindRecentDuplicate(tenant.DbName, r.SchoolId, r.ContactMobile, r.StudentName, now.AddDays(-1));
            if (existing != null)
                return Ok(new SubmitEnquiryResultDto { EnquiryNo = existing, Duplicate = true, SubmittedAt = now });

            if (_repo.CountByMobileSince(tenant.DbName, r.SchoolId, r.ContactMobile, now.AddDays(-1)) >= MobilePerDay)
                return Fail((HttpStatusCode)429, "Too many enquiries for this mobile number today. Please contact the school office.");
            if (_repo.CountBySchoolSince(tenant.DbName, r.SchoolId, now.Date) >= SchoolPerDay)
                return Fail((HttpStatusCode)429, "We are receiving a high number of enquiries. Please try again tomorrow.");

            var no = _repo.Create(tenant.DbName, r, dob, siblings, ip, EnquiryGuard.UserAgent(), now.Year);
            return Ok(new SubmitEnquiryResultDto { EnquiryNo = no, SubmittedAt = now });
        }

        // ── Academic years: the current one and the next ─────────────────

        /// <summary>
        /// [current, next]. Current = the school's latest Active year; next is computed from its label
        /// in the same format ("2026-2027" → "2027-2028", "2026-27" → "2027-28"). Without a usable
        /// label, the Indian academic year (June start) from today's IST date is used.
        /// </summary>
        private List<string> YearOptions(string dbName, int schoolId)
        {
            var current = _repo.GetCurrentYearLabel(dbName, schoolId);
            var m = current == null ? null : YearRx.Match(current);
            if (m == null || !m.Success)
            {
                var today = TimeHelper.IstToday();
                var start = today.Month >= 6 ? today.Year : today.Year - 1;
                return new List<string> { $"{start}-{start + 1}", $"{start + 1}-{start + 2}" };
            }
            var s = int.Parse(m.Groups[1].Value);
            var endDigits = m.Groups[3].Value.Length;
            var next = $"{s + 1}{m.Groups[2].Value}{(endDigits == 2 ? ((s + 2) % 100).ToString("D2") : (s + 2).ToString())}";
            return new List<string> { current, next };
        }

        // ── Validation / normalisation ───────────────────────────────────

        /// <summary>Trims every field, checks required fields, formats, lengths and allowed values,
        /// and files the contacts under father_* / mother_* / guardian_* by relation.</summary>
        private static string Normalize(SubmitEnquiryRequest r, out DateTime? dob,
                                        out List<(EnquirySiblingDto, DateTime?)> siblings)
        {
            dob = null;
            siblings = new List<(EnquirySiblingDto, DateTime?)>();
            var texts   = new List<string>();
            var tooLong = false;
            string T(string v, int max)
            {
                v = v?.Trim();
                if (string.IsNullOrEmpty(v)) return null;
                texts.Add(v);
                if (v.Length > max) tooLong = true;
                return v;
            }

            r.StudentName       = T(r.StudentName, 100);
            r.ContactName       = T(r.ContactName, 100);
            r.ContactEmail      = T(r.ContactEmail, 100);
            r.SecondName        = T(r.SecondName, 100);
            r.SecondEmail       = T(r.SecondEmail, 100);
            r.ContactMobile     = Digits(r.ContactMobile);
            r.SecondMobile      = Digits(r.SecondMobile);
            r.EnquiryForOther   = T(r.EnquiryForOther, 200);
            r.Address           = T(r.Address, 300);
            r.Area              = T(r.Area, 100);
            r.City              = T(r.City, 60);
            r.State             = T(r.State, 60);
            r.PinCode           = r.PinCode?.Trim();
            r.Country           = "India";
            r.PresentSchool     = T(r.PresentSchool, 150);
            r.PresentGrade      = T(r.PresentGrade, 60);
            r.PresentBoardOther = T(r.PresentBoardOther, 50);
            r.PresentSchoolCity = null;
            r.EmployeeReference = T(r.EmployeeReference, 100);
            r.SourceOther       = T(r.SourceOther, 200);

            if (tooLong) return "One of the answers is too long.";
            if (texts.Any(t => LinkRx.IsMatch(t)))
                return "Please don't include links or HTML in the form.";

            // Student
            if (r.StudentName == null) return "Please enter the student's full name.";
            if (string.IsNullOrWhiteSpace(r.DateOfBirth)) return "Please enter the date of birth.";
            if (!ParseDate(r.DateOfBirth, out dob) || dob == null) return "Please enter a valid date of birth.";
            r.Gender = string.IsNullOrWhiteSpace(r.Gender) ? null : r.Gender.Trim();
            if (r.Gender != null && r.Gender != "Male" && r.Gender != "Female") return "Please choose a valid gender.";
            r.EnquiryFor = string.IsNullOrWhiteSpace(r.EnquiryFor) ? "New Admission" : r.EnquiryFor.Trim();
            if (r.EnquiryFor != "New Admission" && r.EnquiryFor != "Other") return "Please choose what the enquiry is about.";
            if (r.EnquiryFor == "New Admission") r.EnquiryForOther = null;
            if (string.IsNullOrWhiteSpace(r.AcademicYearLabel)) return "Please choose the academic year.";
            r.AcademicYearLabel = r.AcademicYearLabel.Trim();
            if (!r.ClassId.HasValue || r.ClassId <= 0) return "Please choose the grade.";

            // Contacts
            r.PrimaryContact = r.PrimaryContact?.Trim();
            if (!Relations.Contains(r.PrimaryContact)) return "Please choose who the main contact is.";
            if (r.ContactName == null) return "Please enter the contact's full name.";
            if (r.ContactMobile == null || !MobileRx.IsMatch(r.ContactMobile)) return "Please enter a valid 10-digit mobile number.";
            if (r.ContactEmail != null && !EmailRx.IsMatch(r.ContactEmail)) return "Please enter a valid email.";

            var hasSecond = r.SecondName != null || r.SecondMobile != null || r.SecondEmail != null;
            if (hasSecond)
            {
                r.SecondRelation = r.SecondRelation?.Trim();
                if (!Relations.Contains(r.SecondRelation) || r.SecondRelation == r.PrimaryContact)
                    return "Please choose the second contact's relation.";
                if (r.SecondName == null) return "Please enter the second contact's name, or clear their details.";
                if (r.SecondMobile != null && !MobileRx.IsMatch(r.SecondMobile)) return "Please enter a valid 10-digit mobile number for the second contact.";
                if (r.SecondEmail != null && !EmailRx.IsMatch(r.SecondEmail)) return "Please enter a valid email for the second contact.";
            }
            r.FatherName = r.FatherMobile = r.FatherEmail = null;
            r.MotherName = r.MotherMobile = r.MotherEmail = null;
            r.GuardianName = r.GuardianMobile = r.GuardianEmail = null;
            File(r, r.PrimaryContact, r.ContactName, r.ContactMobile, r.ContactEmail);
            if (hasSecond) File(r, r.SecondRelation, r.SecondName, r.SecondMobile, r.SecondEmail);

            // Address / current school
            if (string.IsNullOrEmpty(r.PinCode)) r.PinCode = null;
            else if (!PinRx.IsMatch(r.PinCode)) return "Please enter a valid 6-digit PIN code.";
            r.PresentBoard = string.IsNullOrWhiteSpace(r.PresentBoard) ? null : r.PresentBoard.Trim();
            if (r.PresentBoard != null && !Boards.Contains(r.PresentBoard)) return "Please choose a valid board.";
            if (r.PresentBoard != "Other") r.PresentBoardOther = null;

            // How did you hear
            r.Sources = (r.Sources ?? new List<string>()).Where(s => !string.IsNullOrWhiteSpace(s))
                        .Select(s => s.Trim()).Distinct().ToList();
            if (r.Sources.Count > Sources.Length || r.Sources.Any(s => !Sources.Contains(s)))
                return "Please choose how you heard about us from the list.";
            if (!r.Sources.Any(s => ReferralSources.Contains(s))) r.EmployeeReference = null;
            if (!r.Sources.Contains("Other")) r.SourceOther = null;
            if (!r.Consent) return "Please agree to be contacted by the school.";

            // Siblings already studying here: name + grade
            var list = (r.Siblings ?? new List<EnquirySiblingDto>())
                       .Where(s => s != null && !string.IsNullOrWhiteSpace(s.FullName)).ToList();
            if (list.Count > 3) return "Please enter at most 3 siblings.";
            foreach (var s in list)
            {
                s.FullName      = s.FullName.Trim();
                s.Grade         = s.Grade?.Trim();
                s.Gender        = null;
                s.CurrentSchool = null;
                if (s.FullName.Length > 100 || (s.Grade?.Length ?? 0) > 60) return "One of the sibling answers is too long.";
                if (LinkRx.IsMatch(s.FullName + " " + s.Grade)) return "Please don't include links or HTML in the form.";
                siblings.Add((s, null));
            }
            return null;
        }

        private static void File(SubmitEnquiryRequest r, string relation, string name, string mobile, string email)
        {
            switch (relation)
            {
                case "Father": r.FatherName = name;   r.FatherMobile = mobile;   r.FatherEmail = email;   break;
                case "Mother": r.MotherName = name;   r.MotherMobile = mobile;   r.MotherEmail = email;   break;
                default:       r.GuardianName = name; r.GuardianMobile = mobile; r.GuardianEmail = email; break;
            }
        }

        private static string Digits(string v)
        {
            if (string.IsNullOrWhiteSpace(v)) return null;
            var d = new string(v.Where(char.IsDigit).ToArray());
            if (d.Length == 12 && d.StartsWith("91")) d = d.Substring(2);
            if (d.Length == 11 && d.StartsWith("0"))  d = d.Substring(1);
            return d.Length == 0 ? null : d;
        }

        /// <summary>Blank → null (ok). yyyy-MM-dd between 1990 and today.</summary>
        private static bool ParseDate(string v, out DateTime? d)
        {
            d = null;
            if (string.IsNullOrWhiteSpace(v)) return true;
            if (!DateTime.TryParseExact(v.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var x))
                return false;
            if (x.Year < 1990 || x > TimeHelper.IstToday()) return false;
            d = x;
            return true;
        }

        /// <summary>"Hyderabad", "Hyderabad", "Telangana" → "Hyderabad, Telangana" (no repeated parts).</summary>
        private static string JoinDistinct(params string[] parts)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var keep = new List<string>();
            foreach (var raw in parts)
            {
                var p = raw?.Trim().TrimEnd(',');
                if (string.IsNullOrWhiteSpace(p)) continue;
                // skip a part already contained in an earlier one (address line ending with the city)
                if (keep.Any(k => k.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                if (seen.Add(p)) keep.Add(p);
            }
            return string.Join(", ", keep);
        }

        // ── helpers ──────────────────────────────────────────────────────

        private TenantInfo ResolveTenant(out string subdomain)
        {
            subdomain = Request.Headers.TryGetValues("X-Subdomain", out var vals) ? vals.FirstOrDefault() : null;
            if (string.IsNullOrWhiteSpace(subdomain)) return null;
            var t = _groups.GetTenantBySubdomain(subdomain.Trim());
            return t == null || string.IsNullOrWhiteSpace(t.DbName) ? null : t;
        }

        private HttpResponseMessage Ok<T>(T data) =>
            Request.CreateResponse(HttpStatusCode.OK, ApiResponse<T>.Ok(data));

        private HttpResponseMessage Fail(HttpStatusCode code, string message) =>
            Request.CreateResponse(code, ApiResponse.Fail(message));
    }
}
