using MyWPFCRUDApp.Models;
using System.Collections.Generic;
using System.Net.Http;

namespace MyWPFCRUDApp.Services
{
    /// <summary>Read-only lookup of godowns/stores for the stock screens. Master CRUD stays in your GodownService / StoreService.</summary>
    public static class LocationService
    {
        public static List<LocationOption> GetOptions(string type, bool activeOnly)
        {
            var list = StockService.Send<List<LocationOption>>(HttpMethod.Get,
                "api/StockOps/locations" + StockService.Qs(("type", type), ("activeOnly", activeOnly ? "true" : "false")))
                ?? new List<LocationOption>();

            foreach (var o in list) o.Type = type;   // the API returns only Id and Name
            return list;
        }
    }
}