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
    public class LoginLogoutViewModel : BaseViewModel
    {
        public ICommand LoginLogoutSaveCommand { get; }
        public ICommand LoginLogoutDeleteCommand { get; }
        public ICommand LoginLogoutResetCommand { get; }

        private readonly LoginLogoutService _loginLogoutService;

        private ObservableCollection<MLoginLogout> _loginLogouts;
        public ObservableCollection<MLoginLogout> LoginLogouts
        {
            get => _loginLogouts;
            set => SetProperty(ref _loginLogouts, value);
        }

        private ObservableCollection<MCounterNew> _counters;
        public ObservableCollection<MCounterNew> Counters
        {
            get => _counters;
            set => SetProperty(ref _counters, value);
        }

        private ObservableCollection<MUser> _users;
        public ObservableCollection<MUser> Users
        {
            get => _users;
            set => SetProperty(ref _users, value);
        }

        private MLoginLogout _selectedLoginLogout;
        public MLoginLogout SelectedLoginLogout
        {
            get => _selectedLoginLogout;
            set
            {
                if (SetProperty(ref _selectedLoginLogout, value) && value != null)
                {
                    CurrentLoginLogout = new MLoginLogout
                    {
                        Id = value.Id,
                        CounterId = value.CounterId,
                        UserId = value.UserId,
                        LoginTime = value.LoginTime,
                        LogoutTime = value.LogoutTime,
                        Settlement = value.Settlement
                    };
                    SelectedCounter = Counters?.FirstOrDefault(c => c.Id == value.CounterId);
                    SelectedUser = Users?.FirstOrDefault(u => u.Id == value.UserId);
                }
            }
        }

        private MLoginLogout _currentLoginLogout;
        public MLoginLogout CurrentLoginLogout
        {
            get => _currentLoginLogout;
            set => SetProperty(ref _currentLoginLogout, value);
        }

        private MCounterNew _selectedCounter;
        public MCounterNew SelectedCounter
        {
            get => _selectedCounter;
            set => SetProperty(ref _selectedCounter, value);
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
                Counters = new ObservableCollection<MCounterNew>(await _loginLogoutService.GetCountersAsync());
                Users = new ObservableCollection<MUser>(await _loginLogoutService.GetUsersAsync());
                LoginLogouts = new ObservableCollection<MLoginLogout>(await _loginLogoutService.GetLoginLogoutsAsync());
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        private void Reset()
        {
            CurrentLoginLogout = new MLoginLogout { LoginTime = DateTime.Now };
            SelectedLoginLogout = null;
            SelectedCounter = null;
            SelectedUser = null;
        }

        private async Task SaveAsync()
        {
            if (SelectedCounter == null)
            {
                System.Windows.MessageBox.Show("Please select a Counter!");
                return;
            }
            if (SelectedUser == null)
            {
                System.Windows.MessageBox.Show("Please select a User!");
                return;
            }

            CurrentLoginLogout.CounterId = SelectedCounter.Id;
            CurrentLoginLogout.UserId = SelectedUser.Id;

            try
            {
                bool success;
                if (CurrentLoginLogout.Id <= 0)
                {
                    if (CurrentLoginLogout.LoginTime == default)
                        CurrentLoginLogout.LoginTime = DateTime.Now;
                    success = await _loginLogoutService.InsertLoginLogoutAsync(CurrentLoginLogout);
                }
                else
                {
                    success = await _loginLogoutService.UpdateLoginLogoutAsync(CurrentLoginLogout);
                }

                if (success)
                {
                    await LoadDataAsync();
                    Reset();
                }
                else
                {
                    System.Windows.MessageBox.Show("The record could not be saved.");
                }
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        private async Task DeleteAsync()
        {
            if (SelectedLoginLogout == null) return;

            var result = System.Windows.MessageBox.Show("Are you sure you want to delete this record?", "Confirm Delete", System.Windows.MessageBoxButton.YesNo);
            if (result != System.Windows.MessageBoxResult.Yes) return;

            try
            {
                if (await _loginLogoutService.DeleteLoginLogoutAsync(SelectedLoginLogout.Id))
                {
                    await LoadDataAsync();
                    Reset();
                }
                else
                {
                    System.Windows.MessageBox.Show("The record could not be deleted.");
                }
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        public LoginLogoutViewModel()
        {
            CurrentLoginLogout = new MLoginLogout { LoginTime = DateTime.Now };
            _loginLogoutService = new LoginLogoutService();

            LoginLogoutSaveCommand = new RelayCommand(async _ => await SaveAsync());
            LoginLogoutDeleteCommand = new RelayCommand(async _ => await DeleteAsync(), _ => SelectedLoginLogout != null);
            LoginLogoutResetCommand = new RelayCommand(_ => Reset());

            _ = LoadDataAsync();
        }
    }
}