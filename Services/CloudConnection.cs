using System;

namespace MyWPFCRUDApp.Services
{
    /// <summary>
    /// The single cloud login for the whole app. Saved once from the Cloud Sync screen.
    /// Loads itself from the encrypted file the first time it is used, so it works
    /// even if nothing calls LoadSaved() at startup.
    /// </summary>
    public static class CloudConnection
    {
        private static string? _cs;
        private static bool _loaded;
        private static readonly object Gate = new object();

        public static string ConnectionString
        {
            get { EnsureLoaded(); return _cs ?? string.Empty; }
        }

        public static bool IsConfigured => !string.IsNullOrWhiteSpace(ConnectionString);

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            lock (Gate)
            {
                if (_loaded) return;
                _cs = CloudSettingsService.LoadConnectionString();
                _loaded = true;
            }
        }

        /// <summary>Optional now. Forces a re-read from disk.</summary>
        public static void LoadSaved()
        {
            lock (Gate)
            {
                _cs = CloudSettingsService.LoadConnectionString();
                _loaded = true;
            }
        }

        public static void Save(string connectionString)
        {
            CloudSettingsService.SaveConnectionString(connectionString);
            lock (Gate) { _cs = connectionString; _loaded = true; }
        }

        public static void Clear()
        {
            CloudSettingsService.ClearSavedConnectionString();
            lock (Gate) { _cs = null; _loaded = true; }
        }

        public static string Require() =>
            IsConfigured
                ? ConnectionString
                : throw new InvalidOperationException(
                    "Cloud login is not set up. Open Cloud Sync settings and save it once.");
    }
}