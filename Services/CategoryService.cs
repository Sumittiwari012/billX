using MyWPFCRUDApp.Models;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

namespace MyWPFCRUDApp.Services
{
    public class CategoryService
    {
        // Change to your API address (same value as in the other services)
        private const string BaseUrl = "https://gripstyleapi.runasp.net";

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

        public async Task<bool> InsertCategoryAsync(MCategory c)
        {
            try
            {
                var body = new { categoryName = c.CategoryName, userName = "ADMIN" };
                using var res = await _http.PostAsJsonAsync("api/Category/Create", body)
                                           .ConfigureAwait(false);
                return await HandleResult(res).ConfigureAwait(false);
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        public async Task<List<MCategory>> GetCategoryAsync()
        {
            try
            {
                using var res = await _http.GetAsync("api/Category/GetAll").ConfigureAwait(false);
                if (!await HandleResult(res).ConfigureAwait(false))
                    return new List<MCategory>();

                var json = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                var data = JsonSerializer.Deserialize<GetAllResponse>(json, _json);

                var list = new List<MCategory>();
                if (data?.Categories != null)
                {
                    foreach (var d in data.Categories)
                        list.Add(new MCategory { Id = d.Id, CategoryName = d.CategoryName ?? "" });
                }
                return list;
            }
            catch (Exception ex) { LastError = ex.Message; return new List<MCategory>(); }
        }

        public async Task<bool> UpdateCategoryAsync(MCategory c)
        {
            try
            {
                var body = new { categoryName = c.CategoryName, userName = "ADMIN" };
                using var res = await _http.PutAsJsonAsync($"api/Category/Update/{c.Id}", body)
                                           .ConfigureAwait(false);
                return await HandleResult(res).ConfigureAwait(false);
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        public async Task<bool> DeleteCategoryAsync(long id)
        {
            try
            {
                using var res = await _http.DeleteAsync($"api/Category/Delete/{id}")
                                           .ConfigureAwait(false);
                return await HandleResult(res).ConfigureAwait(false);
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        // ───────────── sync wrappers (same signatures as before, so existing callers still compile) ─────────────
        // Task.Run avoids UI-thread deadlocks. Prefer the Async versions in new code.

        public bool InsertCategory(MCategory c) => Task.Run(() => InsertCategoryAsync(c)).GetAwaiter().GetResult();
        public List<MCategory> GetCategory() => Task.Run(() => GetCategoryAsync()).GetAwaiter().GetResult();
        public bool UpdateCategory(MCategory c) => Task.Run(() => UpdateCategoryAsync(c)).GetAwaiter().GetResult();
        public bool DeleteCategory(long id) => Task.Run(() => DeleteCategoryAsync(id)).GetAwaiter().GetResult();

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

        // Matches: { "count": 2, "categories": [ { "id":1, "categoryName":"Shirts", ... } ] }
        private class GetAllResponse
        {
            public int Count { get; set; }
            public List<CategoryDto> Categories { get; set; } = new();
        }

        private class CategoryDto
        {
            public long Id { get; set; }
            public string? CategoryName { get; set; }
        }
    }
}