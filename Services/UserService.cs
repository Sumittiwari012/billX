using MyWPFCRUDApp.Models;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace MyWPFCRUDApp.Services
{
    /// <summary>
    /// User type data access through api/UserType/...
    /// Same method names and signatures as the old SQL version.
    /// Update / Delete return false if the record is not found; other failures throw
    /// InvalidOperationException with the reason.
    /// </summary>
    public class UserService
    {
        private static readonly HttpClient Http = new()
        {
            BaseAddress = new Uri("https://gripstyleapi.runasp.net/"),
            Timeout = TimeSpan.FromSeconds(30)
        };

        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public bool InsertUser(MUserType c)
        {
            var r = Send(HttpMethod.Post, "api/UserType/Create",
                         new { userTypeName = c.UserTypeName });
            EnsureOk(r.Status, r.Body);
            return true;
        }

        public List<MUserType> GetUserType()
        {
            var r = Send(HttpMethod.Get, "api/UserType/GetAll");
            EnsureOk(r.Status, r.Body);
            return JsonSerializer.Deserialize<List<MUserType>>(r.Body, JsonOpts) ?? new();
        }

        public bool UpdateUserType(MUserType c)
        {
            var r = Send(HttpMethod.Put, $"api/UserType/Update/{c.Id}",
                         new { userTypeName = c.UserTypeName });
            if (r.Status == HttpStatusCode.NotFound) return false;
            EnsureOk(r.Status, r.Body);
            return true;
        }

        public bool DeleteUserType(long Id)
        {
            var r = Send(HttpMethod.Delete, $"api/UserType/Delete/{Id}");
            if (r.Status == HttpStatusCode.NotFound) return false;
            EnsureOk(r.Status, r.Body);
            return true;
        }

        // Synchronous wrapper; Task.Run avoids deadlocking the UI thread.
        private static (HttpStatusCode Status, string Body) Send(HttpMethod method, string url, object? body = null)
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
                    return (resp.StatusCode, text);
                }).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Could not reach the server: {ex.Message}", ex);
            }
        }

        private static void EnsureOk(HttpStatusCode status, string body)
        {
            if ((int)status is >= 200 and < 300) return;

            var message = $"Request failed ({(int)status} {status}).";
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("message", out var m))
                    message = m.GetString() ?? message;
            }
            catch { /* not a JSON object */ }

            throw new InvalidOperationException(message);
        }
    }
}