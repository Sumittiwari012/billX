using MyWPFCRUDApp.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace MyWPFCRUDApp.Services
{
    /// <summary>
    /// Product data access. Everything now goes through the backend Product API
    /// (api/Product/...), no direct database access.
    /// The public methods keep the same names and signatures as before.
    ///
    /// Speed-ups for the product list:
    ///   • Responses are requested compressed (gzip / deflate / brotli). The server must have
    ///     response compression switched on for this to help.
    ///   • GetProductDisplayAsync() loads off the UI thread.
    ///   • GetCachedProductDisplay() returns the last loaded list instantly, so the screen can
    ///     show something at once and then replace it with GetProductDisplayAsync().
    ///   • ProductService.WarmUp() wakes the server in the background (call it at app start).
    /// </summary>
    public class ProductService
    {
        // ── API settings ────────────────────────────────────────────────────────
        // TODO: use the same base address your CategoryService / SubCategoryService use.
        private const string ApiBaseUrl = "https://gripstyleapi.runasp.net/";

        private static readonly HttpClient Http = new(new SocketsHttpHandler
        {
            // Ask for compressed responses and unpack them automatically.
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            // Keep connections alive but re-resolve DNS now and then.
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        })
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

        // Message from the most recent call that failed (InsertProduct / UpdateProduct /
        // DeleteProduct / SavePurchaseBatchOrder / GetProductDisplay ...), so callers can show
        // the real reason (for example "Barcode 'X' already exists.") instead of a generic one.
        public string? LastError { get; private set; }

        // EVERYTHING known about the most recent failed call, ready to show in a dialog or paste into a
        // bug report: request line, HTTP status, the message, all validation errors, the raw server
        // response and the request body that was sent. Null when the last call succeeded.
        public string? LastErrorDetails { get; private set; }

        private void ClearError()
        {
            LastError = null;
            LastErrorDetails = null;
        }

        private void SetError(ApiResult r)
        {
            LastError = r.Error;
            LastErrorDetails = r.Details ?? r.Error;
            Debug.WriteLine("[ProductService] FAILED" + Environment.NewLine + LastErrorDetails);
        }

        private static string Truncate(string? text, int max) =>
            string.IsNullOrEmpty(text) ? "" : (text.Length <= max ? text : text.Substring(0, max) + " ... [truncated]");

        // While you are tracking down save problems: when true, any failed WRITE (insert / update /
        // delete / discount / stock change) pops up a dialog with LastErrorDetails, no matter what
        // the calling screen does with the result. Set to false once the screens show LastError
        // themselves. (Press Ctrl+C on the dialog to copy its text.)
        public static bool ShowErrorDialogOnFailure { get; set; } = true;

        private void ShowFailureDialog()
        {
            if (!ShowErrorDialogOnFailure || string.IsNullOrEmpty(LastErrorDetails)) return;

            try
            {
                var app = System.Windows.Application.Current;
                if (app == null) return;

                var text = LastErrorDetails!;
                void Show() => System.Windows.MessageBox.Show(
                    text, "Product API error", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);

                if (app.Dispatcher.CheckAccess()) Show();
                else app.Dispatcher.Invoke(Show);
            }
            catch { /* never let diagnostics break the app */ }
        }

        private static string BuildDetails(
            HttpMethod method, string url, object? body, HttpStatusCode? status,
            string? responseBody, string? message, Exception? ex = null)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Request : {method} {url}");
            sb.AppendLine(status.HasValue ? $"Status  : {(int)status.Value} {status.Value}" : "Status  : no response from the server");

            if (!string.IsNullOrWhiteSpace(message))
            {
                sb.AppendLine("Message :");
                sb.AppendLine(message);
            }

            if (ex != null)
            {
                sb.AppendLine("Exception chain:");
                for (var e = ex; e != null; e = e.InnerException)
                    sb.AppendLine($"  {e.GetType().Name}: {e.Message}");
            }

            if (!string.IsNullOrWhiteSpace(responseBody))
            {
                sb.AppendLine("Server response:");
                sb.AppendLine(Truncate(responseBody, 4000));
            }

            if (body != null)
            {
                string sent;
                try { sent = JsonSerializer.Serialize(body); } catch { sent = "(could not serialize)"; }
                sb.AppendLine("Request body:");
                sb.AppendLine(Truncate(sent, 4000));
            }

            return sb.ToString().TrimEnd();
        }

        // ═════════════════════════ CACHE / WARM-UP ═════════════════════════

        // Last successfully loaded product list (shared by every ProductService instance).
        private static readonly object CacheLock = new();
        private static List<ProductApiDto>? _cachedProducts;
        private static DateTime _cachedAtUtc;

        /// <summary>When the cached list was loaded (UTC), or null if there is none.</summary>
        public static DateTime? CachedAtUtc
        {
            get { lock (CacheLock) return _cachedProducts == null ? null : _cachedAtUtc; }
        }

        /// <summary>Throws the cached list away, so the next load always goes to the server.</summary>
        public static void InvalidateProductCache()
        {
            lock (CacheLock) _cachedProducts = null;
        }

        private static void StoreCache(List<ProductApiDto> products)
        {
            lock (CacheLock)
            {
                _cachedProducts = products;
                _cachedAtUtc = DateTime.UtcNow;
            }
        }

        /// <summary>
        /// Fire-and-forget request that wakes a sleeping host and opens the connection, so the
        /// first real call (for example opening the Products screen) is not the slow one.
        /// Call once at app start. Never throws.
        /// </summary>
        public static void WarmUp()
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    using var resp = await Http.GetAsync("api/Product/Count").ConfigureAwait(false);
                }
                catch { /* warm-up only: ignore */ }
            });
        }

        // ═════════════════════════ DISPLAY MODELS ═════════════════════════

        public class ProductDisplayModel : INotifyPropertyChanged
        {
            public long Id { get; set; }
            public string? ProductCode { get; set; }
            public string ProductName { get; set; }
            public string Barcode { get; set; }

            // Category
            public long CategoryId { get; set; }
            public string CategoryName { get; set; }

            // SubCategory
            public long SubCategoryId { get; set; }
            public string SubCategoryName { get; set; }

            // Unit
            public long UnitId { get; set; }
            public string UnitName { get; set; }

            // Stock
            public long Quantity { get; set; }

            // ObservableCollection so the Purchase History overlay updates live
            // when the batches are re-sorted.
            public ObservableCollection<PurchaseBatchDisplay> PurchaseBatches { get; set; } = new();

            // Moves items in place so the UI updates without rebinding.
            public void ApplyBatchOrder(IList<PurchaseBatchDisplay> order)
            {
                for (int i = 0; i < order.Count; i++)
                {
                    int cur = PurchaseBatches.IndexOf(order[i]);
                    if (cur >= 0 && cur != i) PurchaseBatches.Move(cur, i);
                }
            }

            // Sorts PurchaseBatches by one field. Rows with no value for the
            // chosen field always sink to the bottom, ascending or descending.
            public void SortPurchaseBatches(string key, bool descending)
            {
                var items = PurchaseBatches.ToList();

                List<PurchaseBatchDisplay> Sort<TKey>(
                    Func<PurchaseBatchDisplay, bool> hasValue,
                    Func<PurchaseBatchDisplay, TKey> selector,
                    IComparer<TKey>? comparer = null)
                {
                    var present = items.Where(hasValue);
                    var ordered = descending
                        ? present.OrderByDescending(selector, comparer)
                        : present.OrderBy(selector, comparer);
                    return ordered.Concat(items.Where(b => !hasValue(b))).ToList();
                }

                List<PurchaseBatchDisplay>? sorted = key switch
                {
                    "InvoiceNumber" => Sort<string>(b => !string.IsNullOrWhiteSpace(b.InvoiceNumber), b => b.InvoiceNumber!, StringComparer.OrdinalIgnoreCase),
                    "SupplierName" => Sort<string>(b => !string.IsNullOrWhiteSpace(b.SupplierName), b => b.SupplierName!, StringComparer.OrdinalIgnoreCase),
                    "Batch" => Sort<string>(b => !string.IsNullOrWhiteSpace(b.Batch), b => b.Batch!, StringComparer.OrdinalIgnoreCase),
                    "Quantity" => Sort<double>(_ => true, b => b.Quantity),
                    "PurchasePrice" => Sort<decimal>(_ => true, b => b.PurchasePrice),
                    "MfgDate" => Sort<DateTime>(b => b.MfgDate.HasValue, b => b.MfgDate!.Value),
                    "ExpDate" => Sort<DateTime>(b => b.ExpDate.HasValue, b => b.ExpDate!.Value),
                    _ => null
                };

                if (sorted != null) ApplyBatchOrder(sorted);
            }

            // Pricing
            public decimal PurchasePrice { get; set; }
            public decimal RetailSalePrice { get; set; }
            public decimal WholesalePrice { get; set; }
            public decimal MRP { get; set; }
            public double DiscountPercentage { get; set; }
            public double CGST { get; set; }
            public double SGST { get; set; }
            public double IGST { get; set; }
            public double CESS { get; set; }

            // Details
            public string? HSNCode { get; set; }
            public string? PartGroup { get; set; }
            public string? Description { get; set; }

            // Inventory
            public string? Godown { get; set; }
            public long? Rack { get; set; }
            public double? OpeningStock { get; set; }
            public string? Batch { get; set; }
            public DateTime? MfgDate { get; set; }
            public DateTime? ExpDate { get; set; }

            // Attributes
            public string? Size { get; set; }
            public string? Colour { get; set; }
            public string? IMEI1 { get; set; }
            public string? IMEI2 { get; set; }

            // ── Multi-select checkbox state ──────────────────────────────────────
            private bool _isSelected;
            public bool IsSelected
            {
                get => _isSelected;
                set
                {
                    if (_isSelected != value)
                    {
                        _isSelected = value;
                        OnPropertyChanged();
                    }
                }
            }

            public event PropertyChangedEventHandler? PropertyChanged;
            protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
                => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        // Wraps a PurchaseBatch entry for display in the UI. Kept separate from
        // PurchaseBatch itself so display-only properties never get re-serialized
        // back into the ProductQuantity.PurchaseQuantity JSON.
        public class PurchaseBatchDisplay
        {
            // The original entry — this is what gets serialized back on Save Order,
            // so no JSON fields are lost in the round trip.
            public PurchaseBatch Source { get; set; } = null!;

            public string? InvoiceNumber { get; set; }
            public string? SupplierName { get; set; }
            public decimal PurchasePrice { get; set; }
            public double Quantity { get; set; }
            public string? Batch { get; set; }
            public DateTime? MfgDate { get; set; }
            public DateTime? ExpDate { get; set; }

            public string Display
            {
                get
                {
                    var invPart = string.IsNullOrWhiteSpace(InvoiceNumber) ? "Opening stock" : $"Inv {InvoiceNumber}";
                    var supplierPart = string.IsNullOrWhiteSpace(SupplierName) ? "" : $" · {SupplierName}";
                    return $"{invPart} · {Quantity:0.##} @ ₹{PurchasePrice:0.00}{supplierPart}";
                }
            }
        }

        // ═════════════════════════ API MODELS (private) ═════════════════════════

        // Shape returned by api/Product/GetAll, Get, GetByBarcode, GetByProductCode.
        // Names match the API's camelCase JSON (matching ignores case).
        private class ProductApiDto
        {
            public long Id { get; set; }
            public string? ProductCode { get; set; }
            public string ProductName { get; set; } = "";
            public string Barcode { get; set; } = "";

            public long CategoryId { get; set; }
            public string? CategoryName { get; set; }
            public long SubCategoryId { get; set; }
            public string? SubCategoryName { get; set; }
            public long UnitId { get; set; }
            public string? UnitName { get; set; }

            public string? HSNCode { get; set; }
            public string? PartGroup { get; set; }
            public string? Description { get; set; }

            public decimal PurchasePrice { get; set; }
            public decimal RetailSalePrice { get; set; }
            public decimal WholesalePrice { get; set; }
            public decimal MRP { get; set; }
            public double DiscountPercentage { get; set; }
            public double CGST { get; set; }
            public double SGST { get; set; }
            public double IGST { get; set; }
            public double CESS { get; set; }

            public string? Godown { get; set; }
            public long? Rack { get; set; }
            public double? OpeningStock { get; set; }
            public string? Batch { get; set; }
            public DateTime? MfgDate { get; set; }
            public DateTime? ExpDate { get; set; }

            public string? Size { get; set; }
            public string? Colour { get; set; }
            public string? IMEI1 { get; set; }
            public string? IMEI2 { get; set; }

            // Stock (from ProductQuantity)
            public long Quantity { get; set; }
            public JsonElement PurchaseBatches { get; set; }

            public string? CreatedBy { get; set; }
            public DateTime? CreatedDate { get; set; }
            public string? ModifiedBy { get; set; }
            public DateTime? ModifiedDate { get; set; }
        }

        private class ProductListResponse
        {
            public List<ProductApiDto> Products { get; set; } = new();
        }

        // Body for api/Product/Create and api/Product/Update/{id}
        private class ProductApiRequest
        {
            public string? ProductCode { get; set; }
            public string? ProductName { get; set; }
            public long CategoryId { get; set; }
            public long SubCategoryId { get; set; }
            public string? HSNCode { get; set; }
            public string? PartGroup { get; set; }
            public string? Description { get; set; }
            public decimal RetailSalePrice { get; set; }
            public decimal WholesalePrice { get; set; }
            public double DiscountPercentage { get; set; }
            public double CGST { get; set; }
            public double SGST { get; set; }
            public double IGST { get; set; }
            public double CESS { get; set; }
            public decimal MRP { get; set; }
            public string? Size { get; set; }
            public string? Colour { get; set; }
            public string? Barcode { get; set; }
            public long UnitId { get; set; }
            public decimal PurchasePrice { get; set; }
            public string? Godown { get; set; }
            public long? Rack { get; set; }
            public string? Batch { get; set; }
            public DateTime? MfgDate { get; set; }
            public DateTime? ExpDate { get; set; }
            public string? IMEI1 { get; set; }
            public string? IMEI2 { get; set; }
            public double? OpeningStock { get; set; }
            public string? UserName { get; set; }
        }

        // ═════════════════════════ HTTP HELPERS ═════════════════════════

        private sealed record ApiResult(bool Ok, HttpStatusCode Status, string Body, string? Error, string? Details = null);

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

                    if (resp.IsSuccessStatusCode)
                        return new ApiResult(true, resp.StatusCode, text, null);

                    var message = ExtractMessage(text, resp.StatusCode);
                    return new ApiResult(false, resp.StatusCode, text, message,
                        BuildDetails(method, url, body, resp.StatusCode, text, message));
                }).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                var message = $"Could not reach the server: {ex.Message}";
                return new ApiResult(false, 0, "", message,
                    BuildDetails(method, url, body, null, null, message, ex));
            }
        }

        // Pulls everything useful out of an error response: the "message" (or title / detail / error),
        // then EVERY validation error as "Field: text", one per line. Falls back to a short plain-text
        // body, then to the HTTP status.
        private static string ExtractMessage(string body, HttpStatusCode status)
        {
            var lines = new List<string>();

            try
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;

                if (root.ValueKind == JsonValueKind.Object)
                {
                    foreach (var name in new[] { "message", "title", "detail", "error" })
                    {
                        if (root.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String)
                        {
                            var text = p.GetString();
                            if (!string.IsNullOrWhiteSpace(text) && !lines.Contains(text))
                                lines.Add(text);
                        }
                    }

                    if (root.TryGetProperty("errors", out var errs))
                    {
                        if (errs.ValueKind == JsonValueKind.Object)
                        {
                            foreach (var prop in errs.EnumerateObject())
                            {
                                if (prop.Value.ValueKind == JsonValueKind.Array)
                                    foreach (var item in prop.Value.EnumerateArray())
                                        lines.Add($"{prop.Name}: {item}");
                                else
                                    lines.Add($"{prop.Name}: {prop.Value}");
                            }
                        }
                        else if (errs.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in errs.EnumerateArray())
                                lines.Add(item.ToString());
                        }
                    }
                }
                else if (root.ValueKind == JsonValueKind.String)
                {
                    lines.Add(root.GetString()!);
                }
            }
            catch { /* not JSON */ }

            if (lines.Count > 0)
                return string.Join(Environment.NewLine, lines);

            if (!string.IsNullOrWhiteSpace(body) && body.Length <= 1000 && !body.TrimStart().StartsWith("<"))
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

        private static string? GetString(string json, string property)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty(property, out var p) &&
                    p.ValueKind == JsonValueKind.String)
                    return p.GetString();
            }
            catch { }
            return null;
        }

        // For write calls: clears / sets LastError and returns success.
        // A successful write may change what the list shows, so the cached list is dropped.
        private bool Write(HttpMethod method, string url, object? body = null)
        {
            ClearError();
            var r = Call(method, url, body);

            if (r.Ok) InvalidateProductCache();
            else
            {
                SetError(r);
                ShowFailureDialog();
            }

            return r.Ok;
        }

        // For read calls that must not silently fail: throws on anything except success / 404.
        private ApiResult ReadOrThrow(string url, bool allowNotFound = false)
        {
            ClearError();
            var r = Call(HttpMethod.Get, url);

            if (r.Ok || (allowNotFound && r.Status == HttpStatusCode.NotFound))
                return r;

            SetError(r);
            throw new InvalidOperationException(r.Error);
        }

        // ═════════════════════════ MAPPING ═════════════════════════

        private static List<PurchaseBatchDisplay> ParsePurchaseBatches(JsonElement batches)
        {
            if (batches.ValueKind != JsonValueKind.Array) return new List<PurchaseBatchDisplay>();

            try
            {
                var list = batches.Deserialize<List<PurchaseBatch>>(JsonOpts);
                if (list == null) return new List<PurchaseBatchDisplay>();

                return list.Select(b => new PurchaseBatchDisplay
                {
                    Source = b,
                    InvoiceNumber = b.InvoiceNumber,
                    SupplierName = b.SupplierName,
                    PurchasePrice = b.PurchasePrice,
                    Quantity = b.Quantity,
                    Batch = b.Batch,
                    MfgDate = b.MfgDate,
                    ExpDate = b.ExpDate
                }).ToList();
            }
            catch
            {
                // Malformed batch data — treat as "no history" rather than crashing the grid.
                return new List<PurchaseBatchDisplay>();
            }
        }

        private static ProductDisplayModel ToDisplay(ProductApiDto d) => new()
        {
            Id = d.Id,
            ProductCode = d.ProductCode,
            ProductName = d.ProductName,
            Barcode = d.Barcode,
            CategoryId = d.CategoryId,
            CategoryName = string.IsNullOrEmpty(d.CategoryName) ? "N/A" : d.CategoryName,
            SubCategoryId = d.SubCategoryId,
            SubCategoryName = string.IsNullOrEmpty(d.SubCategoryName) ? "N/A" : d.SubCategoryName,
            UnitId = d.UnitId,
            UnitName = string.IsNullOrEmpty(d.UnitName) ? "N/A" : d.UnitName,
            Quantity = d.Quantity,
            PurchaseBatches = new ObservableCollection<PurchaseBatchDisplay>(ParsePurchaseBatches(d.PurchaseBatches)),
            PurchasePrice = d.PurchasePrice,
            RetailSalePrice = d.RetailSalePrice,
            WholesalePrice = d.WholesalePrice,
            MRP = d.MRP,
            DiscountPercentage = d.DiscountPercentage,
            CGST = d.CGST,
            SGST = d.SGST,
            IGST = d.IGST,
            CESS = d.CESS,
            HSNCode = d.HSNCode,
            PartGroup = d.PartGroup,
            Description = d.Description,
            Godown = d.Godown,
            Rack = d.Rack,
            OpeningStock = d.OpeningStock,
            Batch = d.Batch,
            MfgDate = d.MfgDate,
            ExpDate = d.ExpDate,
            Size = d.Size,
            Colour = d.Colour,
            IMEI1 = d.IMEI1,
            IMEI2 = d.IMEI2
        };

        private static MProducts ToProduct(ProductApiDto d) => new()
        {
            Id = d.Id,
            ProductCode = d.ProductCode,
            ProductName = d.ProductName,
            Barcode = d.Barcode,
            CategoryId = d.CategoryId,
            SubCategoryId = d.SubCategoryId,
            UnitId = d.UnitId,
            HSNCode = d.HSNCode,
            PartGroup = d.PartGroup,
            Description = d.Description,
            PurchasePrice = d.PurchasePrice,
            RetailSalePrice = d.RetailSalePrice,
            WholesalePrice = d.WholesalePrice,
            DiscountPercentage = d.DiscountPercentage,
            CGST = d.CGST,
            SGST = d.SGST,
            IGST = d.IGST,
            CESS = d.CESS,
            MRP = d.MRP,
            Godown = d.Godown,
            Rack = d.Rack,
            OpeningStock = d.OpeningStock,
            Batch = d.Batch,
            MfgDate = d.MfgDate,
            ExpDate = d.ExpDate,
            Size = d.Size,
            Colour = d.Colour,
            IMEI1 = d.IMEI1,
            IMEI2 = d.IMEI2,
            createdDate = d.CreatedDate ?? default,
            createdBy = d.CreatedBy,
            modifiedDate = d.ModifiedDate ?? default,
            modifiedBy = d.ModifiedBy
        };

        private ProductApiRequest ToRequest(MProducts p) => new()
        {
            ProductCode = p.ProductCode,
            ProductName = p.ProductName,
            CategoryId = p.CategoryId,
            SubCategoryId = p.SubCategoryId,
            HSNCode = p.HSNCode,
            PartGroup = p.PartGroup,
            Description = p.Description,
            RetailSalePrice = p.RetailSalePrice,
            WholesalePrice = p.WholesalePrice,
            DiscountPercentage = p.DiscountPercentage,
            CGST = p.CGST,
            SGST = p.SGST,
            IGST = p.IGST,
            CESS = p.CESS,
            MRP = p.MRP,
            Size = p.Size,
            Colour = p.Colour,
            Barcode = p.Barcode,
            UnitId = p.UnitId,
            PurchasePrice = p.PurchasePrice,
            Godown = p.Godown,
            Rack = p.Rack,
            Batch = p.Batch,
            MfgDate = p.MfgDate,
            ExpDate = p.ExpDate,
            IMEI1 = p.IMEI1,
            IMEI2 = p.IMEI2,
            OpeningStock = p.OpeningStock,   // null = "keep what is stored" on update
            UserName = UserName
        };

        // ═════════════════════════ READS ═════════════════════════

        // ─── GET PRODUCT COUNT ────────────────────────────────────────────────
        // GET api/Product/Count
        public long GetProductCount()
        {
            var r = ReadOrThrow("api/Product/Count");
            return TryGetLong(r.Body, "count", out var count) ? count : 0;
        }

        // ─── GET DISPLAY LIST ─────────────────────────────────────────────────
        // GET api/Product/GetAll. Category, sub-category and unit names and the stock
        // (quantity + purchase batches) all come back in the one response.
        // On failure the list is empty and LastError holds the reason.
        // Prefer GetProductDisplayAsync() from screens, so the UI thread is not blocked.
        public List<ProductDisplayModel> GetProductDisplay()
        {
            ClearError();

            var sw = Stopwatch.StartNew();
            var r = Call(HttpMethod.Get, "api/Product/GetAll");
            var fetchMs = sw.ElapsedMilliseconds;

            if (!r.Ok)
            {
                SetError(r);
                return new List<ProductDisplayModel>();
            }

            var resp = Deserialize<ProductListResponse>(r.Body);
            if (resp == null)
            {
                LastError = "Unexpected response from the server.";
                LastErrorDetails = LastError + Environment.NewLine + Truncate(r.Body, 2000);
                return new List<ProductDisplayModel>();
            }

            StoreCache(resp.Products);

            var list = resp.Products.Select(ToDisplay).ToList();

            // Shows in the Visual Studio Output window: separates server+download time from
            // the time spent parsing and building the models.
            Debug.WriteLine(
                $"[ProductService] GetAll: {resp.Products.Count} products, {r.Body.Length / 1024} KB, " +
                $"fetch {fetchMs} ms, parse+map {sw.ElapsedMilliseconds - fetchMs} ms");

            return list;
        }

        // ─── GET DISPLAY LIST (async) ─────────────────────────────────────────
        // Same result as GetProductDisplay(), but runs off the UI thread:
        //     IsBusy = true;
        //     var items = await service.GetProductDisplayAsync();
        //     IsBusy = false;
        // Check LastError when the list comes back empty.
        public Task<List<ProductDisplayModel>> GetProductDisplayAsync()
            => Task.Run(() => GetProductDisplay());

        // ─── GET DISPLAY LIST (cached) ────────────────────────────────────────
        // Returns the last loaded list at once (fresh display objects each time, so selection
        // state starts clean), or null if nothing has been loaded yet or a save has cleared it.
        // Typical use on screen open: show this immediately, then await GetProductDisplayAsync()
        // and replace it, so quantities from purchases / sales elsewhere are never left stale.
        public List<ProductDisplayModel>? GetCachedProductDisplay()
        {
            List<ProductApiDto>? snapshot;
            lock (CacheLock) snapshot = _cachedProducts;

            return snapshot?.Select(ToDisplay).ToList();
        }

        // ─── GET ALL ──────────────────────────────────────────────────────────
        public List<MProducts> GetProducts()
        {
            var r = ReadOrThrow("api/Product/GetAll");
            var resp = Deserialize<ProductListResponse>(r.Body);
            return resp?.Products.Select(ToProduct).ToList() ?? new List<MProducts>();
        }

        // ─── GET BY BARCODE ───────────────────────────────────────────────────
        // Returns null when no product has that barcode. Throws on server / network errors.
        public MProducts? GetByBarcode(string barcode)
        {
            var r = ReadOrThrow($"api/Product/GetByBarcode/{Uri.EscapeDataString(barcode)}", allowNotFound: true);
            if (r.Status == HttpStatusCode.NotFound) return null;

            var dto = Deserialize<ProductApiDto>(r.Body);
            return dto == null ? null : ToProduct(dto);
        }

        // ─── GET BY PRODUCT CODE ──────────────────────────────────────────────
        public MProducts? GetByProductCode(string code)
        {
            var r = ReadOrThrow($"api/Product/GetByProductCode/{Uri.EscapeDataString(code)}", allowNotFound: true);
            if (r.Status == HttpStatusCode.NotFound) return null;

            var dto = Deserialize<ProductApiDto>(r.Body);
            return dto == null ? null : ToProduct(dto);
        }

        // ─── BARCODES ─────────────────────────────────────────────────────────
        // GET api/Product/LastBarcode
        public string? GetLastBarcode()
        {
            var r = ReadOrThrow("api/Product/LastBarcode");
            return GetString(r.Body, "barcode");
        }

        // GET api/Product/LastAutoBarcode  (e.g. "GR7809"; numeric scanned barcodes are skipped)
        public string? GetLastAutoBarcode()
        {
            var r = ReadOrThrow("api/Product/LastAutoBarcode");
            return GetString(r.Body, "barcode");
        }

        // GET api/Product/NextBarcode  (e.g. "GR7809" -> "GR7810"; "M{count+1}" if there are none yet).
        // Lets the server do the increment, so you no longer need GetLastAutoBarcode + your own logic.
        public string? GetNextBarcode()
        {
            var r = ReadOrThrow("api/Product/NextBarcode");
            return GetString(r.Body, "barcode");
        }

        // Returns the OpeningStock currently stored for a product (0 if NULL / not found).
        // GET api/Product/Get/{id}
        // Not needed around Insert / Update any more: the API applies opening stock changes itself.
        public double GetOpeningStockById(long id)
        {
            var r = ReadOrThrow($"api/Product/Get/{id}", allowNotFound: true);
            if (r.Status == HttpStatusCode.NotFound) return 0;

            return Deserialize<ProductApiDto>(r.Body)?.OpeningStock ?? 0;
        }

        // ═════════════════════════ PRODUCT WRITES ═════════════════════════

        // ─── INSERT ───────────────────────────────────────────────────────────
        // POST api/Product/Create. The API also creates the stock row, starting at the
        // product's OpeningStock.
        public bool InsertProduct(MProducts p)
            => Write(HttpMethod.Post, "api/Product/Create", ToRequest(p));

        // ─── UPDATE ───────────────────────────────────────────────────────────
        // PUT api/Product/Update/{id}. The API applies any OpeningStock change to the current
        // stock and keeps the stock row's barcode in sync.
        // Send the FULL product (e.g. from GetByBarcode): the API writes every field.
        public bool UpdateProduct(MProducts p)
            => Write(HttpMethod.Put, $"api/Product/Update/{p.Id}", ToRequest(p));

        // ─── DELETE ───────────────────────────────────────────────────────────
        // DELETE api/Product/Delete/{id}. Also deletes the stock row.
        public bool DeleteProduct(long id)
            => Write(HttpMethod.Delete, $"api/Product/Delete/{id}");

        // ─── DISCOUNT ─────────────────────────────────────────────────────────
        // PUT api/Product/UpdateDiscount/{id}
        public bool UpdateDiscountAndSalePrice(long id, double discountPercentage, decimal retailSalePrice)
            => Write(HttpMethod.Put, $"api/Product/UpdateDiscount/{id}", new
            {
                DiscountPercentage = discountPercentage,
                RetailSalePrice = retailSalePrice,
                UserName
            });

        // POST api/Product/BulkUpdateDiscount: many products in one call (use this in bulk discount
        // instead of calling UpdateDiscountAndSalePrice in a loop). Returns false if any id was not found.
        public bool BulkUpdateDiscountAndSalePrice(IEnumerable<(long Id, double Discount, decimal SalePrice)> items)
        {
            ClearError();

            var body = new
            {
                Items = items.Select(i => new { i.Id, DiscountPercentage = i.Discount, RetailSalePrice = i.SalePrice }).ToList(),
                UserName
            };

            var r = Call(HttpMethod.Post, "api/Product/BulkUpdateDiscount", body);
            if (!r.Ok)
            {
                SetError(r);
                ShowFailureDialog();
                return false;
            }

            InvalidateProductCache();

            try
            {
                using var doc = JsonDocument.Parse(r.Body);
                if (doc.RootElement.TryGetProperty("notFoundIds", out var nf) &&
                    nf.ValueKind == JsonValueKind.Array && nf.GetArrayLength() > 0)
                {
                    LastError = "Some products were not found: " +
                                string.Join(", ", nf.EnumerateArray().Select(x => x.ToString()));
                    LastErrorDetails = LastError;
                    return false;
                }
            }
            catch { /* ignore parse problems; the update itself succeeded */ }

            return true;
        }

        // ═════════════════════════ STOCK ═════════════════════════

        // ─── SAVE PURCHASE BATCH ORDER ────────────────────────────────────────
        // PUT api/Product/SavePurchaseOrder/{barcode}
        public bool SavePurchaseBatchOrder(string barcode, IEnumerable<PurchaseBatch> orderedBatches)
            => Write(HttpMethod.Put, $"api/Product/SavePurchaseOrder/{Uri.EscapeDataString(barcode)}", new
            {
                Batches = orderedBatches.ToList(),
                UserName
            });

        // ─── REDUCE STOCK ─────────────────────────────────────────────────────
        // POST api/Product/ReduceStock. Atomic on the server: it only reduces when enough stock is left.
        public (bool Success, long RemainingQty, string? Error) ReduceStock(string barcode, long quantity)
        {
            if (string.IsNullOrEmpty(barcode) || quantity <= 0)
                return (false, 0, "Invalid barcode or quantity.");

            var r = Call(HttpMethod.Post, "api/Product/ReduceStock", new
            {
                Barcode = barcode,
                Quantity = quantity,
                UserName = "WPFUser"
            });

            TryGetLong(r.Body, "remainingQuantity", out var remaining);

            if (r.Ok) InvalidateProductCache();
            else SetError(r);

            return r.Ok
                ? (true, remaining, null)
                : (false, remaining, r.Error);   // 409 = insufficient stock, 404 = not in stock
        }

        // ─── ADD TO QUANTITY (relative change) ────────────────────────────────
        // POST api/Product/AddQuantity. Delta may be negative; stock never drops below 0.
        // WARNING: do NOT call this around InsertProduct / UpdateProduct for opening stock.
        // The API already does that, so calling it too would apply the opening stock twice.
        // Use it only for manual stock adjustments.
        public bool AddToProductQuantity(string barcode, long delta)
        {
            if (string.IsNullOrWhiteSpace(barcode) || delta == 0) return true;

            return Write(HttpMethod.Post, "api/Product/AddQuantity", new
            {
                Barcode = barcode,
                Delta = delta,
                UserName
            });
        }

        // ─── SET QUANTITY (absolute set, used by the edit form) ───────────────
        // PUT api/Product/SetQuantity
        // GET api/Product/GetByBarcode/{barcode} -> display model (with quantity + batches)
        public ProductDisplayModel? GetDisplayByBarcode(string barcode)
        {
            var r = ReadOrThrow($"api/Product/GetByBarcode/{Uri.EscapeDataString(barcode)}", allowNotFound: true);
            if (r.Status == HttpStatusCode.NotFound) return null;

            var dto = Deserialize<ProductApiDto>(r.Body);
            return dto == null ? null : ToDisplay(dto);
        }
        public bool SetProductQuantity(string barcode, long quantity)
        {
            if (string.IsNullOrWhiteSpace(barcode) || quantity < 0) return false;

            return Write(HttpMethod.Put, "api/Product/SetQuantity", new
            {
                Barcode = barcode,
                Quantity = quantity,
                UserName
            });
        }
    }
}