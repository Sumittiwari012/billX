using MyWPFCRUDApp.Models;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

namespace MyWPFCRUDApp.Services
{
    // CRUD for MLoginLogout, now via the REST API.
    public class LoginLogoutService
    {
        // One shared HttpClient for the whole app (don't create one per call).
        // Ideally move this into a shared ApiClient class used by all services.
        private static readonly HttpClient Http = new()
        {
            BaseAddress = new Uri("https://gripstyleapi.runasp.net/"), // keep the trailing slash
            Timeout = TimeSpan.FromSeconds(30)
        };

        private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

        private const string Route = "api/loginlogout";

        // Send times without a UTC offset, so the server stores exactly the
        // clock time the user sees (otherwise a server running in UTC would shift it).
        private static DateTime? AsUnspecified(DateTime? value) =>
            value.HasValue ? DateTime.SpecifyKind(value.Value, DateTimeKind.Unspecified) : null;

        public async Task<bool> InsertLoginLogoutAsync(MLoginLogout l)
        {
            var body = new
            {
                l.CounterId,
                l.UserId,
                // default => null, so the server fills in the current time
                LoginTime = l.LoginTime == default ? null : AsUnspecified(l.LoginTime),
                LogoutTime = AsUnspecified(l.LogoutTime)
            };
            var response = await Http.PostAsJsonAsync(Route, body, JsonOpts);
            return response.IsSuccessStatusCode;
        }

        public async Task<List<MLoginLogout>> GetLoginLogoutsAsync()
        {
            var list = await Http.GetFromJsonAsync<List<MLoginLogout>>(Route, JsonOpts);
            return list ?? new List<MLoginLogout>();
        }

        public async Task<bool> UpdateLoginLogoutAsync(MLoginLogout l)
        {
            var body = new
            {
                l.CounterId,
                l.UserId,
                LoginTime = AsUnspecified(l.LoginTime),
                LogoutTime = AsUnspecified(l.LogoutTime)
            };
            var response = await Http.PutAsJsonAsync($"{Route}/{l.Id}", body, JsonOpts);
            return response.IsSuccessStatusCode;
        }

        public async Task<bool> DeleteLoginLogoutAsync(long id)
        {
            var response = await Http.DeleteAsync($"{Route}/{id}");
            return response.IsSuccessStatusCode;
        }

        // Support lookups for the Counter and User dropdowns.
        // Counters use api/counter; users use the existing UserAccountController.
        public async Task<List<MCounterNew>> GetCountersAsync()
        {
            var list = await Http.GetFromJsonAsync<List<MCounterNew>>("api/counter", JsonOpts);
            return list ?? new List<MCounterNew>();
        }

        public async Task<List<MUser>> GetUsersAsync()
        {
            var list = await Http.GetFromJsonAsync<List<MUser>>("api/useraccount/GetAll", JsonOpts);
            return list ?? new List<MUser>();
        }
    }
}