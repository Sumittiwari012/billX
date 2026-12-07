using MyWPFCRUDApp.Models;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using WPFCRUDApp.Models;

namespace MyWPFCRUDApp.Services
{
    public class TaxService
    {
        // Change to your API address (or move it to DatabaseHelper / appsettings)
        private const string BaseUrl = "https://gripstyleapi.runasp.net";

        // One shared HttpClient for the whole app (don't create one per call)
        private static readonly HttpClient _http = new HttpClient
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

        public async Task<bool> InsertTaxAsync(MTaxCategory c)
        {
            try
            {
                var body = new { cgst = c.CGST, sgst = c.SGST, igst = c.IGST, userName = "ADMIN" };
                using var res = await _http.PostAsJsonAsync("api/TaxCategory/Create", body)
                                           .ConfigureAwait(false);
                return await HandleResult(res).ConfigureAwait(false);
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        public async Task<List<MTaxCategory>> GetTaxCategoryAsync()
        {
            try
            {
                using var res = await _http.GetAsync("api/TaxCategory/GetAll").ConfigureAwait(false);
                if (!await HandleResult(res).ConfigureAwait(false))
                    return new List<MTaxCategory>();

                var json = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                var data = JsonSerializer.Deserialize<GetAllResponse>(json, _json);
                return data?.TaxCategories ?? new List<MTaxCategory>();
            }
            catch (Exception ex) { LastError = ex.Message; return new List<MTaxCategory>(); }
        }

        public async Task<bool> UpdateTaxCategoryAsync(MTaxCategory c)
        {
            try
            {
                var body = new { cgst = c.CGST, sgst = c.SGST, igst = c.IGST, userName = "ADMIN" };
                using var res = await _http.PutAsJsonAsync($"api/TaxCategory/Update/{c.Id}", body)
                                           .ConfigureAwait(false);
                return await HandleResult(res).ConfigureAwait(false);
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        public async Task<bool> DeleteTaxCategoryAsync(long id)
        {
            try
            {
                using var res = await _http.DeleteAsync($"api/TaxCategory/Delete/{id}")
                                           .ConfigureAwait(false);
                return await HandleResult(res).ConfigureAwait(false);
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        // ───────────── sync wrappers (same signatures as before, so existing callers still compile) ─────────────
        // Task.Run avoids UI-thread deadlocks. Prefer the Async versions in new code.

        public bool InsertTax(MTaxCategory c) => Task.Run(() => InsertTaxAsync(c)).GetAwaiter().GetResult();
        public List<MTaxCategory> GetTaxCategory() => Task.Run(() => GetTaxCategoryAsync()).GetAwaiter().GetResult();
        public bool UpdateTaxCategory(MTaxCategory c) => Task.Run(() => UpdateTaxCategoryAsync(c)).GetAwaiter().GetResult();
        public bool DeleteTaxCategory(long id) => Task.Run(() => DeleteTaxCategoryAsync(id)).GetAwaiter().GetResult();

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

        // Matches: { "count": 2, "taxCategories": [ { "id":1, "cgst":9, "sgst":9, "igst":18, ... } ] }
        private class GetAllResponse
        {
            public int Count { get; set; }
            public List<MTaxCategory> TaxCategories { get; set; } = new();
        }
    }
}