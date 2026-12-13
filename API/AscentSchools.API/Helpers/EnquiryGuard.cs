using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web;

namespace AscentSchools.API.Helpers
{
    /// <summary>
    /// Anti-abuse helpers for the public admission enquiry form (Phase 159).
    ///
    ///  • Form ticket — HMAC-signed "groupId|schoolId|issuedUtcTicks", issued when the form is opened.
    ///    A submission must carry it and arrive 5 s – 2 h later (blocks instant bot posts and replays
    ///    of old payloads, and binds the post to the school whose form was opened).
    ///  • Cloudflare Turnstile — the browser widget's token is verified server-side with our secret.
    ///    Tokens are single-use, short-lived and tied to our hostname, so a script calling the API
    ///    directly (curl/Postman) cannot get one. Free; keys from dash.cloudflare.com → Turnstile.
    ///
    /// Web.config appSettings:
    ///   Turnstile:SiteKey        (public, sent to the browser)
    ///   Turnstile:SecretKey      (server only)
    ///   Turnstile:AllowedHosts   (optional, comma list of hostname suffixes; default "edu-care.in")
    ///   Enquiry:TicketSecret     (optional; defaults to a key derived from Jwt:Secret)
    /// </summary>
    public static class EnquiryGuard
    {
        public static readonly TimeSpan MinFillTime = TimeSpan.FromSeconds(5);
        public static readonly TimeSpan MaxFormAge  = TimeSpan.FromHours(2);

        private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        public static string SiteKey   => ConfigurationManager.AppSettings["Turnstile:SiteKey"];
        private static string Secret   => ConfigurationManager.AppSettings["Turnstile:SecretKey"];

        public static bool IsConfigured =>
            !string.IsNullOrWhiteSpace(SiteKey) && !string.IsNullOrWhiteSpace(Secret);

        // ── Form ticket ──────────────────────────────────────────────────

        private static byte[] TicketKey()
        {
            var configured = ConfigurationManager.AppSettings["Enquiry:TicketSecret"];
            var basis = !string.IsNullOrWhiteSpace(configured)
                ? configured
                : "enquiry-ticket|" + ConfigurationManager.AppSettings["Jwt:Secret"];
            using (var sha = SHA256.Create())
                return sha.ComputeHash(Encoding.UTF8.GetBytes(basis));
        }

        private static string Sign(string payload)
        {
            using (var h = new HMACSHA256(TicketKey()))
                return ToBase64Url(h.ComputeHash(Encoding.UTF8.GetBytes(payload)));
        }

        public static string CreateTicket(int groupId, int schoolId)
        {
            var payload = $"{groupId}|{schoolId}|{DateTime.UtcNow.Ticks}";
            return ToBase64Url(Encoding.UTF8.GetBytes(payload)) + "." + Sign(payload);
        }

        /// <summary>Null when valid, else a reason (logged, not shown verbatim to the visitor).</summary>
        public static string ValidateTicket(string ticket, int groupId, int schoolId)
        {
            if (string.IsNullOrWhiteSpace(ticket)) return "missing ticket";
            var parts = ticket.Split('.');
            if (parts.Length != 2) return "malformed ticket";

            string payload;
            try { payload = Encoding.UTF8.GetString(FromBase64Url(parts[0])); }
            catch { return "malformed ticket"; }

            var expected = Sign(payload);
            if (!FixedTimeEquals(expected, parts[1])) return "bad signature";

            var f = payload.Split('|');
            if (f.Length != 3 || f[0] != groupId.ToString() || f[1] != schoolId.ToString())
                return "ticket for another school";
            if (!long.TryParse(f[2], out var ticks)) return "malformed ticket";

            var age = DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc);
            if (age < MinFillTime) return "too fast";
            if (age > MaxFormAge)  return "expired";
            return null;
        }

        // ── Cloudflare Turnstile ─────────────────────────────────────────

        /// <summary>Null when the token is valid for our hostnames, else a reason.</summary>
        public static async Task<string> VerifyTurnstileAsync(string token, string remoteIp)
        {
            if (!IsConfigured) return "not configured";
            if (string.IsNullOrWhiteSpace(token) || token.Length > 2048) return "missing token";

            var form = new Dictionary<string, string>
            {
                { "secret",   Secret },
                { "response", token },
            };
            if (!string.IsNullOrWhiteSpace(remoteIp)) form["remoteip"] = remoteIp;

            try
            {
                var res  = await _http.PostAsync(
                    "https://challenges.cloudflare.com/turnstile/v0/siteverify",
                    new FormUrlEncodedContent(form)).ConfigureAwait(false);
                var body = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                var json = JObject.Parse(body);

                if (json.Value<bool?>("success") != true)
                    return "captcha failed: " + string.Join(",", json["error-codes"]?.ToObject<string[]>() ?? new string[0]);

                var host = json.Value<string>("hostname") ?? "";
                if (!HostAllowed(host)) return "captcha hostname not allowed: " + host;
                return null;
            }
            catch (Exception ex)
            {
                return "captcha check unavailable: " + ex.Message;
            }
        }

        private static bool HostAllowed(string host)
        {
            var list = ConfigurationManager.AppSettings["Turnstile:AllowedHosts"];
            var suffixes = string.IsNullOrWhiteSpace(list) ? new[] { "edu-care.in" } : list.Split(',');
            foreach (var raw in suffixes)
            {
                var s = raw.Trim().ToLowerInvariant();
                if (s.Length == 0) continue;
                var h = host.ToLowerInvariant();
                if (h == s || h.EndsWith("." + s)) return true;
            }
            // Cloudflare's always-pass TEST secret reports "example.com" — allow it only with that secret.
            return Secret == "1x0000000000000000000000000000000AA";
        }

        // ── Request info ─────────────────────────────────────────────────

        /// <summary>The caller's IP as IIS sees it (the API is not behind a proxy).</summary>
        public static string ClientIp()
        {
            var ip = HttpContext.Current?.Request?.UserHostAddress;
            return string.IsNullOrWhiteSpace(ip) ? null : (ip.Length > 45 ? ip.Substring(0, 45) : ip);
        }

        public static string UserAgent()
        {
            var ua = HttpContext.Current?.Request?.UserAgent;
            return string.IsNullOrWhiteSpace(ua) ? null : (ua.Length > 300 ? ua.Substring(0, 300) : ua);
        }

        // ── utils ────────────────────────────────────────────────────────

        private static bool FixedTimeEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            var diff = 0;
            for (var i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        private static string ToBase64Url(byte[] b) =>
            Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        private static byte[] FromBase64Url(string s)
        {
            s = s.Replace('-', '+').Replace('_', '/');
            switch (s.Length % 4) { case 2: s += "=="; break; case 3: s += "="; break; }
            return Convert.FromBase64String(s);
        }
    }
}
