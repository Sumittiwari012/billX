using MyWPFCRUDApp.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using WPFCRUDApp.Models;

namespace MyWPFCRUDApp.Services
{
    /// <summary>
    /// Returned by Add / Update / Delete. The server has already adjusted the
    /// supplier balance in the same transaction.
    /// </summary>
    public class SaveReturnResult
    {
        public long Id { get; set; }
        public string ReturnInvoiceNumber { get; set; } = "";
        public decimal TotalAmount { get; set; }
        public decimal SupplierBalance { get; set; }
    }

    /// <summary>
    /// All API knowledge (URL, routes, HTTP, JSON, DTOs, auth) lives in this
    /// class only. View-models just call the methods and use the app's own models.
    /// </summary>
    public class PurchaseReturnService
    {
        // ── API configuration (change here only) ───────────────────────────
        // Live API on MonsterASP. For local testing, switch to "https://localhost:7001/".
        private const string BaseUrl = "https://gripstyleapi.runasp.net/";
        private const string ReturnRoute = "api/PurchaseReturn";
        private const string ProductRoute = "api/ProductsLookup";
        private const string PurchaseRoute = "api/PurchaseLookup";
        private const string SupplierRoute = "api/Supplier";

        private static string? _token;                       // set after login if the API uses JWT
        public static void SetAuthToken(string? token) => _token = token;

        // 60s: a free-hosted app that was idle can be slow on its first request.
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
        private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

        // ── Wire DTOs (private - nothing outside this class sees them) ─────
        private class DetailDto
        {
            public long ProductId { get; set; }
            public string? ProductName { get; set; }
            public string? Barcode { get; set; }
            public double Quantity { get; set; }
            public decimal PurchasePrice { get; set; }
            public string? Batch { get; set; }
            public DateTime? MfgDate { get; set; }
            public DateTime? ExpDate { get; set; }
            public string? Reason { get; set; }
        }

        private class ReturnDto
        {
            public long Id { get; set; }
            public string ReturnInvoiceNumber { get; set; } = "";
            public string? InvoiceNumber { get; set; }
            public long SupplierId { get; set; }
            public string? SupplierName { get; set; }
            public DateTime ReturnDate { get; set; }
            public decimal TotalAmount { get; set; }
            public string? Remarks { get; set; }
            public List<DetailDto> Details { get; set; } = new();
        }

        // Matches GET /api/Supplier/GetAll response: { count, suppliers: [...] }.
        private class SupplierListResponse
        {
            public int Count { get; set; }
            public List<MSupplier> Suppliers { get; set; } = new();
        }

        // Matches POST /api/Supplier/RecalculateBalance/{id}: { supplierId, balance }.
        private class SupplierBalanceResponse
        {
            public long SupplierId { get; set; }
            public decimal Balance { get; set; }
        }

        // ══════════════════════ Purchase returns ══════════════════════════

        public string GetNextReturnNumber() =>
            Send<string>(HttpMethod.Get, $"{ReturnRoute}/next-number") ?? "";

        public SaveReturnResult AddReturn(MPurchaseReturnMaster ret)
        {
            if (ret?.MPurchaseReturnDetail == null) throw new ArgumentException("Return has no lines.");
            return Send<SaveReturnResult>(HttpMethod.Post, ReturnRoute, ToDto(ret))
                   ?? throw new InvalidOperationException("Empty response from server.");
        }

        public SaveReturnResult UpdateReturn(long masterId, MPurchaseReturnMaster ret)
        {
            if (ret?.MPurchaseReturnDetail == null) throw new ArgumentException("Return has no lines.");
            return Send<SaveReturnResult>(HttpMethod.Put, $"{ReturnRoute}/{masterId}", ToDto(ret))
                   ?? throw new InvalidOperationException("Empty response from server.");
        }

        public SaveReturnResult DeleteReturn(long masterId) =>
            Send<SaveReturnResult>(HttpMethod.Delete, $"{ReturnRoute}/{masterId}")
            ?? throw new InvalidOperationException("Empty response from server.");

        public List<MPurchaseReturnMaster> GetFilteredReturns(
            long? supplierId = null, string? returnInvoiceNumber = null,
            DateTime? fromDate = null, DateTime? toDate = null)
        {
            var qs = new List<string>();
            if (supplierId.HasValue) qs.Add($"supplierId={supplierId.Value}");
            if (!string.IsNullOrWhiteSpace(returnInvoiceNumber))
                qs.Add($"returnInvoiceNumber={Uri.EscapeDataString(returnInvoiceNumber)}");
            if (fromDate.HasValue) qs.Add($"fromDate={fromDate.Value:yyyy-MM-dd}");
            if (toDate.HasValue) qs.Add($"toDate={toDate.Value:yyyy-MM-dd}");

            string url = qs.Count == 0 ? ReturnRoute : $"{ReturnRoute}?{string.Join("&", qs)}";
            var dtos = Send<List<ReturnDto>>(HttpMethod.Get, url) ?? new List<ReturnDto>();
            return dtos.Select(FromDto).ToList();
        }

        // key = "supplierId|INVOICE|productId" (same as ReturnBillMatcher.ReturnedKey)
        public Dictionary<string, double> GetReturnedQuantities(long? excludeReturnId = null)
        {
            string url = $"{ReturnRoute}/returned-quantities" +
                         (excludeReturnId.HasValue ? $"?excludeReturnId={excludeReturnId.Value}" : "");
            return Send<Dictionary<string, double>>(HttpMethod.Get, url) ?? new Dictionary<string, double>();
        }

        // ══════════════════════ Lookups used by the Return screen ═════════

        public string? GetProductNameByBarcode(string barcode) =>
            Send<string>(HttpMethod.Get,
                $"{ProductRoute}/name-by-barcode/{Uri.EscapeDataString(barcode)}", nullOn404: true);

        /// <summary>Purchase invoices with their lines (replaces PurchaseService.GetFilteredPurchases).</summary>
        public List<MPurchaseMaster> GetPurchasesWithDetails(long? supplierId = null)
        {
            string url = $"{PurchaseRoute}/with-details" +
                         (supplierId.HasValue ? $"?supplierId={supplierId.Value}" : "");
            return Send<List<MPurchaseMaster>>(HttpMethod.Get, url) ?? new List<MPurchaseMaster>();
        }

        public List<MSupplier> GetAllSuppliers()
        {
            var response = Send<SupplierListResponse>(
                HttpMethod.Get,
                $"{SupplierRoute}/GetAll");

            return response?.Suppliers ?? new List<MSupplier>();
        }

        public decimal RecalculateSupplierBalance(long supplierId)
        {
            var response = Send<SupplierBalanceResponse>(
                HttpMethod.Post,
                $"{SupplierRoute}/RecalculateBalance/{supplierId}");

            return response?.Balance ?? 0m;
        }

        // ══════════════════════ Mapping ═══════════════════════════════════

        private static ReturnDto ToDto(MPurchaseReturnMaster m) => new()
        {
            Id = m.Id,
            ReturnInvoiceNumber = m.ReturnInvoiceNumber,
            InvoiceNumber = m.InvoiceNumber,
            SupplierId = m.SupplierId,
            ReturnDate = m.ReturnDate,
            TotalAmount = m.TotalAmount,
            Remarks = m.Remarks,
            Details = m.MPurchaseReturnDetail.Select(d => new DetailDto
            {
                ProductId = d.ProductId,
                Quantity = d.Quantity,
                PurchasePrice = d.PurchasePrice,
                Batch = d.Batch,
                MfgDate = d.MfgDate,
                ExpDate = d.ExpDate,
                Reason = d.Reason
            }).ToList()
        };

        private static MPurchaseReturnMaster FromDto(ReturnDto d)
        {
            var m = new MPurchaseReturnMaster
            {
                Id = d.Id,
                ReturnInvoiceNumber = d.ReturnInvoiceNumber,
                InvoiceNumber = d.InvoiceNumber ?? "",
                SupplierId = d.SupplierId,
                SupplierName = d.SupplierName,
                ReturnDate = d.ReturnDate,
                TotalAmount = d.TotalAmount,
                Remarks = d.Remarks
            };
            foreach (var x in d.Details)
                m.MPurchaseReturnDetail.Add(new MPurchaseReturnDetail
                {
                    ProductId = x.ProductId,
                    ProductName = x.ProductName,
                    Barcode = x.Barcode,
                    Quantity = x.Quantity,
                    PurchasePrice = x.PurchasePrice,
                    Batch = x.Batch,
                    MfgDate = x.MfgDate,
                    ExpDate = x.ExpDate,
                    Reason = x.Reason
                });
            return m;
        }

        // ══════════════════════ HTTP plumbing (private) ═══════════════════
        // Sync on purpose so existing view-models keep working. ConfigureAwait(false)
        // avoids UI-thread deadlocks.

        private static T? Send<T>(HttpMethod method, string path, object? body = null, bool nullOn404 = false) =>
            SendAsync<T>(method, path, body, nullOn404).GetAwaiter().GetResult();

        private static async Task<T?> SendAsync<T>(HttpMethod method, string path, object? body, bool nullOn404)
        {
            using var req = new HttpRequestMessage(method, new Uri(new Uri(BaseUrl), path));

            // Ask for JSON so plain-string endpoints (next-number, name-by-barcode)
            // come back as JSON and ReadFromJsonAsync<string> works.
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            if (!string.IsNullOrEmpty(_token))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            if (body != null)
                req.Content = JsonContent.Create(body, options: JsonOpts);

            HttpResponseMessage resp;
            try
            {
                resp = await Http.SendAsync(req).ConfigureAwait(false);
            }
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

        // Turns the server's error body into a readable message.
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
            catch (JsonException)
            {
                // not JSON - fall through to the raw text
            }

            return raw.Trim().Trim('"');
        }
    }
}

/* ═══════════════════════════════════════════════════════════════════════════
   ReturnViewModel / ReturnScanViewModel changes (they only call _returnService)
   ═══════════════════════════════════════════════════════════════════════════

   1) InitializeData():
        try { nextNumber = _returnService.GetNextReturnNumber(); } catch { }

   2) SaveReturn(): replace the "bool success..." block, the "if (!success)"
      block and the "Supplier balance adjustment" block with:

        SaveReturnResult result;
        try
        {
            result = _editingMasterId > 0
                ? _returnService.UpdateReturn(_editingMasterId, master)
                : _returnService.AddReturn(master);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to save return:\n\n{ex.Message}", "Save Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        SupplierBalance = result.SupplierBalance;
        SelectedSupplier.CurrentBalance = result.SupplierBalance;
        _originalReturnTotal = master.TotalAmount;
        _returnSaved = true;
        OnPropertyChanged(nameof(ProjectedBalance));

   3) DeleteReturn(): replace "bool deleted ... AdjustSupplierBalance" with:

        SaveReturnResult res;
        try { res = _returnService.DeleteReturn(id); }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to delete return:\n\n{ex.Message}", "Delete Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        if (SelectedSupplier != null && SelectedSupplier.Id == supplierId)
        {
            SupplierBalance = res.SupplierBalance;
            SelectedSupplier.CurrentBalance = res.SupplierBalance;
        }

   4) Swap the other service calls (then _supplierService / _purchaseService
      are no longer needed on this screen):
        _supplierService.GetAllSuppliers()                       -> _returnService.GetAllSuppliers()
        _supplierService.RecalculateAndUpdateSupplierBalance(id) -> _returnService.RecalculateSupplierBalance(id)
        _purchaseService.GetFilteredPurchases()                  -> _returnService.GetPurchasesWithDetails()
      In LoadSupplierData pass the supplier id and drop the .Where(...):
        _returnService.GetPurchasesWithDetails(supplierId)
      In ReturnScanViewModel: _purchases ??= _returnService.GetPurchasesWithDetails();
   ═══════════════════════════════════════════════════════════════════════════ */