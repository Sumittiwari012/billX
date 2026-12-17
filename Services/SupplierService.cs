using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using WPFCRUDApp.Models;

namespace MyWPFCRUDApp.Services
{
    /// <summary>
    /// Supplier data access. Everything goes through the backend Supplier API
    /// (api/Supplier/...), no direct database access.
    /// The public methods keep the same names and signatures as before.
    /// </summary>
    public class SupplierService
    {
        // ── API settings ────────────────────────────────────────────────────────
        // Same base address ProductService uses.
        private const string ApiBaseUrl = "https://gripstyleapi.runasp.net/";

        private static readonly HttpClient Http = new()
        {
            BaseAddress = new Uri(ApiBaseUrl),
            Timeout = TimeSpan.FromSeconds(30)
        };

        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNameCaseInsensitive = true
        };

        // Written to createdBy / modifiedBy by the API. Set it to the logged-in user if you have one.
        public string UserName { get; set; } = "ADMIN";

        // Message from the most recent call that failed (InsertSupplier / UpdateSupplier /
        // DeleteSupplier ...), so callers can show the real reason (for example
        // "A supplier with mobile number X already exists." or
        // "Cannot delete this supplier. It has 3 purchase invoices...") instead of a generic one.
        public string? LastError { get; private set; }

        // ═════════════════════════ API MODELS (private) ═════════════════════════

        // Shape returned by api/Supplier/GetAll (inside "suppliers") and api/Supplier/Get/{id}.
        private class SupplierApiDto
        {
            public long Id { get; set; }
            public string SupplierName { get; set; } = "";
            public string? ContactPerson { get; set; }
            public string MobileNumber { get; set; } = "";
            public string? Email { get; set; }
            public string? GSTIN { get; set; }
            public string? Address { get; set; }
            public string? City { get; set; }
            public string? State { get; set; }
            public decimal OpeningBalance { get; set; }
            public decimal CurrentBalance { get; set; }
            public string? AccountNumber { get; set; }
            public string? BankName { get; set; }
            public string? IFSCCode { get; set; }
            public bool IsActive { get; set; }
        }

        private class SupplierListResponse
        {
            public List<SupplierApiDto> Suppliers { get; set; } = new();
        }

        // Body for api/Supplier/Create and api/Supplier/Update/{id}
        private class SupplierApiRequest
        {
            public string? SupplierName { get; set; }
            public string? ContactPerson { get; set; }
            public string? MobileNumber { get; set; }
            public string? Email { get; set; }
            public string? GSTIN { get; set; }
            public string? Address { get; set; }
            public string? City { get; set; }
            public string? State { get; set; }
            public decimal OpeningBalance { get; set; }
            public string? AccountNumber { get; set; }
            public string? BankName { get; set; }
            public string? IFSCCode { get; set; }
            public bool? IsActive { get; set; }
            public string? UserName { get; set; }
        }

        // ═════════════════════════ HTTP HELPERS ═════════════════════════

        private sealed record ApiResult(bool Ok, HttpStatusCode Status, string Body, string? Error);

        // Synchronous wrapper (the rest of the app calls these methods synchronously).
        // Task.Run keeps it safe on the UI thread.
        private ApiResult Call(HttpMethod method, string url, object? body = null)
        {
            try
            {
                return Task.Run(async () =>
                {
                    using var req = new HttpRequestMessage(method, url);
                    if (body != null)
                        req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

                    using var resp = await Http.SendAsync(req).ConfigureAwait(false);
                    var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);

                    return resp.IsSuccessStatusCode
                        ? new ApiResult(true, resp.StatusCode, text, null)
                        : new ApiResult(false, resp.StatusCode, text, ExtractMessage(text, resp.StatusCode));
                }).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                return new ApiResult(false, 0, "", $"Could not reach the server: {ex.Message}");
            }
        }

        // Pulls the "message" the API returns, or the first validation error, or a generic text.
        private static string ExtractMessage(string body, HttpStatusCode status)
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;

                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                        return m.GetString()!;

                    if (root.TryGetProperty("errors", out var errs) && errs.ValueKind == JsonValueKind.Object)
                        foreach (var prop in errs.EnumerateObject())
                            if (prop.Value.ValueKind == JsonValueKind.Array && prop.Value.GetArrayLength() > 0)
                                return prop.Value[0].GetString() ?? $"Invalid value for {prop.Name}.";

                    if (root.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String)
                        return t.GetString()!;
                }
                else if (root.ValueKind == JsonValueKind.String)
                {
                    return root.GetString()!;
                }
            }
            catch { /* not JSON, fall through */ }

            // Plain-text error body (older endpoints return BadRequest("...") as text).
            if (!string.IsNullOrWhiteSpace(body) && body.Length <= 300 && !body.TrimStart().StartsWith("<"))
                return body.Trim();

            return $"Request failed ({(int)status} {status}).";
        }

        private static T? Deserialize<T>(string json)
        {
            try { return JsonSerializer.Deserialize<T>(json, JsonOpts); }
            catch { return default; }
        }

        private static bool TryGetDecimal(string json, string property, out decimal value)
        {
            value = 0;
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty(property, out var p) &&
                    p.ValueKind == JsonValueKind.Number)
                    return p.TryGetDecimal(out value);
            }
            catch { }
            return false;
        }

        // For write calls: clears / sets LastError and returns success.
        private bool Write(HttpMethod method, string url, object? body = null)
        {
            LastError = null;
            var r = Call(method, url, body);
            if (!r.Ok) LastError = r.Error;
            return r.Ok;
        }

        // For read calls that must not silently fail: throws on anything except success.
        private ApiResult ReadOrThrow(string url)
        {
            LastError = null;
            var r = Call(HttpMethod.Get, url);
            if (r.Ok) return r;

            LastError = r.Error;
            throw new InvalidOperationException(r.Error);
        }

        // ═════════════════════════ MAPPING ═════════════════════════

        private static MSupplier ToModel(SupplierApiDto d) => new()
        {
            Id = d.Id,
            SupplierName = d.SupplierName,
            ContactPerson = d.ContactPerson,
            MobileNumber = d.MobileNumber,
            Email = d.Email,
            GSTIN = d.GSTIN,
            Address = d.Address,
            City = d.City,
            State = d.State,
            OpeningBalance = d.OpeningBalance,
            CurrentBalance = d.CurrentBalance,
            AccountNumber = d.AccountNumber,
            BankName = d.BankName,
            IFSCCode = d.IFSCCode,
            IsActive = d.IsActive
        };

        private SupplierApiRequest ToRequest(MSupplier s) => new()
        {
            SupplierName = s.SupplierName,
            ContactPerson = s.ContactPerson,
            MobileNumber = s.MobileNumber,
            Email = s.Email,
            GSTIN = s.GSTIN,
            Address = s.Address,
            City = s.City,
            State = s.State,
            OpeningBalance = s.OpeningBalance,
            AccountNumber = s.AccountNumber,
            BankName = s.BankName,
            IFSCCode = s.IFSCCode,
            IsActive = s.IsActive,
            UserName = UserName
        };

        // ═════════════════════════ CRUD ═════════════════════════

        // ─── INSERT ────────────────────────────────────────────────────────────
        // POST api/Supplier/Create. A new supplier's CurrentBalance starts at its OpeningBalance.
        // On failure LastError holds the reason (duplicate mobile / GSTIN, missing name ...).
        public bool InsertSupplier(MSupplier s)
            => Write(HttpMethod.Post, "api/Supplier/Create", ToRequest(s));

        // ─── GET ALL ───────────────────────────────────────────────────────────
        // GET api/Supplier/GetAll. Throws InvalidOperationException (message = reason)
        // if the server can't be reached or returns an error.
        public List<MSupplier> GetAllSuppliers()
        {
            var r = ReadOrThrow("api/Supplier/GetAll");

            var resp = Deserialize<SupplierListResponse>(r.Body);
            if (resp == null)
            {
                LastError = "Unexpected response from the server.";
                throw new InvalidOperationException(LastError);
            }

            return resp.Suppliers.Select(ToModel).ToList();
        }

        // ─── UPDATE ────────────────────────────────────────────────────────────
        // PUT api/Supplier/Update/{id}. Send the FULL supplier: the API writes every field.
        // NOTE: CurrentBalance is no longer taken from the client. The API keeps it consistent:
        // if OpeningBalance changes, the difference is applied to CurrentBalance. Use
        // AdjustSupplierBalance / RecalculateAndUpdateSupplierBalance to move it otherwise.
        public bool UpdateSupplier(MSupplier s)
            => Write(HttpMethod.Put, $"api/Supplier/Update/{s.Id}", ToRequest(s));

        // ─── DELETE ────────────────────────────────────────────────────────────
        // DELETE api/Supplier/Delete/{id}. Returns false if the supplier has purchase invoices
        // (LastError says so, and suggests marking it inactive instead).
        public bool DeleteSupplier(long id)
            => Write(HttpMethod.Delete, $"api/Supplier/Delete/{id}");

        // ═════════════════════════ BALANCE ═════════════════════════

        // POST api/Supplier/RecalculateBalance/{id}
        // Balance = total of all purchase invoices - total of all payments (opening balance is
        // not included, same as before). Returns the new balance, or 0 on failure (see LastError).
        public decimal RecalculateAndUpdateSupplierBalance(long supplierId)
        {
            LastError = null;
            var r = Call(HttpMethod.Post, $"api/Supplier/RecalculateBalance/{supplierId}");
            if (!r.Ok)
            {
                LastError = r.Error;
                return 0m;
            }

            return TryGetDecimal(r.Body, "balance", out var balance) ? balance : 0m;
        }

        // ══════════════════════════════════════════════════════════════════
        // POST api/Supplier/AdjustBalance/{id}
        // Nudges a supplier's stored CurrentBalance by a signed delta, instead of recomputing it
        // from scratch. Used by PurchaseViewModel.SavePurchase so that editing an invoice's total
        // only moves the wallet by exactly what changed on THIS invoice: a positive delta (total
        // went up) adds to the wallet, a negative delta (total went down) subtracts from it.
        // Returns the resulting balance, or 0 on failure (check LastError).
        // ══════════════════════════════════════════════════════════════════
        public decimal AdjustSupplierBalance(long supplierId, decimal delta)
        {
            LastError = null;
            var r = Call(HttpMethod.Post, $"api/Supplier/AdjustBalance/{supplierId}", new
            {
                Delta = delta,
                UserName = "System"
            });

            if (!r.Ok)
            {
                LastError = r.Error;
                return 0m;
            }

            return TryGetDecimal(r.Body, "balance", out var balance) ? balance : 0m;
        }
    }
}