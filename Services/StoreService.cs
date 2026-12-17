using MyWPFCRUDApp.Models;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace MyWPFCRUDApp.Services
{
    /// <summary>
    /// Talks to the backend (StoreController, route api/Stores) instead of MySQL.
    /// The original synchronous methods (GetAll / Insert / Update / Delete) are kept so existing callers still compile;
    /// the *Async versions are preferred for new code (they do not block the UI thread).
    /// </summary>
    public static class StoreService
    {
        // TODO: move to config / DatabaseHelper. No trailing slash needed.
        public static string ApiBaseUrl { get; set; } = "https://gripstyleapi.runasp.net/";

        private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
        private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

        private static string Url(string path = "") => $"{ApiBaseUrl.TrimEnd('/')}/api/Stores{path}";

        // ───────────── async API ─────────────

        public static async Task<List<Store>> GetAllAsync(bool activeOnly = false, long? godownId = null, string? search = null)
        {
            var query = new List<string>();
            if (activeOnly) query.Add("activeOnly=true");
            if (godownId != null) query.Add($"godownId={godownId}");
            if (!string.IsNullOrWhiteSpace(search)) query.Add($"search={Uri.EscapeDataString(search.Trim())}");
            var qs = query.Count > 0 ? "?" + string.Join("&", query) : "";

            using var resp = await _http.GetAsync(Url(qs)).ConfigureAwait(false);
            await EnsureSuccessAsync(resp).ConfigureAwait(false);
            return await resp.Content.ReadFromJsonAsync<List<Store>>(_json).ConfigureAwait(false) ?? new List<Store>();
        }

        public static async Task<long> InsertAsync(Store s)
        {
            using var resp = await _http.PostAsJsonAsync(Url(), Payload(s), _json).ConfigureAwait(false);
            await EnsureSuccessAsync(resp).ConfigureAwait(false);
            var created = await resp.Content.ReadFromJsonAsync<Store>(_json).ConfigureAwait(false);
            return created?.Id ?? 0;
        }

        public static async Task UpdateAsync(Store s)
        {
            using var resp = await _http.PutAsJsonAsync(Url($"/{s.Id}"), Payload(s), _json).ConfigureAwait(false);
            await EnsureSuccessAsync(resp).ConfigureAwait(false);
        }

        public static async Task DeleteAsync(long id)
        {
            using var resp = await _http.DeleteAsync(Url($"/{id}")).ConfigureAwait(false);
            await EnsureSuccessAsync(resp).ConfigureAwait(false);
        }

        // ───────────── sync wrappers (same signatures as before) ─────────────
        // ConfigureAwait(false) above means these are safe to call from the WPF UI thread (no deadlock),
        // but they do freeze the UI while the request runs. Move callers to the async versions when you can.

        public static List<Store> GetAll() => GetAllAsync().GetAwaiter().GetResult();
        public static long Insert(Store s) => InsertAsync(s).GetAwaiter().GetResult();
        public static void Update(Store s) => UpdateAsync(s).GetAwaiter().GetResult();
        public static void Delete(long id) => DeleteAsync(id).GetAwaiter().GetResult();

        // ───────────── helpers ─────────────

        // Only the fields the API accepts (StoreSaveDto).
        private static object Payload(Store s) => new
        {
            storeName = s.StoreName,
            godownId = s.GodownId,
            address = s.Address,
            isActive = s.IsActive
        };

        // The API answers errors as { "message": "..." } (409 duplicate name / has history, 400 bad godown).
        // Surface that text so the UI can show it, like the SQL exceptions were shown before.
        private static async Task EnsureSuccessAsync(HttpResponseMessage resp)
        {
            if (resp.IsSuccessStatusCode) return;

            string? message = null;
            try
            {
                var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("message", out var m))
                    message = m.GetString();
            }
            catch { /* body was not JSON: fall through to the generic text */ }

            throw new InvalidOperationException(
                message ?? $"The server returned {(int)resp.StatusCode} {resp.ReasonPhrase}.");
        }
    }
}