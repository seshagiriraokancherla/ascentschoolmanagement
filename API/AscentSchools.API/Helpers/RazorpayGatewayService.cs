using AscentSchools.Core.DTOs.School.Fee;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace AscentSchools.API.Helpers
{
    /// <summary>
    /// Razorpay gateway implementation.
    /// Uses Razorpay REST API directly (no SDK dependency) for portability.
    /// Docs: https://razorpay.com/docs/payments/server-integration/
    /// </summary>
    public class RazorpayGatewayService : IGatewayService
    {
        // Static HttpClient — best practice for .NET (avoids socket exhaustion)
        private static readonly HttpClient _http = new HttpClient
        {
            BaseAddress = new Uri("https://api.razorpay.com/v1/")
        };

        public string GatewayName => "Razorpay";

        public ExternalOrderResult CreateExternalOrder(GatewayCredentials creds, GatewayOrderContext ctx)
        {
            try
            {
                var amountInPaise = (long)(ctx.Amount * 100);

                var payload = new Dictionary<string, object>
                {
                    ["amount"]          = amountInPaise,
                    ["currency"]        = "INR",
                    ["receipt"]         = ctx.ReceiptRef,
                    ["payment_capture"] = 1,
                    ["notes"]           = ctx.Notes ?? new Dictionary<string, string>(),
                };

                // Razorpay Route — only when the school has a split configured. Without it the
                // request is byte-for-byte what it was before.
                if (ctx.Transfers != null && ctx.Transfers.Count > 0)
                {
                    if (ctx.Transfers.Sum(t => t.AmountPaise) > amountInPaise)
                        return new ExternalOrderResult { Success = false, Error = "Split amounts exceed the order total." };
                    payload["transfers"] = ToTransferPayload(ctx.Transfers);
                }

                var json    = JsonConvert.SerializeObject(payload);
                var content = new StringContent(json, Encoding.UTF8, "application/json");

                var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{creds.KeyId}:{creds.KeySecret}"));
                var httpRequest = new HttpRequestMessage(HttpMethod.Post, "orders")
                {
                    Content = content
                };
                httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);

                // Synchronous call — Web API runs on thread pool, no deadlock risk
                var response = _http.SendAsync(httpRequest).GetAwaiter().GetResult();
                var body     = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();

                if (!response.IsSuccessStatusCode)
                    return new ExternalOrderResult { Success = false, Error = $"Razorpay API error ({(int)response.StatusCode}): {body}" };

                var obj = JObject.Parse(body);
                var orderId = obj["id"]?.ToString();

                if (string.IsNullOrWhiteSpace(orderId))
                    return new ExternalOrderResult { Success = false, Error = "Razorpay returned no order ID." };

                return new ExternalOrderResult { Success = true, ExternalOrderId = orderId };
            }
            catch (Exception ex)
            {
                return new ExternalOrderResult { Success = false, Error = ex.Message };
            }
        }

        public OrderPaymentStatus FetchOrderPayment(GatewayCredentials creds, string externalOrderId)
        {
            try
            {
                var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{creds.KeyId}:{creds.KeySecret}"));
                var httpRequest = new HttpRequestMessage(HttpMethod.Get, $"orders/{externalOrderId}/payments");
                httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);

                var response = _http.SendAsync(httpRequest).GetAwaiter().GetResult();
                var body     = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();

                if (!response.IsSuccessStatusCode)
                    return new OrderPaymentStatus { Success = false, Error = $"Razorpay API error ({(int)response.StatusCode}): {body}" };

                var items = JObject.Parse(body)["items"] as JArray;
                if (items == null || items.Count == 0)
                    return new OrderPaymentStatus { Success = true, Found = false };

                // Prefer a captured payment; otherwise take the most recent attempt
                // (surfaces authorized / failed so the UI can show why it isn't reconcilable).
                JObject chosen = null;
                foreach (var it in items)
                {
                    if ((string)it["status"] == "captured") { chosen = (JObject)it; break; }
                }
                if (chosen == null) chosen = (JObject)items[items.Count - 1];

                var amountPaise = chosen["amount"]?.Value<long>() ?? 0;
                return new OrderPaymentStatus
                {
                    Success        = true,
                    Found          = true,
                    Captured       = (string)chosen["status"] == "captured",
                    PaymentId      = chosen["id"]?.ToString(),
                    Status         = chosen["status"]?.ToString(),
                    AmountInRupees = amountPaise / 100m,
                    Method         = chosen["method"]?.ToString(),
                };
            }
            catch (Exception ex)
            {
                return new OrderPaymentStatus { Success = false, Error = ex.Message };
            }
        }

        public PaymentVerification VerifyPayment(
            GatewayCredentials creds, string externalOrderId, decimal expectedAmount,
            string paymentId, string signature, IDictionary<string, string> gatewayResponse)
        {
            if (string.IsNullOrWhiteSpace(paymentId) || string.IsNullOrWhiteSpace(signature))
                return new PaymentVerification { Verified = false, Definitive = false, Error = "PaymentId and Signature are required." };

            // Razorpay signature: HMAC-SHA256("{orderId}|{paymentId}", keySecret)
            var expected = ComputeHmacSha256($"{externalOrderId}|{paymentId}", creds.KeySecret);
            var ok       = string.Equals(expected, signature, StringComparison.OrdinalIgnoreCase);
            return new PaymentVerification
            {
                Verified   = ok,
                Definitive = !ok,
                PaymentId  = paymentId,
                Error      = ok ? null : "Payment signature verification failed.",
            };
        }

        public bool VerifyWebhookSignature(string payload, string signature, string webhookSecret)
        {
            // Razorpay webhook: HMAC-SHA256(rawBody, webhookSecret)
            var expected = ComputeHmacSha256(payload, webhookSecret);
            return string.Equals(expected, signature, StringComparison.OrdinalIgnoreCase);
        }

        // ── Razorpay Route (Phase 156) ────────────────────────────────────

        private static List<object> ToTransferPayload(IEnumerable<GatewayTransfer> transfers) =>
            transfers.Select(t => (object)new Dictionary<string, object>
            {
                ["account"]  = t.Account,
                ["amount"]   = t.AmountPaise,
                ["currency"] = "INR",
                ["notes"]    = t.Notes ?? new Dictionary<string, string>(),
                ["on_hold"]  = false,
            }).ToList();

        /// <summary>
        /// Razorpay's fee for a payment, in paise. Razorpay's "fee" already includes GST ("tax" is
        /// the GST part of it). Error is set when the call fails or the payment isn't captured.
        /// </summary>
        public (long FeePaise, long AmountPaise, string Error) FetchPaymentFee(GatewayCredentials creds, string paymentId)
        {
            try
            {
                var req = new HttpRequestMessage(HttpMethod.Get, $"payments/{paymentId}");
                req.Headers.Authorization = BasicAuth(creds);
                var response = _http.SendAsync(req).GetAwaiter().GetResult();
                var body     = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                if (!response.IsSuccessStatusCode)
                    return (0, 0, $"Razorpay API error ({(int)response.StatusCode}): {body}");

                var obj = JObject.Parse(body);
                if ((string)obj["status"] != "captured")
                    return (0, 0, $"Payment is '{obj["status"]}', not captured.");
                if (obj["fee"] == null || obj["fee"].Type == JTokenType.Null)
                    return (0, 0, "Razorpay has not reported the fee for this payment yet.");
                return (obj["fee"].Value<long>(), obj["amount"]?.Value<long>() ?? 0, null);
            }
            catch (Exception ex)
            {
                return (0, 0, ex.Message);
            }
        }

        /// <summary>Creates Route transfers from an already-captured payment. Returns the raw response body.</summary>
        public (bool Success, string Body, string Error) CreatePaymentTransfers(
            GatewayCredentials creds, string paymentId, IList<GatewayTransfer> transfers)
        {
            try
            {
                var json = JsonConvert.SerializeObject(new { transfers = ToTransferPayload(transfers) });
                var req  = new HttpRequestMessage(HttpMethod.Post, $"payments/{paymentId}/transfers")
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
                req.Headers.Authorization = BasicAuth(creds);
                var response = _http.SendAsync(req).GetAwaiter().GetResult();
                var body     = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                return response.IsSuccessStatusCode
                    ? (true, body, (string)null)
                    : (false, body, $"Razorpay API error ({(int)response.StatusCode}): {body}");
            }
            catch (Exception ex)
            {
                return (false, null, ex.Message);
            }
        }

        private static AuthenticationHeaderValue BasicAuth(GatewayCredentials creds) =>
            new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{creds.KeyId}:{creds.KeySecret}")));

        private static string ComputeHmacSha256(string message, string secret)
        {
            var keyBytes = Encoding.UTF8.GetBytes(secret);
            var msgBytes = Encoding.UTF8.GetBytes(message);
            using (var hmac = new HMACSHA256(keyBytes))
            {
                var hash = hmac.ComputeHash(msgBytes);
                return BitConverter.ToString(hash).Replace("-", "").ToLower();
            }
        }
    }
}
