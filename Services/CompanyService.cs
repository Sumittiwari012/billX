using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using MyWPFCRUDApp.Models;

namespace MyWPFCRUDApp.Services
{
    /// <summary>
    /// Company details, now read and written through the cloud API (CompanyInfoController)
    /// instead of straight SQL. The public methods keep the same names and signatures as before,
    /// so the rest of the WPF app does not change.
    ///
    ///   InsertCompany      POST   api/CompanyInfo/Create
    ///   GetCompanyInfo     GET    api/CompanyInfo/GetAll
    ///   UpdateCompanyInfo  PUT    api/CompanyInfo/Update/{id}
    ///   DeleteCompany      DELETE api/CompanyInfo/Delete/{id}
    ///
    /// When Insert / Update / Delete return false, LastError holds the reason from the server
    /// (for example "GST number is not in a valid format"), so the screen can show it.
    /// GetCompanyInfo throws an InvalidOperationException if the server cannot be reached or refuses.
    /// </summary>
    public class CompanyService
    {
        private const string ApiBase = "https://gripstyleapi.runasp.net"; // no trailing slash; move to settings if you like

        private static readonly HttpClient Http = new HttpClient
        {
            BaseAddress = new Uri(ApiBase + "/"),
            Timeout = TimeSpan.FromSeconds(30)
        };

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        /// <summary>Reason the last Insert / Update / Delete failed (empty when it worked).</summary>
        public string LastError { get; private set; } = "";

        // ─── CREATE ───────────────────────────────────────────────
        public bool InsertCompany(MCompanyInfo s)
        {
            var body = ToRequest(s, "ADMIN");
            return Run(() => SendAsync(HttpMethod.Post, "api/CompanyInfo/Create", body));
        }

        // ─── READ ─────────────────────────────────────────────────
        public List<MCompanyInfo> GetCompanyInfo()
        {
            return Run(GetAllAsync);
        }

        // ─── UPDATE ───────────────────────────────────────────────
        public bool UpdateCompanyInfo(MCompanyInfo company)
        {
            var user = string.IsNullOrWhiteSpace(company.modifiedBy) ? "ADMIN" : company.modifiedBy;
            var body = ToRequest(company, user);
            return Run(() => SendAsync(HttpMethod.Put, $"api/CompanyInfo/Update/{company.Id}", body));
        }

        // ─── DELETE ───────────────────────────────────────────────
        public bool DeleteCompany(long id)
        {
            return Run(() => SendAsync(HttpMethod.Delete, $"api/CompanyInfo/Delete/{id}", null));
        }

        // ─── internals ────────────────────────────────────────────

        // Runs the async call on a worker thread and waits for it. Doing it this way (instead of blocking
        // on the UI thread directly) means the WPF window can never deadlock waiting for the response.
        private static T Run<T>(Func<Task<T>> work) => Task.Run(work).GetAwaiter().GetResult();

        private async Task<bool> SendAsync(HttpMethod method, string url, object body)
        {
            LastError = "";
            try
            {
                using var request = new HttpRequestMessage(method, url);
                if (body != null)
                    request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

                using var response = await Http.SendAsync(request).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                    return true;

                var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                LastError = ExtractMessage(text, (int)response.StatusCode);
                return false;
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
            {
                LastError = "Cannot reach the server. Check your internet connection and try again.";
                return false;
            }
        }

        private async Task<List<MCompanyInfo>> GetAllAsync()
        {
            string text;
            int status;
            try
            {
                using var response = await Http.GetAsync("api/CompanyInfo/GetAll").ConfigureAwait(false);
                status = (int)response.StatusCode;
                text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    throw new InvalidOperationException(ExtractMessage(text, status));
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
            {
                throw new InvalidOperationException("Cannot reach the server. Check your internet connection and try again.", ex);
            }

            var list = new List<MCompanyInfo>();
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("companies", out var companies))
            {
                foreach (var item in companies.EnumerateArray())
                {
                    var company = JsonSerializer.Deserialize<MCompanyInfo>(item.GetRawText(), JsonOptions);
                    if (company != null) list.Add(company);
                }
            }
            return list;
        }

        // the fields the API expects (names are matched without regard to upper/lower case)
        private static object ToRequest(MCompanyInfo c, string userName) => new
        {
            c.CompanyName,
            c.OwnerName,
            c.Phone,
            c.Mobile,
            c.Email,
            c.Website,
            c.AddressLine1,
            c.AddressLine2,
            c.City,
            c.State,
            c.Pincode,
            c.GSTNumber,
            c.PANNumber,
            c.CINNumber,
            c.IECCode,
            c.LogoPath,
            c.InvoiceStartNumber,
            c.ShowLogoOnInvoice,
            c.InvoiceFooterNote,
            c.BankName,
            c.Branch,
            c.AccountNumber,
            c.IFSCCode,
            UserName = userName
        };

        // the API answers errors as { "message": "..." }; fall back to a plain description otherwise
        private static string ExtractMessage(string body, int statusCode)
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                        return m.GetString() ?? "";
                    if (doc.RootElement.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String)
                        return t.GetString() ?? "";
                }
            }
            catch (JsonException)
            {
                // not JSON: use the generic text below
            }
            return $"The server returned an error ({statusCode}). Please try again.";
        }
    }
}