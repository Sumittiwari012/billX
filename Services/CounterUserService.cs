using MyWPFCRUDApp.Models;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

namespace MyWPFCRUDApp.Services
{
    // CRUD for MCounterUser — the users (and their passwords) assigned to a counter,
    // now via the REST API.
    public class CounterUserService
    {
        // One shared HttpClient for the whole app (don't create one per call).
        // If CounterService already has one, move it to a shared ApiClient class
        // and use it from both services.
        private static readonly HttpClient Http = new()
        {
            BaseAddress = new Uri("https://gripstyleapi.runasp.net/"), // keep the trailing slash
            Timeout = TimeSpan.FromSeconds(30)
        };

        private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

        private const string Route = "api/counteruser";

        public async Task<bool> InsertCounterUserAsync(MCounterUser cu)
        {
            var response = await Http.PostAsJsonAsync(
                Route,
                new { cu.CounterId, cu.UserId, cu.Password },
                JsonOpts);
            return response.IsSuccessStatusCode;
        }

        public async Task<List<MCounterUser>> GetCounterUsersAsync(long counterId)
        {
            var list = await Http.GetFromJsonAsync<List<MCounterUser>>(
                $"{Route}/counter/{counterId}", JsonOpts);
            return list ?? new List<MCounterUser>();
        }

        public async Task<bool> UpdateCounterUserAsync(MCounterUser cu)
        {
            var response = await Http.PutAsJsonAsync(
                $"{Route}/{cu.Id}",
                new { cu.CounterId, cu.UserId, cu.Password },
                JsonOpts);
            return response.IsSuccessStatusCode;
        }

        public async Task<bool> DeleteCounterUserAsync(long id)
        {
            var response = await Http.DeleteAsync($"{Route}/{id}");
            return response.IsSuccessStatusCode;
        }

        // Stops the same user being assigned to the same counter twice.
        // Pass the current row's Id as excludeId when checking during an update.
        public async Task<bool> ExistsForCounterAndUserAsync(long counterId, long userId, long excludeId = 0)
        {
            return await Http.GetFromJsonAsync<bool>(
                $"{Route}/exists?counterId={counterId}&userId={userId}&excludeId={excludeId}",
                JsonOpts);
        }
    }
}