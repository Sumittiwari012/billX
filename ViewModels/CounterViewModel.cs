using MyWPFCRUDApp.Helpers;
using MyWPFCRUDApp.Models;
using MyWPFCRUDApp.Services;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;

namespace MyWPFCRUDApp.ViewModels
{
    // Master-detail: Counters (MCounterNew) on the master side, and the
    // users assigned to the selected counter (MCounterUser, each with
    // their own password) on the detail side.
    // Counter and CounterUser data now come from the REST API (async).
    public class CounterViewModel : BaseViewModel
    {
        public ICommand CounterSaveCommand { get; }
        public ICommand CounterDeleteCommand { get; }
        public ICommand CounterResetCommand { get; }

        public ICommand CounterUserSaveCommand { get; }
        public ICommand CounterUserDeleteCommand { get; }
        public ICommand CounterUserResetCommand { get; }

        private readonly CounterService _counterService;
        private readonly CounterUserService _counterUserService;
        private readonly UserAccountService _userAccountService;

        // ---- Counters (master) ----
        private ObservableCollection<MCounterNew> _counters;
        public ObservableCollection<MCounterNew> Counters
        {
            get => _counters;
            set => SetProperty(ref _counters, value);
        }

        private MCounterNew _selectedCounter;
        public MCounterNew SelectedCounter
        {
            get => _selectedCounter;
            set
            {
                if (SetProperty(ref _selectedCounter, value))
                {
                    if (value != null)
                    {
                        CurrentCounter = new MCounterNew
                        {
                            Id = value.Id,
                            CounterName = value.CounterName
                        };
                        _ = LoadCounterUsersAsync(value.Id);
                    }
                    else
                    {
                        CurrentCounter = new MCounterNew();
                        CounterUsers = new ObservableCollection<MCounterUser>();
                    }
                    ResetCounterUserForm();
                    OnPropertyChanged(nameof(IsCounterSelected));
                }
            }
        }

        // Lets the XAML enable/disable the "Assign / Edit Counter User" panel
        // without needing a value converter.
        public bool IsCounterSelected => SelectedCounter != null;

        private MCounterNew _currentCounter;
        public MCounterNew CurrentCounter
        {
            get => _currentCounter;
            set => SetProperty(ref _currentCounter, value);
        }

        // ---- Users (dropdown source) ----
        private ObservableCollection<MUser> _users;
        public ObservableCollection<MUser> Users
        {
            get => _users;
            set => SetProperty(ref _users, value);
        }

        // ---- Counter Users (detail, for SelectedCounter) ----
        private ObservableCollection<MCounterUser> _counterUsers;
        public ObservableCollection<MCounterUser> CounterUsers
        {
            get => _counterUsers;
            set => SetProperty(ref _counterUsers, value);
        }

        private MCounterUser _selectedCounterUser;
        public MCounterUser SelectedCounterUser
        {
            get => _selectedCounterUser;
            set
            {
                if (SetProperty(ref _selectedCounterUser, value) && value != null)
                {
                    CurrentCounterUser = new MCounterUser
                    {
                        Id = value.Id,
                        CounterId = value.CounterId,
                        UserId = value.UserId,
                        Password = value.Password
                    };
                    SelectedUser = Users?.FirstOrDefault(u => u.Id == value.UserId);
                }
            }
        }

        private MCounterUser _currentCounterUser;
        public MCounterUser CurrentCounterUser
        {
            get => _currentCounterUser;
            set => SetProperty(ref _currentCounterUser, value);
        }

        private MUser _selectedUser;
        public MUser SelectedUser
        {
            get => _selectedUser;
            set => SetProperty(ref _selectedUser, value);
        }

        private static void ShowError(Exception ex)
        {
            System.Windows.MessageBox.Show(
                "Could not reach the server. Please check your connection and try again.\n\n" + ex.Message,
                "Error");
        }

        // Kept so any existing caller of LoadData() still compiles.
        public void LoadData() => _ = LoadDataAsync();

        public async Task LoadDataAsync()
        {
            try
            {
                // Still the old (non-API) service until UserAccountService is converted.
                var userData = _userAccountService.GetUsers();
                Users = new ObservableCollection<MUser>(userData);

                var counterData = await _counterService.GetCountersAsync();
                Counters = new ObservableCollection<MCounterNew>(counterData);

                CounterUsers = new ObservableCollection<MCounterUser>();
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        private async Task LoadCounterUsersAsync(long counterId)
        {
            try
            {
                var data = await _counterUserService.GetCounterUsersAsync(counterId);
                CounterUsers = new ObservableCollection<MCounterUser>(data);
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        // ---- Counter (master) CRUD ----
        private void ResetCounter()
        {
            CurrentCounter = new MCounterNew();
            SelectedCounter = null;
        }

        private async Task SaveCounterAsync()
        {
            if (string.IsNullOrWhiteSpace(CurrentCounter.CounterName))
            {
                System.Windows.MessageBox.Show("Counter Name is required!");
                return;
            }

            try
            {
                bool success = CurrentCounter.Id <= 0
                    ? await _counterService.InsertCounterAsync(CurrentCounter)
                    : await _counterService.UpdateCounterAsync(CurrentCounter);

                if (success)
                {
                    await LoadDataAsync();
                    ResetCounter();
                }
                else
                {
                    System.Windows.MessageBox.Show("The counter could not be saved.");
                }
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        private async Task DeleteCounterAsync()
        {
            if (SelectedCounter == null) return;

            var result = System.Windows.MessageBox.Show(
                "Are you sure you want to delete this counter? All users assigned to it will lose access to it too.",
                "Confirm Delete", System.Windows.MessageBoxButton.YesNo);

            if (result != System.Windows.MessageBoxResult.Yes) return;

            try
            {
                if (await _counterService.DeleteCounterAsync(SelectedCounter.Id))
                {
                    await LoadDataAsync();
                    ResetCounter();
                }
                else
                {
                    System.Windows.MessageBox.Show("The counter could not be deleted.");
                }
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        // ---- Counter User (detail) CRUD ----
        private void ResetCounterUserForm()
        {
            CurrentCounterUser = new MCounterUser { CounterId = SelectedCounter?.Id ?? 0 };
            SelectedCounterUser = null;
            SelectedUser = null;
        }

        private async Task SaveCounterUserAsync()
        {
            if (SelectedCounter == null)
            {
                System.Windows.MessageBox.Show("Please select a Counter first!");
                return;
            }
            if (SelectedUser == null)
            {
                System.Windows.MessageBox.Show("Please select a User!");
                return;
            }
            if (string.IsNullOrWhiteSpace(CurrentCounterUser.Password))
            {
                System.Windows.MessageBox.Show("Password is required!");
                return;
            }

            CurrentCounterUser.CounterId = SelectedCounter.Id;
            CurrentCounterUser.UserId = SelectedUser.Id;

            try
            {
                if (await _counterUserService.ExistsForCounterAndUserAsync(
                        CurrentCounterUser.CounterId, CurrentCounterUser.UserId, CurrentCounterUser.Id))
                {
                    System.Windows.MessageBox.Show("This user is already assigned to this counter!");
                    return;
                }

                bool success = CurrentCounterUser.Id <= 0
                    ? await _counterUserService.InsertCounterUserAsync(CurrentCounterUser)
                    : await _counterUserService.UpdateCounterUserAsync(CurrentCounterUser);

                if (success)
                {
                    await LoadCounterUsersAsync(SelectedCounter.Id);
                    ResetCounterUserForm();
                }
                else
                {
                    System.Windows.MessageBox.Show("The counter user could not be saved.");
                }
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        private async Task DeleteCounterUserAsync()
        {
            if (SelectedCounterUser == null) return;

            var result = System.Windows.MessageBox.Show(
                "Remove this user from the counter?", "Confirm Delete", System.Windows.MessageBoxButton.YesNo);

            if (result != System.Windows.MessageBoxResult.Yes) return;

            try
            {
                if (await _counterUserService.DeleteCounterUserAsync(SelectedCounterUser.Id))
                {
                    await LoadCounterUsersAsync(SelectedCounter.Id);
                    ResetCounterUserForm();
                }
                else
                {
                    System.Windows.MessageBox.Show("The counter user could not be removed.");
                }
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        public CounterViewModel()
        {
            _counterService = new CounterService();
            _counterUserService = new CounterUserService();
            _userAccountService = new UserAccountService();

            CurrentCounter = new MCounterNew();
            CurrentCounterUser = new MCounterUser();

            CounterSaveCommand = new RelayCommand(async _ => await SaveCounterAsync());
            CounterDeleteCommand = new RelayCommand(async _ => await DeleteCounterAsync(), _ => SelectedCounter != null);
            CounterResetCommand = new RelayCommand(_ => ResetCounter());

            CounterUserSaveCommand = new RelayCommand(async _ => await SaveCounterUserAsync());
            CounterUserDeleteCommand = new RelayCommand(async _ => await DeleteCounterUserAsync(), _ => SelectedCounterUser != null);
            CounterUserResetCommand = new RelayCommand(_ => ResetCounterUserForm());

            _ = LoadDataAsync();
        }
    }
}