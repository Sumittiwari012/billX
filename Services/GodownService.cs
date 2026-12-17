using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using MyWPFCRUDApp.Models;

namespace MyWPFCRUDApp.Services
{
    /// <summary>Thrown when the API returns a non-success status. Message is safe to show to the user.</summary>
    public class ApiException : Exception
    {
        public HttpStatusCode StatusCode { get; }

        public ApiException(HttpStatusCode statusCode, string message) : base(message)
        {
            StatusCode = statusCode;
        }
    }

    public class GodownStock
    {
        public long Id { get; set; }
        public long GodownId { get; set; }
        public long? ProductId { get; set; }
        public string Barcode { get; set; } = string.Empty;
        public long Quantity { get; set; }
    }

    public class GodownStoreInfo
    {
        public long Id { get; set; }
        public string StoreName { get; set; } = string.Empty;
        public bool IsActive { get; set; }
    }

    public static class GodownService
    {
        // TODO: read the base URL from appsettings.json / App.config instead of hardcoding
        private const string BaseUrl = "https://gripstyleapi.runasp.net/";
        private const string Route = "api/godowns";

        private static readonly HttpClient _http = new()
        {
            BaseAddress = new Uri(BaseUrl),
            Timeout = TimeSpan.FromSeconds(30)
        };

        // Call once after login when you add JWT auth: GodownService.SetToken(token);
        public static void SetToken(string? token)
        {
            _http.DefaultRequestHeaders.Authorization = string.IsNullOrEmpty(token)
                ? null
                : new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        }

        // GET api/godowns   (was: SELECT ... ORDER BY GodownName)
        public static async Task<List<Godown>> GetAllAsync(bool activeOnly = false, string? search = null)
        {
            var url = $"{Route}?activeOnly={activeOnly.ToString().ToLower()}";
            if (!string.IsNullOrWhiteSpace(search))
                url += $"&search={Uri.EscapeDataString(search)}";

            var res = await _http.GetAsync(url);
            await EnsureSuccessAsync(res);
            return await res.Content.ReadFromJsonAsync<List<Godown>>() ?? new();
        }

        // GET api/godowns/{id}
        public static async Task<Godown?> GetByIdAsync(long id)
        {
            var res = await _http.GetAsync($"{Route}/{id}");
            if (res.StatusCode == HttpStatusCode.NotFound) return null;
            await EnsureSuccessAsync(res);
            return await res.Content.ReadFromJsonAsync<Godown>();
        }

        // POST api/godowns   (was: INSERT ... SELECT LAST_INSERT_ID())
        public static async Task<long> InsertAsync(Godown g)
        {
            var res = await _http.PostAsJsonAsync(Route, new
            {
                g.GodownName,
                g.Address,
                g.IsActive
            });
            await EnsureSuccessAsync(res);

            var created = await res.Content.ReadFromJsonAsync<Godown>();
            return created!.Id;
        }

        // PUT api/godowns/{id}   (was: UPDATE ... WHERE Id=@id)
        public static async Task UpdateAsync(Godown g)
        {
            var res = await _http.PutAsJsonAsync($"{Route}/{g.Id}", new
            {
                g.GodownName,
                g.Address,
                g.IsActive
            });
            await EnsureSuccessAsync(res);
        }

        // PATCH api/godowns/{id}/active?value=true|false
        public static async Task SetActiveAsync(long id, bool isActive)
        {
            var req = new HttpRequestMessage(
                HttpMethod.Patch, $"{Route}/{id}/active?value={isActive.ToString().ToLower()}");
            var res = await _http.SendAsync(req);
            await EnsureSuccessAsync(res);
        }

        // DELETE api/godowns/{id}
        // Throws ApiException (409) if the godown still has stock or linked stores.
        public static async Task DeleteAsync(long id)
        {
            var res = await _http.DeleteAsync($"{Route}/{id}");
            await EnsureSuccessAsync(res);
        }

        // GET api/godowns/{id}/stock
        public static async Task<List<GodownStock>> GetStockAsync(
            long godownId, string? search = null, bool inStockOnly = false)
        {
            var url = $"{Route}/{godownId}/stock?inStockOnly={inStockOnly.ToString().ToLower()}";
            if (!string.IsNullOrWhiteSpace(search))
                url += $"&search={Uri.EscapeDataString(search)}";

            var res = await _http.GetAsync(url);
            await EnsureSuccessAsync(res);
            return await res.Content.ReadFromJsonAsync<List<GodownStock>>() ?? new();
        }

        // GET api/godowns/{id}/stores
        public static async Task<List<GodownStoreInfo>> GetStoresAsync(long godownId)
        {
            var res = await _http.GetAsync($"{Route}/{godownId}/stores");
            await EnsureSuccessAsync(res);
            return await res.Content.ReadFromJsonAsync<List<GodownStoreInfo>>() ?? new();
        }

        // Throws ApiException with a readable message on non-success responses.
        // Understands { "message": "..." } (our 409s) and ASP.NET validation errors (400).
        private static async Task EnsureSuccessAsync(HttpResponseMessage res)
        {
            if (res.IsSuccessStatusCode) return;

            string message = $"Request failed ({(int)res.StatusCode} {res.ReasonPhrase}).";
            bool parsed = false;

            try
            {
                var body = await res.Content.ReadAsStringAsync();
                if (!string.IsNullOrWhiteSpace(body))
                {
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;

                    if (root.ValueKind == JsonValueKind.Object)
                    {
                        if (root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                        {
                            message = m.GetString()!;
                            parsed = true;
                        }
                        else if (root.TryGetProperty("errors", out var errs) && errs.ValueKind == JsonValueKind.Object)
                        {
                            var lines = new List<string>();
                            foreach (var field in errs.EnumerateObject())
                                foreach (var e in field.Value.EnumerateArray())
                                    lines.Add(e.GetString() ?? "");
                            if (lines.Count > 0)
                            {
                                message = string.Join(Environment.NewLine, lines);
                                parsed = true;
                            }
                        }
                    }
                }
            }
            catch
            {
                // body wasn't JSON; keep the default message
            }

            if (!parsed && res.StatusCode == HttpStatusCode.NotFound)
                message = "The record was not found. It may have been deleted by someone else.";

            throw new ApiException(res.StatusCode, message);
        }
    }
}