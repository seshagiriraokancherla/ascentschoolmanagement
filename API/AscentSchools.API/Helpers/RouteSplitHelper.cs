using AscentSchools.Core.DTOs.School.Fee;
using AscentSchools.Core.DTOs.School.Reports;
using AscentSchools.Data.Repositories.School;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AscentSchools.API.Helpers
{
    /// <summary>The split worked out for one order (stored as gateway_route_transfers.plan_json).</summary>
    public class RouteSplitPlan
    {
        public string Mode            { get; set; }   // Order | AfterCapture
        public long   UnassignedPaise { get; set; }   // lines with no rule — stays in the school's main account
        public int?   DeductAccountId { get; set; }   // AfterCapture: account whose share absorbs Razorpay charges
        public List<RoutePlanAccount> Accounts { get; set; } = new List<RoutePlanAccount>();
    }

    public class RoutePlanAccount
    {
        public int          RouteAccountId    { get; set; }
        public string       RazorpayAccountId { get; set; }
        public string       Name              { get; set; }
        public long         AmountPaise       { get; set; }
        public List<string> Lines             { get; set; } = new List<string>();
    }

    /// <summary>
    /// Razorpay Route — split settlement to linked accounts (Phase 156).
    ///
    /// A school with no active linked accounts (or not on Razorpay, or whose tenant DB hasn't run
    /// gateway_route_migration.sql) gets NO plan, and its orders are created exactly as before.
    ///
    /// Charges borne by:
    ///   Parent → transfers go inside the Razorpay order (full amounts) and settle on capture.
    ///   School → transfers are created after capture, from the payment, using Razorpay's actual
    ///            fee (only known after capture), deducted from the chosen account's share.
    /// </summary>
    public static class RouteSplitHelper
    {
        public const string ModeOrder        = "Order";
        public const string ModeAfterCapture = "AfterCapture";

        /// <summary>Works out the split for an order, or null when the school has none.</summary>
        public static RouteSplitPlan PlanForOrder(
            GatewayRepository repo, string dbName, int schoolId, long studentId,
            List<CollectFeeItem> items, GatewayCredentials creds)
        {
            if (creds == null || !string.Equals(creds.GatewayName, "Razorpay", StringComparison.OrdinalIgnoreCase))
                return null;
            if (items == null || items.Count == 0 || !repo.RouteTablesExist(dbName))
                return null;

            var settings = repo.GetRouteSettings(dbName, schoolId);
            var accounts = settings.Accounts.Where(a => a.IsActive).ToDictionary(a => a.RouteAccountId);
            if (accounts.Count == 0) return null;

            var rules = settings.Rules.Where(r => accounts.ContainsKey(r.RouteAccountId)).ToList();
            if (rules.Count == 0) return null;

            var classId   = repo.GetStudentClassId(dbName, schoolId, studentId);
            var feeNames  = repo.GetFeeTypeNamesByIds(dbName,
                                items.Where(i => i.FeeTypeId.HasValue).Select(i => i.FeeTypeId.Value));
            var schoolPay = string.Equals(settings.ChargesBorneBy, "School", StringComparison.OrdinalIgnoreCase);

            var plan   = new RouteSplitPlan
            {
                Mode            = schoolPay ? ModeAfterCapture : ModeOrder,
                DeductAccountId = schoolPay ? settings.DeductAccountId : null,
            };
            var byAcct = new Dictionary<int, RoutePlanAccount>();

            foreach (var item in items)
            {
                var paise = ToPaise(Math.Max(0, item.Amount - item.ConcessionAmount));
                if (paise <= 0) continue;

                string category, feeName = null;
                if (item.BusRouteId.HasValue && item.BusRouteId > 0)  category = "Transport";
                else if (item.HostelId.HasValue && item.HostelId > 0) category = "Hostel";
                else
                {
                    category = "FeeType";
                    if (item.FeeTypeId.HasValue) feeNames.TryGetValue(item.FeeTypeId.Value, out feeName);
                }

                var rule = MatchRule(rules, category, feeName, classId);
                var label = category == "FeeType" ? (feeName ?? "Fee") : category;
                if (rule == null)
                {
                    plan.UnassignedPaise += paise;
                    continue;
                }

                if (!byAcct.TryGetValue(rule.RouteAccountId, out var pa))
                {
                    var a = accounts[rule.RouteAccountId];
                    pa = new RoutePlanAccount
                    {
                        RouteAccountId    = a.RouteAccountId,
                        RazorpayAccountId = a.RazorpayAccountId,
                        Name              = a.AccountName,
                    };
                    byAcct[rule.RouteAccountId] = pa;
                    plan.Accounts.Add(pa);
                }
                pa.AmountPaise += paise;
                pa.Lines.Add($"{label} {paise / 100m:0.00}");
            }

            return plan.Accounts.Count == 0 ? null : plan;
        }

        /// <summary>
        /// Most specific matching rule wins: fee type + class, then fee type, then class, then
        /// category-wide. Ties → the earliest rule. Null when nothing matches.
        /// </summary>
        private static RouteRuleDto MatchRule(List<RouteRuleDto> rules, string category, string feeName, int? classId)
        {
            RouteRuleDto best = null;
            var bestScore = -1;
            foreach (var r in rules)
            {
                if (!string.Equals(r.Category, category, StringComparison.OrdinalIgnoreCase)) continue;

                var hasName = category == "FeeType" && !string.IsNullOrWhiteSpace(r.FeeTypeName);
                if (hasName && !string.Equals(r.FeeTypeName.Trim(), (feeName ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
                    continue;

                var hasClasses = r.ClassIds != null && r.ClassIds.Count > 0;
                if (hasClasses && (!classId.HasValue || !r.ClassIds.Contains(classId.Value)))
                    continue;

                var score = (hasName ? 2 : 0) + (hasClasses ? 1 : 0);
                if (score > bestScore || (score == bestScore && r.RouteRuleId < best.RouteRuleId))
                {
                    best = r;
                    bestScore = score;
                }
            }
            return best;
        }

        /// <summary>Transfers to embed in the Razorpay order (Parent-pays mode only).</summary>
        public static List<GatewayTransfer> OrderTransfers(RouteSplitPlan plan, int schoolId, long studentId)
        {
            if (plan == null || plan.Mode != ModeOrder) return null;
            return plan.Accounts.Select(a => ToTransfer(a, a.AmountPaise, schoolId, studentId)).ToList();
        }

        /// <summary>Records the split against the gateway order (audit; drives after-capture transfers).</summary>
        public static void Record(GatewayRepository repo, string dbName, int schoolId, int gatewayOrderId, RouteSplitPlan plan)
        {
            if (plan == null) return;
            repo.InsertRouteTransfer(dbName, schoolId, gatewayOrderId, plan.Mode,
                plan.Mode == ModeOrder ? "Sent" : "Pending",
                JsonConvert.SerializeObject(plan), plan.UnassignedPaise);
        }

        /// <summary>
        /// School-pays mode: create the transfers from the captured payment, Razorpay's fee deducted
        /// from the chosen account's share. Never throws — the outcome is stored on the transfer row
        /// (Done / Failed) and a Failed one can be retried from Settings → Payment Gateway.
        /// </summary>
        public static void RunAfterCapture(GatewayRepository repo, string dbName, int schoolId,
                                           int gatewayOrderId, string paymentId)
        {
            try
            {
                var t = repo.GetRouteTransfer(dbName, schoolId, gatewayOrderId);
                if (t == null || t.Mode != ModeAfterCapture) return;
                if (string.IsNullOrWhiteSpace(paymentId)) paymentId = t.PaymentId;
                if (string.IsNullOrWhiteSpace(paymentId)) return;   // not paid yet
                if (!repo.ClaimRouteTransfer(dbName, gatewayOrderId)) return;

                try
                {
                    var creds = repo.GetCredentials(dbName, schoolId);
                    if (creds == null || !string.Equals(creds.GatewayName, "Razorpay", StringComparison.OrdinalIgnoreCase))
                    {
                        repo.FinishRouteTransfer(dbName, gatewayOrderId, "Failed", null, null,
                            "The school's active payment gateway is no longer Razorpay.");
                        return;
                    }

                    var rp  = new RazorpayGatewayService();
                    var fee = rp.FetchPaymentFee(creds, paymentId);
                    if (fee.Error != null)
                    {
                        repo.FinishRouteTransfer(dbName, gatewayOrderId, "Failed", null, null, fee.Error);
                        return;
                    }

                    var plan    = JsonConvert.DeserializeObject<RouteSplitPlan>(t.PlanJson);
                    var amounts = DeductFee(plan, fee.FeePaise, out var deductError);
                    if (deductError != null)
                    {
                        repo.FinishRouteTransfer(dbName, gatewayOrderId, "Failed", fee.FeePaise, null, deductError);
                        return;
                    }

                    var studentId = 0L;
                    var transfers = plan.Accounts
                        .Where(a => amounts[a.RouteAccountId] > 0)
                        .Select(a => ToTransfer(a, amounts[a.RouteAccountId], schoolId, studentId))
                        .ToList();
                    if (transfers.Count == 0)
                    {
                        repo.FinishRouteTransfer(dbName, gatewayOrderId, "Done", fee.FeePaise, null,
                            "Nothing to transfer after deducting Razorpay charges.");
                        return;
                    }

                    var res = rp.CreatePaymentTransfers(creds, paymentId, transfers);
                    repo.FinishRouteTransfer(dbName, gatewayOrderId, res.Success ? "Done" : "Failed",
                        fee.FeePaise, res.Body, res.Error);
                }
                catch (Exception ex)
                {
                    repo.FinishRouteTransfer(dbName, gatewayOrderId, "Failed", null, null, ex.Message);
                }
            }
            catch
            {
                // Best effort — a split problem must never break the receipt.
            }
        }

        // Charges come out of the chosen account first; if its share is smaller than the charges,
        // the rest comes out of the other accounts, largest share first. Money left with no rule
        // already sits in the main account and absorbs charges before any linked account does.
        private static Dictionary<int, long> DeductFee(RouteSplitPlan plan, long feePaise, out string error)
        {
            error = null;
            var amounts = plan.Accounts.ToDictionary(a => a.RouteAccountId, a => a.AmountPaise);
            var remaining = Math.Max(0, feePaise - plan.UnassignedPaise);

            var order = plan.Accounts
                .OrderByDescending(a => a.RouteAccountId == plan.DeductAccountId)
                .ThenByDescending(a => a.AmountPaise)
                .Select(a => a.RouteAccountId);
            foreach (var id in order)
            {
                if (remaining <= 0) break;
                var take = Math.Min(remaining, amounts[id]);
                amounts[id] -= take;
                remaining   -= take;
            }
            if (remaining > 0) error = "Razorpay charges are larger than the amount to split.";
            return amounts;
        }

        /// <summary>
        /// Split Settlement Transfers report (Phase 157). Expands each order's stored plan into one row
        /// per account. Parent-pays: planned amounts (Razorpay adds its fee on top). School-pays: the
        /// amounts actually sent after the fee was deducted (same calculation as RunAfterCapture).
        /// The main account row (RouteAccountId 0) is the money with no rule, less any fee it absorbed.
        /// </summary>
        public static RouteTransferReportDto BuildReport(GatewayRepository repo, string dbName, int schoolId,
                                                         DateTime dateFrom, DateTime dateTo, int? routeAccountId)
        {
            var dto = new RouteTransferReportDto { Available = repo.RouteTablesExist(dbName) };
            if (!dto.Available) return dto;

            var accounts = repo.GetRouteAccounts(dbName, schoolId).ToDictionary(a => a.RouteAccountId);
            var summary  = new Dictionary<int, RouteTransferAccountSummaryDto>();
            RouteTransferAccountSummaryDto SummaryFor(int id, string fallbackName, string rzpId)
            {
                if (summary.TryGetValue(id, out var s)) return s;
                accounts.TryGetValue(id, out var a);
                s = new RouteTransferAccountSummaryDto
                {
                    RouteAccountId    = id,
                    AccountName       = id == 0 ? "Main account (fees with no rule)" : (a?.AccountName ?? fallbackName),
                    RazorpayAccountId = id == 0 ? null : (a?.RazorpayAccountId ?? rzpId),
                    BankAccountNo     = id == 0 ? null : a?.BankAccountNo,
                };
                summary[id] = s;
                return s;
            }
            // Every configured account appears in the summary, even with nothing transferred in range.
            foreach (var a in accounts.Values.OrderBy(x => x.AccountName)) SummaryFor(a.RouteAccountId, null, null);

            foreach (var t in repo.GetRouteTransfersForReport(dbName, schoolId, dateFrom, dateTo))
            {
                RouteSplitPlan plan;
                try { plan = JsonConvert.DeserializeObject<RouteSplitPlan>(t.PlanJson ?? "") ?? new RouteSplitPlan(); }
                catch { continue; }

                var amounts  = plan.Accounts.ToDictionary(a => a.RouteAccountId, a => a.AmountPaise);
                var mainPaise = t.UnassignedPaise;
                if (t.Mode == ModeAfterCapture && (t.FeePaise ?? 0) > 0)
                {
                    amounts   = DeductFee(plan, t.FeePaise.Value, out _);
                    mainPaise = Math.Max(0, t.UnassignedPaise - t.FeePaise.Value);
                    dto.RazorpayCharges += t.FeePaise.Value / 100m;
                }

                dto.Payments++;
                dto.TotalCollected += t.OrderAmount;

                var parts = plan.Accounts
                    .Select(a => new { a.RouteAccountId, a.Name, a.RazorpayAccountId, Paise = amounts[a.RouteAccountId],
                                       Lines = string.Join(", ", a.Lines) })
                    .ToList();
                if (mainPaise > 0)
                    parts.Add(new { RouteAccountId = 0, Name = (string)null, RazorpayAccountId = (string)null,
                                    Paise = mainPaise, Lines = "Fees with no rule" });

                foreach (var p in parts.Where(p => p.Paise > 0))
                {
                    if (routeAccountId.HasValue && routeAccountId.Value != p.RouteAccountId) continue;
                    var s = SummaryFor(p.RouteAccountId, p.Name, p.RazorpayAccountId);
                    s.Payments++;
                    s.Amount += p.Paise / 100m;
                    dto.Rows.Add(new RouteTransferReportRowDto
                    {
                        PaymentDate     = t.PaymentDate,
                        ReceiptNo       = t.ReceiptNo,
                        ReceiptStatus   = t.ReceiptStatus,
                        StudentName     = t.StudentName,
                        AdmissionNo     = t.AdmissionNo,
                        ClassName       = t.ClassName,
                        SectionName     = t.SectionName,
                        RouteAccountId  = p.RouteAccountId,
                        AccountName     = s.AccountName,
                        BankAccountNo   = s.BankAccountNo,
                        FeeLines        = p.Lines,
                        Amount          = p.Paise / 100m,
                        OrderAmount     = t.OrderAmount,
                        PaymentId       = t.PaymentId,
                        ExternalOrderId = t.ExternalOrderId,
                    });
                }
            }

            // Linked accounts by name, main account last.
            dto.Accounts = summary.Values
                .Where(s => !routeAccountId.HasValue || s.RouteAccountId == routeAccountId.Value)
                .Where(s => s.RouteAccountId != 0 || s.Payments > 0 || routeAccountId == 0)
                .OrderBy(s => s.RouteAccountId == 0 ? 1 : 0).ThenBy(s => s.AccountName)
                .ToList();
            dto.Rows = dto.Rows
                .OrderBy(r => r.RouteAccountId == 0 ? 1 : 0).ThenBy(r => r.AccountName)
                .ThenBy(r => r.PaymentDate).ThenBy(r => r.ReceiptNo)
                .ToList();
            return dto;
        }

        private static GatewayTransfer ToTransfer(RoutePlanAccount a, long amountPaise, int schoolId, long studentId)
        {
            var notes = new Dictionary<string, string> { { "school_id", schoolId.ToString() } };
            if (studentId > 0) notes["student_id"] = studentId.ToString();
            var fees = string.Join(", ", a.Lines);
            if (fees.Length > 0) notes["fees"] = fees.Length > 250 ? fees.Substring(0, 250) : fees;
            return new GatewayTransfer { Account = a.RazorpayAccountId, AmountPaise = amountPaise, Notes = notes };
        }

        private static long ToPaise(decimal rupees) =>
            (long)Math.Round(rupees * 100m, MidpointRounding.AwayFromZero);
    }
}
