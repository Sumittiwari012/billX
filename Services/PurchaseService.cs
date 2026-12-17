using MyWPFCRUDApp.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace MyWPFCRUDApp.Services
{
    /// <summary>
    /// Purchase data access. Everything goes through the backend Purchase API
    /// (api/Purchase/...), no direct database access.
    /// The public methods keep the same names, signatures and behaviour as before:
    ///   • AddPurchase / UpdatePurchase / GetPurchaseCount / GetPurchaseGodownId throw on failure
    ///     (the message is the real reason, e.g. "Invoice number MS12 already exists.").
    ///   • DeletePurchase returns (false, 0) on failure.
    ///   • GetPurchasesBySupplier / GetFilteredPurchases return an empty list on failure.
    /// In every failure case LastError holds the reason.
    /// </summary>
    public class PurchaseService
    {
        // ── API settings ────────────────────────────────────────────────────────
        // Same base address ProductService / SupplierService use.
        private const string ApiBaseUrl = "https://gripstyleapi.runasp.net/";

        private static readonly HttpClient Http = new()
        {
            BaseAddress = new Uri(ApiBaseUrl),
            Timeout = TimeSpan.FromSeconds(60)   // a purchase touches many tables, allow a little longer
        };

        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNameCaseInsensitive = true
        };

        // Written to createdBy / modifiedBy by the API.
        public string UserName { get; set; } = "WPFUser";

        // Message from the most recent failed call.
        public string? LastError { get; private set; }

        // ═════════════════════════ API MODELS (private) ═════════════════════════

        // Body for api/Purchase/Create and api/Purchase/Update/{id}
        private class PurchaseApiRequest
        {
            public string InvoiceNumber { get; set; } = "";
            public string? VendorInvoiceNumber { get; set; }
            public long SupplierId { get; set; }
            public DateTime PurchaseDate { get; set; }
            public decimal TotalAmount { get; set; }
            public decimal Discount { get; set; }
            public string? PaymentMode { get; set; }
            public decimal AmountPaid { get; set; }
            public string? Remarks { get; set; }
            public long? GodownId { get; set; }
            public string? UserName { get; set; }
            public List<PurchaseLineApiRequest> Details { get; set; } = new();
        }

        private class PurchaseLineApiRequest
        {
            public long ProductId { get; set; }
            public string? ProductName { get; set; }
            public string? Barcode { get; set; }
            public double Quantity { get; set; }
            public decimal PurchasePrice { get; set; }
            public decimal WholesalePrice { get; set; }
            public decimal MRP { get; set; }
            public decimal Retail { get; set; }
            public decimal AfterTaxation { get; set; }
            public string? Batch { get; set; }
            public DateTime? MfgDate { get; set; }
            public DateTime? ExpDate { get; set; }
            public string? HSNCode { get; set; }
            public string? Size { get; set; }
            public string? Colour { get; set; }
            public decimal CGST { get; set; }
            public decimal SGST { get; set; }
            public decimal IGST { get; set; }
        }

        // Shape returned by Get / BySupplier / Filter (and inside Create / Update responses).
        private class PurchaseApiResponse
        {
            public long Id { get; set; }
            public string InvoiceNumber { get; set; } = "";
            public string? VendorInvoiceNumber { get; set; }
            public long SupplierId { get; set; }
            public string? SupplierName { get; set; }
            public DateTime PurchaseDate { get; set; }
            public decimal TotalAmount { get; set; }
            public decimal Discount { get; set; }
            public string? PaymentMode { get; set; }
            public decimal AmountPaid { get; set; }
            public string? Remarks { get; set; }
            public long? GodownId { get; set; }
            public decimal TotalPaid { get; set; }
            public decimal RemainingAmount { get; set; }
            public List<PurchaseLineApiResponse> Details { get; set; } = new();
        }

        private class PurchaseLineApiResponse
        {
            public long ProductId { get; set; }
            public string? ProductName { get; set; }
            public string? Barcode { get; set; }
            public double Quantity { get; set; }
            public decimal PurchasePrice { get; set; }
            public decimal WholesalePrice { get; set; }
            public decimal MRP { get; set; }
            public decimal Retail { get; set; }
            public decimal AfterTaxation { get; set; }
            public string? Batch { get; set; }
            public DateTime? MfgDate { get; set; }
            public DateTime? ExpDate { get; set; }
            public string? HSNCode { get; set; }
            public string? Size { get; set; }
            public string? Colour { get; set; }
            public decimal CGST { get; set; }
            public decimal SGST { get; set; }
            public decimal IGST { get; set; }
        }

        private class PurchaseListResponse
        {
            public List<PurchaseApiResponse> Purchases { get; set; } = new();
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

            if (!string.IsNullOrWhiteSpace(body) && body.Length <= 300 && !body.TrimStart().StartsWith("<"))
                return body.Trim();

            return $"Request failed ({(int)status} {status}).";
        }

        private static T? Deserialize<T>(string json)
        {
            try { return JsonSerializer.Deserialize<T>(json, JsonOpts); }
            catch { return default; }
        }

        private static bool TryGetLong(string json, string property, out long value)
        {
            value = 0;
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty(property, out var p) &&
                    p.ValueKind == JsonValueKind.Number)
                    return p.TryGetInt64(out value);
            }
            catch { }
            return false;
        }

        // Read that must not silently fail: throws with the real reason unless 404 is allowed.
        private ApiResult ReadOrThrow(string url, bool allowNotFound = false)
        {
            LastError = null;
            var r = Call(HttpMethod.Get, url);

            if (r.Ok || (allowNotFound && r.Status == HttpStatusCode.NotFound))
                return r;

            LastError = r.Error;
            throw new InvalidOperationException(r.Error);
        }

        // ═════════════════════════ MAPPING ═════════════════════════

        private PurchaseApiRequest ToRequest(MPurchaseMaster p, long? godownId) => new()
        {
            InvoiceNumber = p.InvoiceNumber,
            VendorInvoiceNumber = p.VendorInvoiceNumber,
            SupplierId = p.SupplierId,
            PurchaseDate = p.PurchaseDate,
            TotalAmount = p.TotalAmount,
            Discount = p.Discount,
            PaymentMode = p.PaymentMode,
            AmountPaid = p.AmountPaid,
            Remarks = p.Remarks,
            GodownId = godownId,
            UserName = UserName,
            Details = p.MPurchaseDetail.Select(d => new PurchaseLineApiRequest
            {
                ProductId = d.ProductId,
                ProductName = d.ProductName,
                Barcode = d.Barcode,
                Quantity = d.Quantity,
                PurchasePrice = d.PurchasePrice,
                WholesalePrice = d.WholesalePrice,
                MRP = d.MRP,
                Retail = d.Retail,
                AfterTaxation = d.AfterTaxation,
                Batch = d.Batch,
                MfgDate = d.MfgDate,
                ExpDate = d.ExpDate,
                HSNCode = d.HSNCode,
                Size = d.Size,
                Colour = d.Colour,
                CGST = d.CGST,
                SGST = d.SGST,
                IGST = d.IGST
            }).ToList()
        };

        private static MPurchaseMaster ToModel(PurchaseApiResponse r)
        {
            var master = new MPurchaseMaster
            {
                Id = r.Id,
                InvoiceNumber = r.InvoiceNumber ?? "",
                VendorInvoiceNumber = r.VendorInvoiceNumber ?? "",
                SupplierId = r.SupplierId,
                SupplierName = r.SupplierName ?? "",
                PurchaseDate = r.PurchaseDate,
                TotalAmount = r.TotalAmount,
                Discount = r.Discount,
                PaymentMode = r.PaymentMode,
                Remarks = r.Remarks,
                TotalPaid = r.TotalPaid,
                RemainingAmount = r.RemainingAmount
            };

            foreach (var d in r.Details)
            {
                master.Details.Add(new MPurchaseDetail
                {
                    ProductId = d.ProductId,
                    ProductName = d.ProductName ?? "",
                    Barcode = d.Barcode ?? "",
                    Quantity = d.Quantity,
                    PurchasePrice = d.PurchasePrice,
                    WholesalePrice = d.WholesalePrice,
                    MRP = d.MRP,
                    Retail = d.Retail,
                    AfterTaxation = d.AfterTaxation,
                    Batch = d.Batch,
                    MfgDate = d.MfgDate,
                    ExpDate = d.ExpDate,
                    HSNCode = d.HSNCode,
                    Size = d.Size,
                    Colour = d.Colour,
                    CGST = d.CGST,
                    SGST = d.SGST,
                    IGST = d.IGST
                });
            }

            return master;
        }

        // ═════════════════════════ WRITES ═════════════════════════

        /// <summary>
        /// Records a new purchase. For any line where ProductId == 0 (typed name from scan),
        /// the API creates the product (and its stock row) from the Barcode and ProductName on
        /// the line, then stock goes up, in one server-side transaction.
        /// Throws InvalidOperationException (message = reason) on failure.
        /// </summary>
        public bool AddPurchase(MPurchaseMaster purchase, long? godownId = null)
        {
            if (purchase == null || purchase.MPurchaseDetail == null) return false;

            LastError = null;
            var r = Call(HttpMethod.Post, "api/Purchase/Create", ToRequest(purchase, godownId));
            if (!r.Ok)
            {
                LastError = r.Error;
                Console.WriteLine($"[AddPurchase] {r.Error}");
                throw new InvalidOperationException(r.Error);
            }

            return true;
        }

        // ─── UPDATE PURCHASE ───────────────────────────────────────────────────
        // PUT api/Purchase/Update/{id}. Everything except quantity is replaced with what is on
        // the edited invoice; stock moves only by the difference between old and new quantity
        // per barcode (see the API). Throws InvalidOperationException (message = reason).
        public bool UpdatePurchase(long masterId, MPurchaseMaster purchase, long? godownId = null)
        {
            if (purchase == null || purchase.MPurchaseDetail == null) return false;

            LastError = null;
            var r = Call(HttpMethod.Put, $"api/Purchase/Update/{masterId}", ToRequest(purchase, godownId));
            if (!r.Ok)
            {
                LastError = r.Error;
                Console.WriteLine($"[UpdatePurchase] {r.Error}");
                throw new InvalidOperationException(r.Error);
            }

            return true;
        }

        // ─── DELETE PURCHASE ───────────────────────────────────────────────────
        // DELETE api/Purchase/Delete/{id}. Backs this invoice's quantity out of stock and its
        // godown (never zeroing the whole row), removes its batch entry and its payments.
        // Returns (false, 0) on failure; LastError says why (for example when purchase returns
        // have been made against the invoice).
        public (bool Success, long SupplierId) DeletePurchase(long masterId)
        {
            LastError = null;
            var r = Call(HttpMethod.Delete, $"api/Purchase/Delete/{masterId}");
            if (!r.Ok)
            {
                LastError = r.Error;
                Console.WriteLine($"[DeletePurchase] {r.Error}");
                return (false, 0);
            }

            TryGetLong(r.Body, "supplierId", out var supplierId);
            return (true, supplierId);
        }

        // ═════════════════════════ READS ═════════════════════════

        /// <summary>
        /// Returns the total number of purchase invoices saved so far.
        /// Used to auto-generate the next invoice number.
        /// </summary>
        public long GetPurchaseCount()
        {
            var r = ReadOrThrow("api/Purchase/Count");
            return TryGetLong(r.Body, "count", out var count) ? count : 0;
        }

        /// <summary>
        /// Next free invoice numbers from the server (skips numbers already taken).
        /// Optional: the screen can keep using GetPurchaseCount() + 1 as before.
        /// </summary>
        public (string InvoiceNumber, string VendorInvoiceNumber) GetNextInvoiceNumbers()
        {
            var r = ReadOrThrow("api/Purchase/NextInvoiceNumber");
            using var doc = JsonDocument.Parse(r.Body);
            var root = doc.RootElement;
            return (
                root.TryGetProperty("invoiceNumber", out var a) ? a.GetString() ?? "" : "",
                root.TryGetProperty("vendorInvoiceNumber", out var b) ? b.GetString() ?? "" : "");
        }

        /// <summary>Godown an existing invoice was posted to (null = none / older invoice).</summary>
        public long? GetPurchaseGodownId(long masterId)
        {
            var r = ReadOrThrow($"api/Purchase/Get/{masterId}", allowNotFound: true);
            if (r.Status == HttpStatusCode.NotFound) return null;

            return Deserialize<PurchaseApiResponse>(r.Body)?.GodownId;
        }

        /// <summary>
        /// Retrieves purchase history for a specific supplier (newest first), with each invoice's
        /// total paid / remaining amount and its detail lines. Empty list on failure (see LastError).
        /// </summary>
        public List<MPurchaseMaster> GetPurchasesBySupplier(long supplierId)
        {
            LastError = null;
            var r = Call(HttpMethod.Get, $"api/Purchase/BySupplier/{supplierId}");
            if (!r.Ok)
            {
                LastError = r.Error;
                Console.WriteLine($"[GetPurchasesBySupplier] {r.Error}");
                return new List<MPurchaseMaster>();
            }

            return ParseList(r.Body);
        }

        public List<MPurchaseMaster> GetFilteredPurchases(
            long? supplierId = null,
            string invoiceNumber = null,
            DateTime? fromDate = null,
            DateTime? toDate = null)
        {
            var query = new List<string>();
            if (supplierId.HasValue)
                query.Add($"supplierId={supplierId.Value}");
            if (!string.IsNullOrWhiteSpace(invoiceNumber))
                query.Add($"invoiceNumber={Uri.EscapeDataString(invoiceNumber.Trim())}");
            if (fromDate.HasValue)
                query.Add($"from={fromDate.Value:yyyy-MM-dd}");
            if (toDate.HasValue)
                query.Add($"to={toDate.Value:yyyy-MM-dd}");

            var url = "api/Purchase/Filter" + (query.Count > 0 ? "?" + string.Join("&", query) : "");

            LastError = null;
            var r = Call(HttpMethod.Get, url);
            if (!r.Ok)
            {
                LastError = r.Error;
                Console.WriteLine($"[GetFilteredPurchases] {r.Error}");
                return new List<MPurchaseMaster>();
            }

            return ParseList(r.Body);
        }

        private List<MPurchaseMaster> ParseList(string body)
        {
            var resp = Deserialize<PurchaseListResponse>(body);
            if (resp == null)
            {
                LastError = "Unexpected response from the server.";
                return new List<MPurchaseMaster>();
            }

            return resp.Purchases.Select(ToModel).ToList();
        }
    }
}