using AscentSchools.API.Filters;
using AscentSchools.API.Helpers;
using AscentSchools.Core.Constants;
using AscentSchools.Core.DTOs.School.WakeupCall;
using AscentSchools.Data.ConnectionFactory;
using AscentSchools.Data.Repositories.School;
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web;
using System.Web.Http;

namespace AscentSchools.API.Controllers.School
{
    /// <summary>
    /// Settings → Wake-up Call (Phase 163): the school's morning alarm for the parent app —
    /// on/off, IST time, weekdays, and the sound file parents' phones play once.
    /// </summary>
    [RoutePrefix("school/wakeup-call")]
    public class WakeupCallController : BaseSchoolController
    {
        private const long MaxSoundBytes = 1024 * 1024;           // 1 MB
        private static readonly string[] AllowedExt = { ".mp3", ".wav" };
        private static readonly Regex TimeRx = new Regex(@"^([01]\d|2[0-3]):[0-5]\d$");

        private readonly WakeupCallRepository _repo = new WakeupCallRepository(new TenantConnectionFactory());

        // GET school/wakeup-call
        [HttpGet, Route("")]
        public HttpResponseMessage Get()
        {
            if (!_repo.TableExists(Tenant.TenantDbName))
                return Ok(new { available = false, settings = (WakeupCallSettingsDto)null });
            var s = _repo.Get(Tenant.TenantDbName, Tenant.SchoolId) ?? new WakeupCallSettingsDto();
            return Ok(new { available = true, settings = s });
        }

        // PUT school/wakeup-call
        [HttpPut, Route("")]
        [RequirePermission(PermissionCodes.Settings.Manage)]
        public HttpResponseMessage Save([FromBody] SaveWakeupCallRequest req)
        {
            if (req == null) return BadRequest("Request body is required.");
            if (!_repo.TableExists(Tenant.TenantDbName))
                return BadRequest("Wake-up call is not set up for this school yet (database update pending).");

            var time = (req.WakeTime ?? "").Trim();
            if (!TimeRx.IsMatch(time)) return BadRequest("Enter the time as HH:mm (24-hour), e.g. 05:30.");

            var days = (req.Days ?? new System.Collections.Generic.List<int>()).Where(d => d >= 1 && d <= 7).Distinct().ToList();
            if (req.IsEnabled && days.Count == 0) return BadRequest("Pick at least one day.");

            if (req.IsEnabled)
            {
                var current = _repo.Get(Tenant.TenantDbName, Tenant.SchoolId);
                if (current == null || string.IsNullOrEmpty(current.SoundPath))
                    return BadRequest("Upload a sound before turning the wake-up call on.");
            }

            _repo.Save(Tenant.TenantDbName, Tenant.SchoolId, req.IsEnabled, time, days,
                       Tenant.FullName, TimeHelper.IstNow());
            return Ok(_repo.Get(Tenant.TenantDbName, Tenant.SchoolId), "Wake-up call saved.");
        }

        // POST school/wakeup-call/sound  (multipart/form-data, one .mp3/.wav file ≤ 1 MB)
        [HttpPost, Route("sound")]
        [RequirePermission(PermissionCodes.Settings.Manage)]
        public async Task<HttpResponseMessage> UploadSound()
        {
            if (!Request.Content.IsMimeMultipartContent())
                return BadRequest("Expected multipart/form-data.");
            if (!_repo.TableExists(Tenant.TenantDbName))
                return BadRequest("Wake-up call is not set up for this school yet (database update pending).");

            var dir = HttpContext.Current.Server.MapPath($"~/Uploads/wakeup/{Tenant.SchoolId}/");
            Directory.CreateDirectory(dir);

            var provider = new MultipartFormDataStreamProvider(dir);
            await Request.Content.ReadAsMultipartAsync(provider);
            var file = provider.FileData.FirstOrDefault();
            if (file == null) return BadRequest("No file received.");

            var rawName = Path.GetFileName(file.Headers.ContentDisposition.FileName?.Trim('"') ?? "");
            var ext     = Path.GetExtension(rawName).ToLowerInvariant();
            var size    = new FileInfo(file.LocalFileName).Length;
            if (!AllowedExt.Contains(ext) || size > MaxSoundBytes || size == 0)
            {
                TryDelete(file.LocalFileName);
                foreach (var extra in provider.FileData.Skip(1)) TryDelete(extra.LocalFileName);
                return BadRequest(!AllowedExt.Contains(ext)
                    ? "Only .mp3 or .wav files are allowed."
                    : size == 0 ? "The file is empty." : "The sound must be 1 MB or smaller.");
            }
            foreach (var extra in provider.FileData.Skip(1)) TryDelete(extra.LocalFileName);

            var current = _repo.Get(Tenant.TenantDbName, Tenant.SchoolId);
            var version = (current?.SoundVersion ?? 0) + 1;
            var name    = $"wakeup_v{version}{ext}";

            // Keep only the new file in the folder.
            foreach (var old in Directory.GetFiles(dir, "wakeup_v*")) TryDelete(old);
            File.Move(file.LocalFileName, Path.Combine(dir, name));

            var path = $"/Uploads/wakeup/{Tenant.SchoolId}/{name}";
            if (rawName.Length > 200) rawName = rawName.Substring(0, 200);
            _repo.SetSound(Tenant.TenantDbName, Tenant.SchoolId, path, rawName, version,
                           Tenant.FullName, TimeHelper.IstNow());
            return Ok(_repo.Get(Tenant.TenantDbName, Tenant.SchoolId), "Sound uploaded.");
        }

        // DELETE school/wakeup-call/sound — removes the sound and switches the alarm off.
        [HttpDelete, Route("sound")]
        [RequirePermission(PermissionCodes.Settings.Manage)]
        public HttpResponseMessage DeleteSound()
        {
            if (!_repo.TableExists(Tenant.TenantDbName))
                return BadRequest("Wake-up call is not set up for this school yet (database update pending).");
            var dir = HttpContext.Current.Server.MapPath($"~/Uploads/wakeup/{Tenant.SchoolId}/");
            if (Directory.Exists(dir))
                foreach (var old in Directory.GetFiles(dir, "wakeup_v*")) TryDelete(old);
            _repo.ClearSound(Tenant.TenantDbName, Tenant.SchoolId, Tenant.FullName, TimeHelper.IstNow());
            return Ok(_repo.Get(Tenant.TenantDbName, Tenant.SchoolId), "Sound removed; wake-up call turned off.");
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
        }
    }
}
