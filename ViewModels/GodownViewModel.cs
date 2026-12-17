using MyWPFCRUDApp.Helpers;
using MyWPFCRUDApp.Models;
using MyWPFCRUDApp.Services;
using System.Collections.ObjectModel;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Input;

namespace MyWPFCRUDApp.ViewModels
{
    public class GodownViewModel : BaseViewModel
    {
        public ObservableCollection<Godown> Godowns { get; } = new();

        private Godown? _selected;
        public Godown? SelectedGodown
        {
            get => _selected;
            set
            {
                if (SetProperty(ref _selected, value) && value != null)
                {
                    EditingId = value.Id;
                    GodownName = value.GodownName;
                    Address = value.Address ?? "";
                    IsActive = value.IsActive;
                }
            }
        }

        private long _editingId;
        public long EditingId { get => _editingId; set => SetProperty(ref _editingId, value); }

        private string _godownName = "";
        public string GodownName { get => _godownName; set => SetProperty(ref _godownName, value); }

        private string _address = "";
        public string Address { get => _address; set => SetProperty(ref _address, value); }

        private bool _isActive = true;
        public bool IsActive { get => _isActive; set => SetProperty(ref _isActive, value); }

        // Bind to a ProgressBar / overlay if you like (e.g. Visibility via BooleanToVisibilityConverter)
        private bool _isBusy;
        public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }

        public ICommand SaveCommand { get; }
        public ICommand NewCommand { get; }
        public ICommand DeleteCommand { get; }

        public GodownViewModel()
        {
            // async void lambdas are safe here: every awaited path is wrapped in try/catch below.
            SaveCommand = new RelayCommand(async _ => await SaveAsync());
            NewCommand = new RelayCommand(_ => ClearForm());
            DeleteCommand = new RelayCommand(async _ => await DeleteAsync());

            _ = LoadAsync();
        }

        private async Task LoadAsync()
        {
            if (IsBusy) return;
            IsBusy = true;
            try
            {
                var list = await GodownService.GetAllAsync();
                Godowns.Clear();
                foreach (var g in list) Godowns.Add(g);
            }
            catch (ApiException ex) { Error("Failed to load godowns", ex.Message); }
            catch (Exception ex) { Error("Failed to load godowns", ConnectionMessage(ex)); }
            finally { IsBusy = false; }
        }

        private void ClearForm()
        {
            SelectedGodown = null;
            EditingId = 0;
            GodownName = "";
            Address = "";
            IsActive = true;
        }

        private async Task SaveAsync()
        {
            if (IsBusy) return;

            if (string.IsNullOrWhiteSpace(GodownName))
            {
                MessageBox.Show("Godown name is required.", "Validation",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var g = new Godown
            {
                Id = EditingId,
                GodownName = GodownName.Trim(),
                Address = string.IsNullOrWhiteSpace(Address) ? null : Address.Trim(),
                IsActive = IsActive
            };

            IsBusy = true;
            try
            {
                if (EditingId == 0) await GodownService.InsertAsync(g);
                else await GodownService.UpdateAsync(g);

                IsBusy = false;          // allow LoadAsync to run
                await LoadAsync();
                ClearForm();
            }
            catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
            {
                // e.g. duplicate godown name (message comes from the API)
                MessageBox.Show(ex.Message, "Duplicate",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.BadRequest)
            {
                MessageBox.Show(ex.Message, "Validation",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                // Record was deleted elsewhere – refresh the list
                Error("Failed to save godown", ex.Message);
                IsBusy = false;
                await LoadAsync();
                ClearForm();
            }
            catch (ApiException ex) { Error("Failed to save godown", ex.Message); }
            catch (Exception ex) { Error("Failed to save godown", ConnectionMessage(ex)); }
            finally { IsBusy = false; }
        }

        private async Task DeleteAsync()
        {
            if (IsBusy) return;

            if (SelectedGodown == null)
            {
                MessageBox.Show("Select a godown to delete.", "Delete",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var res = MessageBox.Show(
                $"Delete godown '{SelectedGodown.GodownName}'?\n\n" +
                "A godown that still has stock or linked stores cannot be deleted.",
                "Confirm Delete", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res != MessageBoxResult.Yes) return;

            var id = SelectedGodown.Id;

            IsBusy = true;
            try
            {
                await GodownService.DeleteAsync(id);

                IsBusy = false;
                await LoadAsync();
                ClearForm();
            }
            catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
            {
                // Still has stock or linked stores
                MessageBox.Show(ex.Message, "Cannot Delete",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                Error("Failed to delete godown", ex.Message);
                IsBusy = false;
                await LoadAsync();
                ClearForm();
            }
            catch (ApiException ex) { Error("Failed to delete godown", ex.Message); }
            catch (Exception ex) { Error("Failed to delete godown", ConnectionMessage(ex)); }
            finally { IsBusy = false; }
        }

        // Friendlier text for network problems / timeouts
        private static string ConnectionMessage(Exception ex) => ex switch
        {
            TaskCanceledException => "The server took too long to respond. Please try again.",
            HttpRequestException => "Could not reach the server. Check your internet connection.",
            _ => ex.Message
        };

        private static void Error(string msg, string detail) =>
            MessageBox.Show($"{msg}:\n\n{detail}", "Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
    }
}