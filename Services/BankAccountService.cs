using MyWPFCRUDApp.Models;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;

namespace MyWPFCRUDApp.Services
{
    public class BankAccountService
    {
        // TODO: point this at your API (ideally read from config)
        private static readonly HttpClient _http = new()
        {
            BaseAddress = new Uri("https://gripstyleapi.runasp.net/")
        };

        private const string Route = "api/bankaccounts";

        public async Task<List<MBankAccountMaster>> GetAccountNumberAsync()
        {
            return await _http.GetFromJsonAsync<List<MBankAccountMaster>>(Route)
                   ?? new List<MBankAccountMaster>();
        }

        public async Task<bool> InsertAccountNumberAsync(MBankAccountMaster c)
        {
            var res = await _http.PostAsJsonAsync(Route, new { c.AccountNumber });
            return res.IsSuccessStatusCode;
        }

        public async Task<bool> UpdateUnitAsync(MBankAccountMaster c)
        {
            var res = await _http.PutAsJsonAsync($"{Route}/{c.Id}", new { c.AccountNumber });
            return res.IsSuccessStatusCode;
        }

        public async Task<bool> DeleteUnitAsync(long id)
        {
            var res = await _http.DeleteAsync($"{Route}/{id}");
            return res.IsSuccessStatusCode;
        }
    }
}