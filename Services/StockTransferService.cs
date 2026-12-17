using MyWPFCRUDApp.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;

namespace MyWPFCRUDApp.Services
{
    /// <summary>
    /// Transfer lifecycle: Draft -> Dispatched -> Received | PartiallyReceived -> Closed
    ///                    Draft -> Cancelled
    ///                    Dispatched -> Rejected | Cancelled (stock goes back to source)
    /// All rules and stock movements now run on the server (api/StockTransfers) inside
    /// one transaction per action. Public methods keep their old signatures; business-rule
    /// errors come back as InvalidOperationException with the server's message.
    /// </summary>
    public static class StockTransferService
    {
        /// <summary>The person who dispatched cannot confirm receipt. Set false for single-user setups.
        /// Sent to the server with every Receive call.</summary>
        public static bool RequireDifferentReceiver = true;
        public const int MaxLinesPerTransfer = 1000;

        private const string Route = "api/StockTransfers";

        private class IdResult { public long Id { get; set; } }

        // ---------------- Reads ----------------
        public static List<StockTransfer> GetTransfers(string status, string search) =>
            StockService.Send<List<StockTransfer>>(HttpMethod.Get,
                Route + StockService.Qs(("status", status), ("search", search?.Trim())))
            ?? new List<StockTransfer>();

        public static StockTransfer GetTransfer(long id) =>
            StockService.Send<StockTransfer>(HttpMethod.Get, $"{Route}/{id}", nullOn404: true);

        public static List<StockTransferItem> GetItems(long transferId) =>
            StockService.Send<List<StockTransferItem>>(HttpMethod.Get, $"{Route}/{transferId}/items")
            ?? new List<StockTransferItem>();

        // ---------------- Draft ----------------
        public static long SaveDraft(StockTransfer h, IList<StockTransferItem> items, string user)
        {
            if (h == null) throw new ArgumentNullException(nameof(h));

            var r = StockService.Send<IdResult>(HttpMethod.Post, $"{Route}/draft", new
            {
                header = new { h.Id, h.FromType, h.FromId, h.ToType, h.ToId, h.Remarks },
                items = (items ?? new List<StockTransferItem>())
                    .Where(i => i != null)
                    .Select(i => new { i.Barcode, i.DispatchedQty, i.Remarks })
                    .ToList(),
                user
            });
            return r?.Id ?? throw new InvalidOperationException("Empty response from server.");
        }

        public static void DeleteDraft(long id) =>
            StockService.Send<object>(HttpMethod.Delete, $"{Route}/{id}");

        // ---------------- Dispatch / Receive ----------------
        public static void Dispatch(long id, string user) =>
            StockService.Send<object>(HttpMethod.Post, $"{Route}/{id}/dispatch", new { user });

        /// <param name="lines">Cumulative received quantities keyed by transfer item Id. Missing/null quantities default on the server.</param>
        public static void Receive(long id, IList<StockTransferItem> lines, string user) =>
            StockService.Send<object>(HttpMethod.Post, $"{Route}/{id}/receive", new
            {
                user,
                requireDifferentReceiver = RequireDifferentReceiver,
                lines = (lines ?? new List<StockTransferItem>())
                    .Where(l => l != null)
                    .Select(l => new { l.Id, l.ReceivedQty, l.Remarks })
                    .ToList()
            });

        // ---------------- Reject / Cancel ----------------
        public static void Reject(long id, string user, string reason) =>
            StockService.Send<object>(HttpMethod.Post, $"{Route}/{id}/reject", new { user, reason });

        public static void CancelDispatch(long id, string user) =>
            CancelTransfer(id, user);

        /// <summary>
        /// Draft: mark Cancelled; no stock has moved.
        /// Dispatched: return all dispatched stock to its source, then mark Cancelled.
        /// Received, PartiallyReceived, Closed and Rejected transfers cannot be cancelled.
        /// </summary>
        public static void CancelTransfer(long id, string user, string reason = null) =>
            StockService.Send<object>(HttpMethod.Post, $"{Route}/{id}/cancel", new { user, reason });

        // ---------------- Shortage handling ----------------
        /// <summary>Closes a partially received transfer: shortage goes back to source, or is written off.</summary>
        public static void ResolveShortage(long id, string user, bool returnToSource) =>
            StockService.Send<object>(HttpMethod.Post, $"{Route}/{id}/resolve-shortage", new { user, returnToSource });
    }
}