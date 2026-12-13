using AscentSchools.Core.DTOs.School.Fee;
using Dapper;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace AscentSchools.Data.Repositories.School
{
    /// <summary>
    /// Razorpay Route — split settlement to linked accounts (Phase 156).
    /// Tables: gateway_route_accounts / _rules / _rule_classes / _settings / _transfers.
    ///
    /// Every read is guarded by <see cref="RouteTablesExist"/> so a tenant DB that hasn't run
    /// gateway_route_migration.sql behaves exactly as before (no split).
    /// </summary>
    public partial class GatewayRepository
    {
        private const string IstNow = "CAST(SYSDATETIMEOFFSET() AT TIME ZONE 'India Standard Time' AS DATETIME)";

        // Only a positive answer is cached — a DB that gets migrated later is picked up on the next call.
        private static readonly ConcurrentDictionary<string, bool> _routeTablesExist =
            new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        public bool RouteTablesExist(string tenantDbName)
        {
            if (_routeTablesExist.ContainsKey(tenantDbName)) return true;
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var ok = conn.ExecuteScalar<int>(
                    "SELECT CASE WHEN OBJECT_ID('gateway_route_transfers', 'U') IS NULL THEN 0 ELSE 1 END") == 1;
                if (ok) _routeTablesExist[tenantDbName] = true;
                return ok;
            }
        }

        // ── Settings page ─────────────────────────────────────────────────

        public RouteSettingsDto GetRouteSettings(string tenantDbName, int schoolId)
        {
            var dto = new RouteSettingsDto { Available = RouteTablesExist(tenantDbName) };
            if (!dto.Available) return dto;

            dto.Accounts     = GetRouteAccounts(tenantDbName, schoolId);
            dto.Rules        = GetRouteRules(tenantDbName, schoolId);
            dto.FeeTypeNames = GetFeeTypeNames(tenantDbName, schoolId);

            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var s = conn.QueryFirstOrDefault<RouteChargesRow>(
                    @"SELECT charges_borne_by ChargesBorneBy, deduct_account_id DeductAccountId
                      FROM gateway_route_settings WHERE school_id = @schoolId", new { schoolId });
                if (s != null)
                {
                    dto.ChargesBorneBy  = s.ChargesBorneBy ?? "Parent";
                    dto.DeductAccountId = s.DeductAccountId;
                }
            }

            var anyFeeType = dto.Rules.Any(r => r.Category == "FeeType" && string.IsNullOrWhiteSpace(r.FeeTypeName));
            if (!anyFeeType)
            {
                var covered = new HashSet<string>(
                    dto.Rules.Where(r => r.Category == "FeeType" && !string.IsNullOrWhiteSpace(r.FeeTypeName))
                             .Select(r => r.FeeTypeName.Trim()),
                    StringComparer.OrdinalIgnoreCase);
                dto.UnmappedFeeTypes = dto.FeeTypeNames.Where(n => !covered.Contains(n)).ToList();
            }
            return dto;
        }

        public List<string> GetFeeTypeNames(string tenantDbName, int schoolId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Query<string>(
                    @"SELECT DISTINCT LTRIM(RTRIM(fee_type_name))
                      FROM   fee_types
                      WHERE  school_id = @schoolId
                        AND  fee_type_name IS NOT NULL AND LTRIM(RTRIM(fee_type_name)) <> ''
                        AND  ISNULL(status, 'Active') NOT IN ('Inactive', 'Deleted', 'D', 'N')
                      ORDER BY 1", new { schoolId }).AsList();
        }

        // ── Linked accounts ───────────────────────────────────────────────

        public List<RouteAccountDto> GetRouteAccounts(string tenantDbName, int schoolId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Query<RouteAccountDto>(
                    @"SELECT a.route_account_id    RouteAccountId,
                             a.account_name        AccountName,
                             a.razorpay_account_id RazorpayAccountId,
                             a.bank_account_no     BankAccountNo,
                             a.is_active           IsActive,
                             (SELECT COUNT(1) FROM gateway_route_rules r
                               WHERE r.route_account_id = a.route_account_id) RuleCount
                      FROM   gateway_route_accounts a
                      WHERE  a.school_id = @schoolId
                      ORDER BY a.account_name", new { schoolId }).AsList();
        }

        public bool RouteAccountIdTaken(string tenantDbName, int schoolId, string razorpayAccountId, int excludeId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.ExecuteScalar<int>(
                    @"SELECT COUNT(1) FROM gateway_route_accounts
                      WHERE school_id = @schoolId AND razorpay_account_id = @razorpayAccountId
                        AND route_account_id <> @excludeId",
                    new { schoolId, razorpayAccountId, excludeId }) > 0;
        }

        public int CreateRouteAccount(string tenantDbName, int schoolId, SaveRouteAccountRequest r, string createdBy)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.ExecuteScalar<int>(
                    @"INSERT INTO gateway_route_accounts
                        (school_id, account_name, razorpay_account_id, bank_account_no, is_active, created_by)
                      VALUES (@schoolId, @AccountName, @RazorpayAccountId, @BankAccountNo, @IsActive, @createdBy);
                      SELECT CAST(SCOPE_IDENTITY() AS INT);",
                    new
                    {
                        schoolId, r.AccountName, r.RazorpayAccountId, r.BankAccountNo,
                        IsActive = r.IsActive ?? true, createdBy
                    });
        }

        public bool UpdateRouteAccount(string tenantDbName, int schoolId, int id, SaveRouteAccountRequest r)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Execute(
                    @"UPDATE gateway_route_accounts SET
                        account_name        = @AccountName,
                        razorpay_account_id = @RazorpayAccountId,
                        bank_account_no     = @BankAccountNo,
                        is_active           = @IsActive
                      WHERE route_account_id = @id AND school_id = @schoolId",
                    new { id, schoolId, r.AccountName, r.RazorpayAccountId, r.BankAccountNo, IsActive = r.IsActive ?? true }) > 0;
        }

        /// <summary>Deletes an account. Returns an error message when it is still in use, else null.</summary>
        public string DeleteRouteAccount(string tenantDbName, int schoolId, int id)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var rules = conn.ExecuteScalar<int>(
                    "SELECT COUNT(1) FROM gateway_route_rules WHERE route_account_id = @id", new { id });
                if (rules > 0)
                    return "This account is used by rules. Remove those rules first, or mark the account inactive.";

                var deduct = conn.ExecuteScalar<int>(
                    "SELECT COUNT(1) FROM gateway_route_settings WHERE deduct_account_id = @id", new { id });
                if (deduct > 0)
                    return "This account is set to absorb Razorpay charges. Change that setting first.";

                var n = conn.Execute(
                    "DELETE FROM gateway_route_accounts WHERE route_account_id = @id AND school_id = @schoolId",
                    new { id, schoolId });
                return n > 0 ? null : "Account not found.";
            }
        }

        // ── Rules ─────────────────────────────────────────────────────────

        public List<RouteRuleDto> GetRouteRules(string tenantDbName, int schoolId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                var rules = conn.Query<RouteRuleDto>(
                    @"SELECT route_rule_id RouteRuleId, category Category, fee_type_name FeeTypeName,
                             route_account_id RouteAccountId
                      FROM   gateway_route_rules
                      WHERE  school_id = @schoolId
                      ORDER BY route_rule_id", new { schoolId }).AsList();

                var classes = conn.Query<RuleClassRow>(
                    @"SELECT rc.route_rule_id RouteRuleId, rc.class_id ClassId
                      FROM   gateway_route_rule_classes rc
                      JOIN   gateway_route_rules r ON r.route_rule_id = rc.route_rule_id
                      WHERE  r.school_id = @schoolId", new { schoolId });

                var byRule = classes.GroupBy(c => c.RouteRuleId)
                                    .ToDictionary(g => g.Key, g => g.Select(x => x.ClassId).ToList());
                foreach (var r in rules)
                    r.ClassIds = byRule.TryGetValue(r.RouteRuleId, out var ids) ? ids : new List<int>();
                return rules;
            }
        }

        /// <summary>Replaces the school's full rule set atomically.</summary>
        public void SaveRouteRules(string tenantDbName, int schoolId, List<RouteRuleDto> rules)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
            {
                using (var tx = conn.BeginTransaction())
                {
                    conn.Execute(
                        @"DELETE rc FROM gateway_route_rule_classes rc
                          JOIN gateway_route_rules r ON r.route_rule_id = rc.route_rule_id
                          WHERE r.school_id = @schoolId;
                          DELETE FROM gateway_route_rules WHERE school_id = @schoolId;",
                        new { schoolId }, tx);

                    foreach (var r in rules)
                    {
                        var ruleId = conn.ExecuteScalar<int>(
                            @"INSERT INTO gateway_route_rules (school_id, category, fee_type_name, route_account_id)
                              VALUES (@schoolId, @Category, @FeeTypeName, @RouteAccountId);
                              SELECT CAST(SCOPE_IDENTITY() AS INT);",
                            new { schoolId, r.Category, r.FeeTypeName, r.RouteAccountId }, tx);

                        foreach (var classId in (r.ClassIds ?? new List<int>()).Distinct())
                            conn.Execute(
                                "INSERT INTO gateway_route_rule_classes (route_rule_id, class_id) VALUES (@ruleId, @classId)",
                                new { ruleId, classId }, tx);
                    }
                    tx.Commit();
                }
            }
        }

        public void SaveRouteCharges(string tenantDbName, int schoolId, string bearer, int? deductAccountId, string updatedBy)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                conn.Execute(
                    $@"IF EXISTS (SELECT 1 FROM gateway_route_settings WHERE school_id = @schoolId)
                          UPDATE gateway_route_settings
                             SET charges_borne_by = @bearer, deduct_account_id = @deductAccountId,
                                 updated_by = @updatedBy, updated_at = {IstNow}
                           WHERE school_id = @schoolId
                       ELSE
                          INSERT INTO gateway_route_settings (school_id, charges_borne_by, deduct_account_id, updated_by, updated_at)
                          VALUES (@schoolId, @bearer, @deductAccountId, @updatedBy, {IstNow})",
                    new { schoolId, bearer, deductAccountId, updatedBy });
        }

        // ── Order-time helpers ────────────────────────────────────────────

        public int? GetStudentClassId(string tenantDbName, int schoolId, long studentId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.QueryFirstOrDefault<int?>(
                    "SELECT class_id FROM students WHERE student_id = @studentId AND school_id = @schoolId",
                    new { studentId, schoolId });
        }

        public Dictionary<int, string> GetFeeTypeNamesByIds(string tenantDbName, IEnumerable<int> ids)
        {
            var list = ids?.Distinct().ToList() ?? new List<int>();
            if (list.Count == 0) return new Dictionary<int, string>();
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Query<FeeTypeNameRow>(
                    "SELECT fee_type_id FeeTypeId, fee_type_name FeeTypeName FROM fee_types WHERE fee_type_id IN @list",
                    new { list })
                    .ToDictionary(r => r.FeeTypeId, r => (r.FeeTypeName ?? "").Trim());
        }

        // ── Transfer audit ────────────────────────────────────────────────

        public void InsertRouteTransfer(string tenantDbName, int schoolId, int gatewayOrderId,
                                        string mode, string status, string planJson, long unassignedPaise)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                conn.Execute(
                    @"INSERT INTO gateway_route_transfers
                        (gateway_order_id, school_id, mode, status, plan_json, unassigned_paise)
                      VALUES (@gatewayOrderId, @schoolId, @mode, @status, @planJson, @unassignedPaise)",
                    new { gatewayOrderId, schoolId, mode, status, planJson, unassignedPaise });
        }

        public RouteTransferDto GetRouteTransfer(string tenantDbName, int schoolId, int gatewayOrderId)
        {
            if (!RouteTablesExist(tenantDbName)) return null;
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.QueryFirstOrDefault<RouteTransferDto>(
                    TransferSelect + " WHERE t.gateway_order_id = @gatewayOrderId AND t.school_id = @schoolId",
                    new { gatewayOrderId, schoolId });
        }

        public List<RouteTransferDto> GetRouteTransfers(string tenantDbName, int schoolId, string status)
        {
            if (!RouteTablesExist(tenantDbName)) return new List<RouteTransferDto>();
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Query<RouteTransferDto>(
                    TransferSelect.Replace("SELECT ", "SELECT TOP 100 ") +
                    @" WHERE t.school_id = @schoolId AND (@status IS NULL OR t.status = @status)
                       ORDER BY t.route_transfer_id DESC",
                    new { schoolId, status }).AsList();
        }

        /// <summary>Atomically moves an after-capture split Pending/Failed → Processing. False if someone else has it.</summary>
        public bool ClaimRouteTransfer(string tenantDbName, int gatewayOrderId)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Execute(
                    $@"UPDATE gateway_route_transfers SET status = 'Processing', updated_at = {IstNow}
                       WHERE gateway_order_id = @gatewayOrderId AND mode = 'AfterCapture'
                         AND status IN ('Pending', 'Failed')",
                    new { gatewayOrderId }) > 0;
        }

        public void FinishRouteTransfer(string tenantDbName, int gatewayOrderId, string status,
                                        long? feePaise, string responseJson, string error)
        {
            using (var conn = _db.GetTenantConnection(tenantDbName))
                conn.Execute(
                    $@"UPDATE gateway_route_transfers
                          SET status = @status, fee_paise = ISNULL(@feePaise, fee_paise),
                              response_json = @responseJson, error = @error, updated_at = {IstNow}
                       WHERE gateway_order_id = @gatewayOrderId",
                    new
                    {
                        gatewayOrderId, status, feePaise, responseJson,
                        error = error != null && error.Length > 500 ? error.Substring(0, 500) : error
                    });
        }

        /// <summary>
        /// Split Settlement Transfers report (Phase 157): every split that actually went to Razorpay
        /// (Order mode 'Sent' / after-capture 'Done') on a PAID order whose receipt is dated in range.
        /// Splits are per order; the per-account amounts live in plan_json and are expanded by the caller.
        /// </summary>
        public List<RouteTransferReportRow> GetRouteTransfersForReport(
            string tenantDbName, int schoolId, DateTime dateFrom, DateTime dateTo)
        {
            if (!RouteTablesExist(tenantDbName)) return new List<RouteTransferReportRow>();
            using (var conn = _db.GetTenantConnection(tenantDbName))
                return conn.Query<RouteTransferReportRow>(
                    @"SELECT t.gateway_order_id GatewayOrderId, t.mode Mode, t.plan_json PlanJson,
                             t.unassigned_paise UnassignedPaise, t.fee_paise FeePaise,
                             o.amount OrderAmount, o.external_order_id ExternalOrderId, o.payment_id PaymentId,
                             r.receipt_no ReceiptNo, r.payment_date PaymentDate, r.status ReceiptStatus,
                             s.student_name StudentName, s.admission_no AdmissionNo,
                             c.class_name ClassName, sec.section_name SectionName
                      FROM   gateway_route_transfers t
                      JOIN   payment_gateway_orders o ON o.gateway_order_id = t.gateway_order_id
                      JOIN   fee_receipts r           ON r.receipt_id = o.receipt_id
                      LEFT   JOIN students s          ON s.student_id = o.student_id
                      LEFT   JOIN classes c           ON c.class_id = s.class_id
                      LEFT   JOIN sections sec        ON sec.section_id = s.section_id
                      WHERE  t.school_id = @schoolId
                        AND  o.status = 'Paid'
                        AND  ((t.mode = 'Order' AND t.status = 'Sent') OR (t.mode = 'AfterCapture' AND t.status = 'Done'))
                        AND  r.payment_date >= @dateFrom AND r.payment_date < DATEADD(DAY, 1, @dateTo)
                      ORDER BY r.payment_date, r.receipt_id",
                    new { schoolId, dateFrom = dateFrom.Date, dateTo = dateTo.Date }).AsList();
        }

        private const string TransferSelect =
            @"SELECT t.route_transfer_id RouteTransferId, t.gateway_order_id GatewayOrderId,
                     o.external_order_id ExternalOrderId, t.mode Mode, t.status Status,
                     t.plan_json PlanJson, t.unassigned_paise UnassignedPaise, t.fee_paise FeePaise,
                     t.error Error, o.amount Amount, o.payment_id PaymentId,
                     s.student_name StudentName, s.admission_no AdmissionNo,
                     t.created_at CreatedAt, t.updated_at UpdatedAt
              FROM   gateway_route_transfers t
              JOIN   payment_gateway_orders o ON o.gateway_order_id = t.gateway_order_id
              LEFT   JOIN students s ON s.student_id = o.student_id";

        private class RouteChargesRow { public string ChargesBorneBy { get; set; } public int? DeductAccountId { get; set; } }
        private class RuleClassRow    { public int RouteRuleId { get; set; } public int ClassId { get; set; } }
        private class FeeTypeNameRow  { public int FeeTypeId { get; set; } public string FeeTypeName { get; set; } }
    }
}
