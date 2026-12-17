using MyWPFCRUDApp.Models;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

namespace MyWPFCRUDApp.Services
{
    public class UnitService
    {
        // Change to your API address (same value as in TaxService)
        private const string BaseUrl = "https://gripstyleapi.runasp.net/";

        // One shared HttpClient for the whole app (don't create one per call)
        private static readonly HttpClient _http = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        })
        {
            BaseAddress = new Uri(BaseUrl),
            Timeout = TimeSpan.FromSeconds(30)
        };

        private static readonly JsonSerializerOptions _json = new()
        {
            PropertyNameCaseInsensitive = true
        };

        /// <summary>Message returned by the API (or the exception) for the last failed call.</summary>
        public string? LastError { get; private set; }

        // ───────────── async API (preferred) ─────────────

        public async Task<bool> InsertUnitAsync(MUnit c)
        {
            try
            {
                var body = new { unitName = c.UnitName, userName = "ADMIN" };
                using var res = await _http.PostAsJsonAsync("api/Unit/Create", body)
                                           .ConfigureAwait(false);
                return await HandleResult(res).ConfigureAwait(false);
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        public async Task<List<MUnit>> GetUnitAsync()
        {
            try
            {
                using var res = await _http.GetAsync("api/Unit/GetAll").ConfigureAwait(false);
                if (!await HandleResult(res).ConfigureAwait(false))
                    return new List<MUnit>();

                var json = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                var data = JsonSerializer.Deserialize<GetAllResponse>(json, _json);
                return data?.Units ?? new List<MUnit>();
            }
            catch (Exception ex) { LastError = ex.Message; return new List<MUnit>(); }
        }

        public async Task<bool> UpdateUnitAsync(MUnit c)
        {
            try
            {
                var body = new { unitName = c.UnitName, userName = "ADMIN" };
                using var res = await _http.PutAsJsonAsync($"api/Unit/Update/{c.Id}", body)
                                           .ConfigureAwait(false);
                return await HandleResult(res).ConfigureAwait(false);
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        public async Task<bool> DeleteUnitAsync(long id)
        {
            try
            {
                using var res = await _http.DeleteAsync($"api/Unit/Delete/{id}")
                                           .ConfigureAwait(false);
                return await HandleResult(res).ConfigureAwait(false);
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        // ───────────── sync wrappers (same signatures as before, so existing callers still compile) ─────────────
        // Task.Run avoids UI-thread deadlocks. Prefer the Async versions in new code.

        public bool InsertUnit(MUnit c) => Task.Run(() => InsertUnitAsync(c)).GetAwaiter().GetResult();
        public List<MUnit> GetUnit() => Task.Run(() => GetUnitAsync()).GetAwaiter().GetResult();
        public bool UpdateUnit(MUnit c) => Task.Run(() => UpdateUnitAsync(c)).GetAwaiter().GetResult();
        public bool DeleteUnit(long id) => Task.Run(() => DeleteUnitAsync(id)).GetAwaiter().GetResult();

        // ───────────── helpers ─────────────

        private async Task<bool> HandleResult(HttpResponseMessage res)
        {
            if (res.IsSuccessStatusCode)
            {
                LastError = null;
                return true;
            }

            // API returns { "message": "..." } for 400 / 404 / 409
            try
            {
                var text = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                using var doc = JsonDocument.Parse(text);
                LastError = doc.RootElement.TryGetProperty("message", out var m)
                    ? m.GetString()
                    : $"Request failed ({(int)res.StatusCode}).";
            }
            catch
            {
                LastError = $"Request failed ({(int)res.StatusCode} {res.ReasonPhrase}).";
            }
            return false;
        }

        // Matches: { "count": 2, "units": [ { "id":1, "unitName":"Kg", ... } ] }
        private class GetAllResponse
        {
            public int Count { get; set; }
            public List<MUnit> Units { get; set; } = new();
        }
    }
}