using MyWPFCRUDApp.Models;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

namespace MyWPFCRUDApp.Services
{
    /// <summary>
    /// Stock operations through the API (api/StockOps). Public method signatures
    /// are unchanged from the old MySQL version, so view-models need no edits.
    /// All HTTP knowledge (URL, JSON, errors, auth) lives in this class only. The other
    /// stock services (transfers, locations, dispatch bill) call StockService.Send.
    ///
    /// Removed on purpose: Map() and Apply(). They only existed to run SQL; the
    /// server now does all stock changes inside one transaction. If another file
    /// still calls StockService.Apply, it must call an API endpoint instead.
    /// The Db and Rd helper classes are no longer needed by this file; delete
    /// them once nothing else in the project uses them.
    /// </summary>
    public static class StockService
    {
        // ── API configuration (change here only) ───────────────────────────
        // Same value as PurchaseReturnService.BaseUrl.
        private const string BaseUrl = "https://gripstyleapi.runasp.net/";
        private const string Route = "api/StockOps";

        private static string? _token;                       // set after login if the API uses JWT
        public static void SetAuthToken(string? token) => _token = token;

        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
        private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

        private class ProductDto
        {
            public long Id { get; set; }
            public string? Name { get; set; }
        }

        // ══════════════════════ Public API (unchanged signatures) ═════════

        public static (long Id, string Name)? FindProduct(string barcode)
        {
            var bc = barcode?.Trim();
            if (string.IsNullOrEmpty(bc)) return null;

            var p = Send<ProductDto>(HttpMethod.Get,
                $"{Route}/products/by-barcode/{Uri.EscapeDataString(bc)}", nullOn404: true);

            return p == null ? ((long, string)?)null : (p.Id, p.Name ?? "");
        }

        public static decimal GetQuantity(string locType, long locId, string barcode) =>
            Send<decimal>(HttpMethod.Get,
                $"{Route}/quantity" + Qs(("type", locType), ("locationId", locId.ToString()), ("barcode", barcode)));

        public static List<StockRow> GetStock(string locType, long? locId, string search) =>
            Send<List<StockRow>>(HttpMethod.Get,
                $"{Route}/stock" + Qs(("type", locType), ("locationId", locId?.ToString()), ("search", search?.Trim())))
            ?? new List<StockRow>();

        /// <summary>
        /// Manual posting into a godown (opening stock or a reasoned adjustment).
        /// Positive = in, negative = out (adjustment only). The server validates
        /// and returns readable errors, which surface here as InvalidOperationException.
        /// </summary>
        public static void PostGodownStock(long godownId, string barcode, decimal qty,
            string movement, string reason, string user)
        {
            Send<object>(HttpMethod.Post, $"{Route}/godown/post", new
            {
                godownId,
                barcode = barcode?.Trim(),
                quantity = qty,
                movement,
                reason,
                user
            });
        }

        public static List<LedgerRow> GetLedger(string locType, long? locId, string barcode) =>
            Send<List<LedgerRow>>(HttpMethod.Get,
                $"{Route}/ledger" + Qs(("type", locType), ("locationId", locId?.ToString()), ("barcode", barcode?.Trim())))
            ?? new List<LedgerRow>();

        // ══════════════════════ HTTP plumbing (private) ═══════════════════
        // Sync on purpose so existing view-models keep working. ConfigureAwait(false)
        // avoids UI-thread deadlocks.

        internal static string Qs(params (string Key, string? Value)[] items)
        {
            var parts = new List<string>();
            foreach (var (k, v) in items)
                if (!string.IsNullOrEmpty(v))
                    parts.Add($"{k}={Uri.EscapeDataString(v)}");
            return parts.Count == 0 ? "" : "?" + string.Join("&", parts);
        }

        // internal: StockTransferService, LocationService and DispatchBillService reuse this one client.
        internal static T? Send<T>(HttpMethod method, string path, object? body = null, bool nullOn404 = false) =>
            SendAsync<T>(method, path, body, nullOn404).GetAwaiter().GetResult();

        private static async Task<T?> SendAsync<T>(HttpMethod method, string path, object? body, bool nullOn404)
        {
            using var req = new HttpRequestMessage(method, new Uri(new Uri(BaseUrl), path));
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            if (!string.IsNullOrEmpty(_token))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            if (body != null)
                req.Content = JsonContent.Create(body, options: JsonOpts);

            HttpResponseMessage resp;
            try { resp = await Http.SendAsync(req).ConfigureAwait(false); }
            catch (TaskCanceledException)
            {
                throw new InvalidOperationException("The server did not respond in time. Please try again.");
            }
            catch (HttpRequestException ex)
            {
                throw new InvalidOperationException(
                    "Cannot reach the server. Check your internet connection.\n" + ex.Message);
            }

            using (resp)
            {
                if (nullOn404 && resp.StatusCode == HttpStatusCode.NotFound)
                    return default;

                if (!resp.IsSuccessStatusCode)
                {
                    string raw = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    throw new InvalidOperationException(ExtractError(raw, resp));
                }

                return await resp.Content.ReadFromJsonAsync<T>(JsonOpts).ConfigureAwait(false);
            }
        }

        // Handles: {"error": "..."}, ProblemDetails {"title"/"detail"}, "plain string", or empty.
        private static string ExtractError(string raw, HttpResponseMessage resp)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return resp.ReasonPhrase ?? "Request failed";

            try
            {
                using var doc = JsonDocument.Parse(raw);
                var root = doc.RootElement;

                if (root.ValueKind == JsonValueKind.String)
                    return root.GetString() ?? raw;

                if (root.ValueKind == JsonValueKind.Object)
                {
                    foreach (var name in new[] { "error", "detail", "title", "message" })
                    {
                        if (root.TryGetProperty(name, out var p) &&
                            p.ValueKind == JsonValueKind.String &&
                            !string.IsNullOrWhiteSpace(p.GetString()))
                            return p.GetString()!;
                    }
                }
            }
            catch (JsonException) { /* not JSON - use the raw text */ }

            return raw.Trim().Trim('"');
        }
    }
}