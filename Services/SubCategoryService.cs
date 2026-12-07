using MyWPFCRUDApp.Models;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

namespace MyWPFCRUDApp.Services
{
    public class SubCategoryService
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

        // Kept exactly as before so existing grids / bindings still work
        public class SubCategoryDisplayModel
        {
            public long Id { get; set; }
            public string SubCategoryName { get; set; }
            public string CategoryName { get; set; } // This is what the user sees
            public long CategoryId { get; set; }    // This is for logic/editing
        }

        // ───────────── async API (preferred) ─────────────

        public async Task<bool> InsertSubCategoryAsync(MSubCategory c)
        {
            try
            {
                var body = new { subCategoryName = c.SubCategoryName, categoryId = c.CategoryId, userName = "ADMIN" };
                using var res = await _http.PostAsJsonAsync("api/SubCategory/Create", body)
                                           .ConfigureAwait(false);
                return await HandleResult(res).ConfigureAwait(false);
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        /// <summary>Sub-categories with their category name (for the grid).</summary>
        public async Task<List<SubCategoryDisplayModel>> GetSubCategoryAsync()
        {
            var list = new List<SubCategoryDisplayModel>();
            try
            {
                var items = await FetchAll("api/SubCategory/GetAll").ConfigureAwait(false);
                foreach (var d in items)
                {
                    list.Add(new SubCategoryDisplayModel
                    {
                        Id = d.Id,
                        SubCategoryName = d.SubCategoryName ?? "",
                        CategoryId = d.CategoryId,
                        CategoryName = d.CategoryName ?? ""
                    });
                }
            }
            catch (Exception ex) { LastError = ex.Message; }
            return list;
        }

        public async Task<bool> UpdateSubCategoryAsync(MSubCategory c)
        {
            try
            {
                var body = new { subCategoryName = c.SubCategoryName, categoryId = c.CategoryId, userName = "ADMIN" };
                using var res = await _http.PutAsJsonAsync($"api/SubCategory/Update/{c.Id}", body)
                                           .ConfigureAwait(false);
                return await HandleResult(res).ConfigureAwait(false);
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        public async Task<bool> DeleteSubCategoryAsync(long id)
        {
            try
            {
                using var res = await _http.DeleteAsync($"api/SubCategory/Delete/{id}")
                                           .ConfigureAwait(false);
                return await HandleResult(res).ConfigureAwait(false);
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        /// <summary>Raw list for dropdown filtering by CategoryId.</summary>
        public async Task<List<MSubCategory>> GetSubCategoryListAsync()
        {
            var list = new List<MSubCategory>();
            try
            {
                var items = await FetchAll("api/SubCategory/GetAll").ConfigureAwait(false);
                foreach (var d in items)
                {
                    list.Add(new MSubCategory
                    {
                        Id = d.Id,
                        SubCategoryName = d.SubCategoryName ?? "",
                        CategoryId = d.CategoryId
                    });
                }
            }
            catch (Exception ex) { LastError = ex.Message; }
            return list;
        }

        /// <summary>Sub-categories of one category (uses the API's GetByCategory endpoint).</summary>
        public async Task<List<MSubCategory>> GetSubCategoryByCategoryAsync(long categoryId)
        {
            var list = new List<MSubCategory>();
            try
            {
                var items = await FetchAll($"api/SubCategory/GetByCategory/{categoryId}").ConfigureAwait(false);
                foreach (var d in items)
                {
                    list.Add(new MSubCategory
                    {
                        Id = d.Id,
                        SubCategoryName = d.SubCategoryName ?? "",
                        CategoryId = d.CategoryId
                    });
                }
            }
            catch (Exception ex) { LastError = ex.Message; }
            return list;
        }

        // ───────────── sync wrappers (same signatures as before, so existing callers still compile) ─────────────
        // Task.Run avoids UI-thread deadlocks. Prefer the Async versions in new code.

        public bool InsertSubCategory(MSubCategory c) => Task.Run(() => InsertSubCategoryAsync(c)).GetAwaiter().GetResult();
        public List<SubCategoryDisplayModel> GetSubCategory() => Task.Run(() => GetSubCategoryAsync()).GetAwaiter().GetResult();
        public bool UpdateSubCategory(MSubCategory c) => Task.Run(() => UpdateSubCategoryAsync(c)).GetAwaiter().GetResult();
        public bool DeleteSubCategory(long id) => Task.Run(() => DeleteSubCategoryAsync(id)).GetAwaiter().GetResult();
        public List<MSubCategory> GetSubCategoryList() => Task.Run(() => GetSubCategoryListAsync()).GetAwaiter().GetResult();
        public List<MSubCategory> GetSubCategoryByCategory(long categoryId) => Task.Run(() => GetSubCategoryByCategoryAsync(categoryId)).GetAwaiter().GetResult();

        // ───────────── helpers ─────────────

        private async Task<List<SubCategoryDto>> FetchAll(string url)
        {
            using var res = await _http.GetAsync(url).ConfigureAwait(false);
            if (!await HandleResult(res).ConfigureAwait(false))
                return new List<SubCategoryDto>();

            var json = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
            var data = JsonSerializer.Deserialize<GetAllResponse>(json, _json);
            return data?.SubCategories ?? new List<SubCategoryDto>();
        }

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

        // Matches: { "count": 2, "subCategories": [ { "id":1, "subCategoryName":"Polo", "categoryId":1, "categoryName":"Shirts", ... } ] }
        private class GetAllResponse
        {
            public int Count { get; set; }
            public List<SubCategoryDto> SubCategories { get; set; } = new();
        }

        private class SubCategoryDto
        {
            public long Id { get; set; }
            public string? SubCategoryName { get; set; }
            public long CategoryId { get; set; }
            public string? CategoryName { get; set; }
        }
    }
}