using System;
using AscentSyncTool.Models;

namespace AscentSyncTool.Mappers
{
    public static class Mappers
    {
        // Mobile number fields in legacy may hold multiple numbers ("99../98..,..").
        // Take the first token, capped at 10 digits.
        private static string FirstMobile(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var first = raw.Split(new[] { '/', ',' }, StringSplitOptions.RemoveEmptyEntries)[0].Trim();
            return first.Length > 10 ? first.Substring(0, 10) : first;
        }

        private static string Trim(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        // ── Export Receipts: legacy → bulk receipt row ────────────────────────
        public static BulkReceiptRow ToBulkReceipt(LegacyFeeReceipt r)
        {
            return new BulkReceiptRow
            {
                LegacyReceiptNo = Trim(r.FeeReciptID),
                AdmissionNo     = Trim(r.StuAdmnNo),
                AcademicYear    = Trim(r.AcdYear),
                FeeCategory     = "School",
                FeeTypeName     = Trim(r.FeeTyp),
                TermName        = Trim(r.PaymentTyp),
                PaidAmount      = (r.FeeAmt ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture),
                PaymentDate     = r.FeeDat?.ToString("yyyy-MM-dd"),
                PaymentMode     = Trim(r.PymntTyp),
                StudentUniqueId = Trim(r.RefNo),   // legacy RefNo holds SAS_StudentMaster.StuUnqID → student_unique_id
                ChequeNo        = null,            // RefNo is the unique id, not a cheque no
                Remarks         = Trim(r.RemarksDet),
                Status          = Trim(r.FeeReceiptStat),
                CancelReason    = Trim(r.DeletResn),
            };
        }

        // ── Export Students: legacy → bulk student row ────────────────────────
        public static StudentBulkRow ToBulkStudent(LegacyStudent s)
        {
            return new StudentBulkRow
            {
                StudentUniqueId = s.StuUnqID.HasValue ? (int?)(int)s.StuUnqID.Value : null,
                AdmissionNo  = Trim(s.StuAmnNo),
                StudentName  = Trim(s.StuName),
                Gender       = Trim(s.StuGender),
                DateOfBirth  = s.StuDOB?.ToString("dd/MM/yyyy"),
                AcademicYear = Trim(s.StuAcdYear),
                ClassName    = Trim(s.StuClassNam),
                SectionName  = Trim(s.StuSect),
                RollNo       = Trim(s.StuClassRolNo),
                FeeCategory  = null,                       // legacy student has no fee category
                FatherName   = Trim(s.StuFatherName),
                MotherName   = Trim(s.StuMotherName),
                FatherMobile = FirstMobile(s.StuMobile1),
                MotherMobile = FirstMobile(s.StuMobile2),
                AadharNo     = Trim(s.StuAdarNo),
                Caste        = Trim(s.StuCaste),
                CasteCode    = Trim(s.StuCasteCode),
                Religion     = Trim(s.StuReligion),
                JoiningClass = Trim(s.StuStartClass),
                MotherTongue = Trim(s.MothrLang),
                Status       = MapStudentStatus(s.StuStatus),

                // Extended fields (fee_category_id defaulted to 'General' server-side for sync)
                JoinType             = Trim(s.StuJoinTyp),
                FatherOccupation     = Trim(s.StuFatherOccup),
                FatherEmploymentType = Trim(s.StuFatherEmpTyp),
                MotherOccupation     = Trim(s.StuMotherOccup),
                DateOfJoining        = s.StuDOJ?.ToString("dd/MM/yyyy"),
                Nationality          = Trim(s.StuNationlity),
                DoorNo               = Trim(s.StuDoorNo),
                AddressArea          = Trim(s.StuAddrArea),
                AddressCity          = Trim(s.StuAddrCity),
                AddressState         = Trim(s.StuAddrState),
                PermanentAddress     = Trim(s.StuAddrPerminent),
                Email                = Trim(s.StuMailID),
                AnnualIncome         = s.StuAnnualIncome,
                FamilyChildrenCount  = int.TryParse(s.StuFamilyChildres?.Trim(), out var fcc) ? (int?)fcc : null,
                DobProofSubmitted    = Trim(s.StuDOBStat),
                CasteCertSubmitted   = Trim(s.StuCasteStat),
                TransportType        = MapTransportType(s.StuTransportTyp),
                AdmissionDate        = s.AdminDate?.ToString("dd/MM/yyyy"),
                StudentType          = Trim(s.StudentType),
                BloodGroup           = Trim(s.BloodGrp),
                JoinTerm             = Trim(s.JoinTerm),
                FirstLanguage        = Trim(s.StuFirstLang),
                ThirdLanguage        = Trim(s.StuThirdLang),
                UdiseNo              = Trim(s.StuUdiseNo),
                RouteName            = Trim(s.RouteName),
                BusName              = Trim(s.BusName),
            };
        }

        // ── Update Date of Births: legacy → dob-update row ────────────────────
        // Legacy concession key → API row. RecommandByNam values are Concession /
        // Not Applicable / StaffChild; the new app spells the last one "Staff Child".
        public static LegacyConcessionRow ToConcessionRow(LegacyConcession c, int rowNumber)
        {
            var type = (c.ConcessionType ?? "").Trim();
            if (string.Equals(type, "StaffChild", StringComparison.OrdinalIgnoreCase)) type = "Staff Child";
            return new LegacyConcessionRow
            {
                RowNumber      = rowNumber,
                AdmissionNo    = c.AdmissionNo,
                AcademicYear   = c.AcademicYear,
                FeeTypeName    = c.FeeTypeName,
                RouteNames     = c.RouteNames,
                TermName       = c.TermName,
                Amount         = c.Amount,
                ConcessionType = type.Length == 0 ? "Concession" : type,
                LegacyNo       = c.LegacyNo,
                Remarks        = c.Remarks,
            };
        }

        // Native DateTime, not a formatted string — Dapper reads StuDOB with
        // Kind=Unspecified and Newtonsoft round-trips it with no zone marker, so the
        // calendar date can't shift in transit (unlike a browser's toISOString()).
        public static DobUpdateRow ToDobUpdateRow(LegacyStudent s, string academicYear)
        {
            return new DobUpdateRow
            {
                StudentUniqueId = s.StuUnqID.HasValue ? (int?)(int)s.StuUnqID.Value : null,
                AdmissionNo     = Trim(s.StuAmnNo),
                AcademicYear    = academicYear,
                DateOfBirth     = s.StuDOB,
            };
        }

        private static string MapStudentStatus(string legacy)
        {
            switch (legacy?.Trim())
            {
                case "A": return "Active";
                case "D": return "Inactive";
                default:  return string.IsNullOrWhiteSpace(legacy) ? "Active" : legacy.Trim();
            }
        }

        // Legacy stores a plain "uses transport?" flag ("Yes"/"Y"); the new app's Transport
        // Type dropdown only recognizes Bus/Walking/Van/Other, so a bare "Yes" would land
        // unmatched (field shows blank on the student form). Map the affirmative flag to
        // "Bus" (transport school-wide is bus-based); anything else passes through as-is.
        private static string MapTransportType(string legacy)
        {
            var t = Trim(legacy);
            if (t == null) return null;
            return (t.Equals("Yes", StringComparison.OrdinalIgnoreCase) || t.Equals("Y", StringComparison.OrdinalIgnoreCase))
                ? "Bus"
                : t;
        }

        // Legacy fee type name used for every bus fee row (SAS_FeeTypes.FeeTyp).
        public const string BusFeeTypeName = "Bus Fee";

        // ── Download Receipts: API receipt detail + item → legacy row ─────────
        public static LegacyFeeReceipt ToLegacyReceipt(ReceiptDetail d, ReceiptItem item)
        {
            // Fee type label: transport items are written as the legacy "Bus Fee" fee type
            // (the route goes into FeeMasterID as its legacy RouteID, resolved on insert);
            // hostel items use the hostel name; everything else the fee type name.
            var isBus  = string.IsNullOrWhiteSpace(item.FeeTypeName) && !string.IsNullOrWhiteSpace(item.RouteName);
            var feeTyp = !string.IsNullOrWhiteSpace(item.FeeTypeName) ? item.FeeTypeName
                       : isBus                                        ? BusFeeTypeName
                       : !string.IsNullOrWhiteSpace(item.HostelName)  ? item.HostelName
                       : null;

            return new LegacyFeeReceipt
            {
                FeeReciptID    = d.ReceiptNo,
                FeeDat         = d.PaymentDate,
                StuAdmnNo      = d.AdmissionNo,
                AcdYear        = d.AcademicYear,
                ClassNam       = d.ClassName,
                FeeTyp         = feeTyp,
                RouteName      = isBus ? item.RouteName.Trim() : null,
                PaymentTyp     = item.TermName,
                FeeAmt         = item.NetAmount,
                PymntTyp       = d.PaymentModeName,
                RefNo          = d.StudentUniqueId?.ToString(),  // legacy RefNo = student_unique_id
                RemarksDet     = d.Remarks,
                FeeReceiptStat = string.Equals(d.Status, "Cancelled", StringComparison.OrdinalIgnoreCase) ? "D" : "A",
            };
        }
    }
}
