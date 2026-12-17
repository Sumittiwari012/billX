using MyWPFCRUDApp.Models;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;

namespace MyWPFCRUDApp.Services
{
    public class PaymentService
    {
        // TODO: point this at your API (ideally read from config)
        private static readonly HttpClient _http = new()
        {
            BaseAddress = new Uri("https://gripstyleapi.runasp.net/")
        };

        private const string Route = "api/payments";

        public async Task<bool> InsertPaymentAsync(MPayment payment)
        {
            var res = await _http.PostAsJsonAsync($"{Route}/InsertPayment", new
            {
                payment.SupplierId,
                payment.InvoiceNumber,
                payment.PaymentMethod,
                payment.BankAccountNumber,
                payment.AmountPaid
            });
            return res.IsSuccessStatusCode;
        }

        public async Task<List<MPayment>> GetByInvoiceAsync(string invoiceNumber)
        {
            var url = $"{Route}/GetByInvoice?invoiceNumber={Uri.EscapeDataString(invoiceNumber)}";
            return await _http.GetFromJsonAsync<List<MPayment>>(url)
                   ?? new List<MPayment>();
        }

        public async Task<decimal> GetTotalPaidByInvoiceAsync(string invoiceNumber)
        {
            var url = $"{Route}/GetTotalPaidByInvoice?invoiceNumber={Uri.EscapeDataString(invoiceNumber)}";
            return await _http.GetFromJsonAsync<decimal>(url);
        }
    }
}