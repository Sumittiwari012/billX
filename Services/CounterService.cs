using MyWPFCRUDApp.Models;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

namespace MyWPFCRUDApp.Services
{
    // CRUD for the counter itself (MCounterNew), now via the REST API.
    // User/password assignment lives on MCounterUser — see CounterUserService.
    public class CounterService
    {
        // One shared HttpClient for the whole app (don't create one per call).
        private static readonly HttpClient Http = new()
        {
            BaseAddress = new Uri("https://gripstyleapi.runasp.net/"), // keep the trailing slash
            Timeout = TimeSpan.FromSeconds(30)
        };

        private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

        private const string Route = "api/counter";

        public async Task<bool> InsertCounterAsync(MCounterNew c)
        {
            var response = await Http.PostAsJsonAsync(Route, new { c.CounterName }, JsonOpts);
            return response.IsSuccessStatusCode;
        }

        public async Task<List<MCounterNew>> GetCountersAsync()
        {
            var list = await Http.GetFromJsonAsync<List<MCounterNew>>(Route, JsonOpts);
            return list ?? new List<MCounterNew>();
        }

        public async Task<bool> UpdateCounterAsync(MCounterNew c)
        {
            var response = await Http.PutAsJsonAsync($"{Route}/{c.Id}", new { c.CounterName }, JsonOpts);
            return response.IsSuccessStatusCode;
        }

        public async Task<bool> DeleteCounterAsync(long id)
        {
            var response = await Http.DeleteAsync($"{Route}/{id}");
            return response.IsSuccessStatusCode;
        }
    }
}