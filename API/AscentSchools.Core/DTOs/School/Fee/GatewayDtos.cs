using System;
using System.Collections.Generic;

namespace AscentSchools.Core.DTOs.School.Fee
{
    /// <summary>
    /// Returned to the frontend — contains only key_id (secret is NEVER exposed).
    /// </summary>
    public class GatewayConfigDto
    {
        public int    GatewayConfigId { get; set; }
        public string GatewayName     { get; set; }
        public string DisplayName     { get; set; }
        public string KeyId           { get; set; }
        public bool   IsActive        { get; set; }
        public string Environment     { get; set; }     // "test" | "prod" (NULL = prod). Easebuzz checkout needs it.
    }

    /// <summary>
    /// The school's stored gateway credentials — INTERNAL ONLY, never returned to a client.
    /// Razorpay: KeyId = key_id, KeySecret = key_secret.
    /// Easebuzz: KeyId = merchant Key, KeySecret = Salt.
    /// </summary>
    public class GatewayCredentials
    {
        public string GatewayName { get; set; }
        public string KeyId       { get; set; }
        public string KeySecret   { get; set; }
        public string Environment { get; set; }   // NULL / "prod" = live, "test" = sandbox
    }

    /// <summary>Student/parent contact details sent to gateways that require them (Easebuzz).</summary>
    public class PaymentCustomerDto
    {
        public string StudentName  { get; set; }
        public string FatherName   { get; set; }
        public string FatherMobile { get; set; }
        public string MotherMobile { get; set; }
        public string Email        { get; set; }
    }

    /// <summary>
    /// Returned to the settings page. KeySecret is intentionally omitted from GET —
    /// the UI shows a placeholder "••••••" and only sends a new value if the field is edited.
    /// WebhookSecret is also masked; UI similarly sends new value only when changed.
    /// </summary>
    public class GatewayConfigSettingsDto : GatewayConfigDto
    {
        public bool HasWebhookSecret { get; set; }   // true if webhook_secret is stored; value not returned
    }

    public class SaveGatewayConfigRequest
    {
        public string GatewayName    { get; set; }
        public string DisplayName    { get; set; }
        public string KeyId          { get; set; }
        public string KeySecret      { get; set; }      // blank = keep existing
        public string WebhookSecret  { get; set; }      // blank = keep existing
        public bool?  IsActive       { get; set; }
        public string Environment    { get; set; }      // "test" | "prod" — Easebuzz only; NULL = prod
    }

    /// <summary>Request body for POST /mobile/fees/payment-orders (parent portal). Student identity comes from JWT.</summary>
    public class MobileParentOrderRequest
    {
        public int    AcademicYearId  { get; set; }
        public string FeeTypeCategory { get; set; }
        public List<CollectFeeItem> Items { get; set; }
    }

    /// <summary>Request body for POST /school/fees/payment-orders.</summary>
    public class CreatePaymentOrderRequest
    {
        public long      StudentId        { get; set; }
        public int?      StudentUniqueId  { get; set; }
        public string    FeeTypeCategory  { get; set; }
        public int       AcademicYearId   { get; set; }
        public int       PaymentModeId    { get; set; }
        public DateTime? PaymentDate      { get; set; }
        public string    Remarks          { get; set; }
        public List<CollectFeeItem> Items { get; set; }
    }

    /// <summary>
    /// Returned after a gateway order is created. Clients branch on GatewayName:
    ///   Razorpay → open checkout with KeyId + ExternalOrderId (+ AmountInPaise).
    ///   Easebuzz → open EaseCheckout / Android SDK with KeyId + AccessKey + Environment.
    /// </summary>
    public class CreatePaymentOrderResponse
    {
        public int     GatewayOrderId  { get; set; }     // internal DB id for verify endpoint
        public string  ExternalOrderId { get; set; }     // Razorpay order_id / Easebuzz txnid
        public string  KeyId           { get; set; }
        public long    AmountInPaise   { get; set; }     // amount × 100 — Razorpay uses paise
        public decimal Amount          { get; set; }     // amount in rupees
        public string  Currency        { get; set; }
        public string  GatewayName     { get; set; }
        public string  AccessKey       { get; set; }     // Easebuzz only
        public string  Environment     { get; set; }     // Easebuzz only: "test" | "prod"
    }

    /// <summary>
    /// Sent by the client after checkout completes.
    /// Razorpay: PaymentId + OrderId + Signature (from handler(response)).
    /// Easebuzz: GatewayResponse = the whole response object from EaseCheckout onResponse /
    ///           the Android SDK; the server re-confirms the status with Easebuzz itself.
    /// </summary>
    public class VerifyPaymentRequest
    {
        public string PaymentId { get; set; }   // razorpay_payment_id
        public string OrderId   { get; set; }   // razorpay_order_id
        public string Signature { get; set; }   // razorpay_signature
        public Dictionary<string, string> GatewayResponse { get; set; }
    }

    /// <summary>
    /// One row in the admin "Pending Online Payments" reconciliation list.
    /// Live gateway status is fetched separately per row (Check status button).
    /// </summary>
    public class PendingPaymentOrderDto
    {
        public int     GatewayOrderId  { get; set; }
        public string  ExternalOrderId { get; set; }
        public decimal Amount          { get; set; }
        public int     AcademicYearId  { get; set; }
        public string  FeeTypeCategory { get; set; }   // parsed from the stored payload
        public string  CreatedBy       { get; set; }
        public string  CreatedAt       { get; set; }   // preformatted "yyyy-MM-dd HH:mm" (UTC)
        public long    StudentId       { get; set; }
        public string  StudentName     { get; set; }
        public string  AdmissionNo     { get; set; }
    }

    /// <summary>
    /// A pending order with its live gateway status already attached — returned by the
    /// bulk "Scan" so the UI can show only captured/reconcilable rows without per-row clicks.
    /// </summary>
    public class ScannedPaymentOrderDto : PendingPaymentOrderDto
    {
        public bool    Found         { get; set; }
        public string  GatewayStatus { get; set; }   // captured / authorized / failed / created
        public string  PaymentId     { get; set; }
        public string  Method        { get; set; }
        public decimal GatewayAmount { get; set; }   // amount at the gateway (rupees)
        public bool    Reconcilable  { get; set; }
        public string  Note          { get; set; }
    }

    /// <summary>
    /// Live status of a pending order fetched from the gateway (Check status button).
    /// </summary>
    public class PaymentOrderStatusDto
    {
        public int     GatewayOrderId { get; set; }
        public string  OrderStatus    { get; set; }   // our DB status (Pending/Paid/Failed)
        public bool    Found          { get; set; }   // a payment attempt exists at the gateway
        public string  GatewayStatus  { get; set; }   // captured / authorized / failed / created
        public string  PaymentId      { get; set; }
        public string  Method         { get; set; }   // upi / card / netbanking …
        public decimal Amount         { get; set; }   // amount at the gateway (rupees)
        public bool    Reconcilable   { get; set; }   // captured, amount matches, not yet Paid
        public string  Note           { get; set; }   // human-readable explanation for the UI
    }

    // ── Razorpay Route — split settlement to linked accounts (Phase 156) ──────────

    /// <summary>A Razorpay linked account (acc_xxx) money can be routed to.</summary>
    public class RouteAccountDto
    {
        public int    RouteAccountId    { get; set; }
        public string AccountName       { get; set; }
        public string RazorpayAccountId { get; set; }
        public string BankAccountNo     { get; set; }
        public bool   IsActive          { get; set; }
        public int    RuleCount         { get; set; }
    }

    public class SaveRouteAccountRequest
    {
        public string AccountName       { get; set; }
        public string RazorpayAccountId { get; set; }
        public string BankAccountNo     { get; set; }
        public bool?  IsActive          { get; set; }
    }

    /// <summary>
    /// Which linked account receives a fee line. Category: FeeType | Transport | Hostel.
    /// FeeTypeName matches fee_types.fee_type_name (NULL = any fee type); empty ClassIds = all classes.
    /// </summary>
    public class RouteRuleDto
    {
        public int       RouteRuleId    { get; set; }
        public string    Category       { get; set; }
        public string    FeeTypeName    { get; set; }
        public int       RouteAccountId { get; set; }
        public List<int> ClassIds       { get; set; } = new List<int>();
    }

    public class SaveRouteRulesRequest
    {
        public List<RouteRuleDto> Rules { get; set; }
    }

    /// <summary>Who bears Razorpay's charges: "Parent" (student's parent) or "School".</summary>
    public class SaveRouteChargesRequest
    {
        public string ChargesBorneBy  { get; set; }
        public int?   DeductAccountId { get; set; }   // School only: account whose share absorbs the charges
    }

    /// <summary>Everything the Split Settlement section of the settings page needs.</summary>
    public class RouteSettingsDto
    {
        public bool   Available       { get; set; }   // false = migration not run on this tenant DB
        public string ChargesBorneBy  { get; set; } = "Parent";
        public int?   DeductAccountId { get; set; }
        public List<RouteAccountDto> Accounts         { get; set; } = new List<RouteAccountDto>();
        public List<RouteRuleDto>    Rules            { get; set; } = new List<RouteRuleDto>();
        public List<string>          FeeTypeNames     { get; set; } = new List<string>();
        public List<string>          UnmappedFeeTypes { get; set; } = new List<string>();
    }

    /// <summary>One order's split — audit + after-capture processing.</summary>
    public class RouteTransferDto
    {
        public int       RouteTransferId { get; set; }
        public int       GatewayOrderId  { get; set; }
        public string    ExternalOrderId { get; set; }
        public string    Mode            { get; set; }   // Order | AfterCapture
        public string    Status          { get; set; }   // Sent | Pending | Processing | Done | Failed
        public string    PlanJson        { get; set; }
        public long      UnassignedPaise { get; set; }
        public long?     FeePaise        { get; set; }
        public string    Error           { get; set; }
        public decimal   Amount          { get; set; }
        public string    PaymentId       { get; set; }
        public string    StudentName     { get; set; }
        public string    AdmissionNo     { get; set; }
        public DateTime  CreatedAt       { get; set; }
        public DateTime? UpdatedAt       { get; set; }
    }

    /// <summary>Raw row for the Split Settlement Transfers report (one per order; expanded per account by the API).</summary>
    public class RouteTransferReportRow
    {
        public int       GatewayOrderId  { get; set; }
        public string    Mode            { get; set; }
        public string    PlanJson        { get; set; }
        public long      UnassignedPaise { get; set; }
        public long?     FeePaise        { get; set; }
        public decimal   OrderAmount     { get; set; }
        public string    ExternalOrderId { get; set; }
        public string    PaymentId       { get; set; }
        public string    ReceiptNo       { get; set; }
        public DateTime  PaymentDate     { get; set; }
        public string    ReceiptStatus   { get; set; }
        public string    StudentName     { get; set; }
        public string    AdmissionNo     { get; set; }
        public string    ClassName       { get; set; }
        public string    SectionName     { get; set; }
    }
}
