using MyWPFCRUDApp.Helpers;
using MyWPFCRUDApp.Models;
using MyWPFCRUDApp.Services;
using MySql.Data.MySqlClient;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace MyWPFCRUDApp.ViewModels
{
    public class StoreViewModel : BaseViewModel
    {
        public ObservableCollection<Store> Stores { get; } = new();
        public ObservableCollection<Godown> GodownOptions { get; } = new();

        private Store? _selected;
        public Store? SelectedStore
        {
            get => _selected;
            set
            {
                if (SetProperty(ref _selected, value) && value != null)
                {
                    EditingId = value.Id;
                    StoreName = value.StoreName;
                    SelectedGodownId = value.GodownId;
                    Address = value.Address ?? "";
                    IsActive = value.IsActive;
                }
            }
        }

        private long _editingId;
        public long EditingId { get => _editingId; set => SetProperty(ref _editingId, value); }

        private string _storeName = "";
        public string StoreName { get => _storeName; set => SetProperty(ref _storeName, value); }

        private long? _selectedGodownId;
        public long? SelectedGodownId { get => _selectedGodownId; set => SetProperty(ref _selectedGodownId, value); }

        private string _address = "";
        public string Address { get => _address; set => SetProperty(ref _address, value); }

        private bool _isActive = true;
        public bool IsActive { get => _isActive; set => SetProperty(ref _isActive, value); }

        public ICommand SaveCommand { get; }
        public ICommand NewCommand { get; }
        public ICommand DeleteCommand { get; }

        public StoreViewModel()
        {
            SaveCommand = new RelayCommand(_ => Save());
            NewCommand = new RelayCommand(_ => ClearForm());
            DeleteCommand = new RelayCommand(_ => Delete());

            // Godowns now come from the API, so they load asynchronously.
            // Stores still load synchronously (StoreService is unchanged).
            _ = LoadGodownsAsync();
            Load();
        }

        private async Task LoadGodownsAsync()
        {
            try
            {
                var list = await GodownService.GetAllAsync(activeOnly: true);

                GodownOptions.Clear();
                foreach (var g in list.Where(g => g.IsActive))
                    GodownOptions.Add(g);
            }
            catch (ApiException ex) { Error("Failed to load godowns", ex.Message); }
            catch (Exception ex) { Error("Failed to load godowns", ConnectionMessage(ex)); }
        }

        private void Load()
        {
            try
            {
                Stores.Clear();
                foreach (var s in StoreService.GetAll()) Stores.Add(s);
            }
            catch (Exception ex) { Error("Failed to load stores", ex.Message); }
        }

        private void ClearForm()
        {
            SelectedStore = null;
            EditingId = 0;
            StoreName = "";
            SelectedGodownId = null;
            Address = "";
            IsActive = true;
        }

        private void Save()
        {
            if (string.IsNullOrWhiteSpace(StoreName))
            {
                MessageBox.Show("Store name is required.", "Validation",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var s = new Store
            {
                Id = EditingId,
                StoreName = StoreName.Trim(),
                GodownId = SelectedGodownId,
                Address = string.IsNullOrWhiteSpace(Address) ? null : Address.Trim(),
                IsActive = IsActive
            };

            try
            {
                if (EditingId == 0) StoreService.Insert(s);
                else StoreService.Update(s);

                Load();
                ClearForm();
            }
            catch (MySqlException ex) when (ex.Number == 1062)
            {
                MessageBox.Show("A store with this name already exists.", "Duplicate",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex) { Error("Failed to save store", ex.Message); }
        }

        private void Delete()
        {
            if (SelectedStore == null)
            {
                MessageBox.Show("Select a store to delete.", "Delete",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var res = MessageBox.Show($"Delete store '{SelectedStore.StoreName}'?",
                "Confirm Delete", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res != MessageBoxResult.Yes) return;

            try
            {
                StoreService.Delete(SelectedStore.Id);
                Load();
                ClearForm();
            }
            catch (Exception ex) { Error("Failed to delete store", ex.Message); }
        }

        // Friendlier text for network problems / timeouts (godown API calls)
        private static string ConnectionMessage(Exception ex) => ex switch
        {
            TaskCanceledException => "The server took too long to respond. Please try again.",
            System.Net.Http.HttpRequestException => "Could not reach the server. Check your internet connection.",
            _ => ex.Message
        };

        private static void Error(string msg, string detail) =>
            MessageBox.Show($"{msg}:\n\n{detail}", "Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
    }
}