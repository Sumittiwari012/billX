using MyWPFCRUDApp.Helpers;
using MyWPFCRUDApp.Models;
using MyWPFCRUDApp.Services;
using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows.Input;

namespace MyWPFCRUDApp.ViewModels
{
    public class BankViewModel : BaseViewModel
    {
        public ICommand BankSaveCommand { get; }
        public ICommand BankDeleteCommand { get; }
        public ICommand BankResetCommand { get; }

        private readonly BankAccountService _bankService;

        private ObservableCollection<MBankAccountMaster> _bankAccounts;
        public ObservableCollection<MBankAccountMaster> BankAccounts
        {
            get => _bankAccounts;
            set => SetProperty(ref _bankAccounts, value);
        }

        private MBankAccountMaster _selectedAccount;
        public MBankAccountMaster SelectedAccount
        {
            get => _selectedAccount;
            set
            {
                if (SetProperty(ref _selectedAccount, value) && value != null)
                    MBankAccount = value;
            }
        }

        private MBankAccountMaster _mBankAccount;
        public MBankAccountMaster MBankAccount
        {
            get => _mBankAccount;
            set => SetProperty(ref _mBankAccount, value);
        }

        public async Task LoadDataAsync()
        {
            try
            {
                BankAccounts = new ObservableCollection<MBankAccountMaster>(
                    await _bankService.GetAccountNumberAsync());
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Could not load bank accounts.\n{ex.Message}",
                    "Error", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        private void Reset()
        {
            MBankAccount = new MBankAccountMaster();
            SelectedAccount = null;
        }

        private async Task SaveAsync()
        {
            if (string.IsNullOrWhiteSpace(MBankAccount.AccountNumber))
            {
                System.Windows.MessageBox.Show("Account Number is required!");
                return;
            }

            try
            {
                bool success;
                if (MBankAccount.Id <= 0)
                    success = await _bankService.InsertAccountNumberAsync(MBankAccount);
                else
                    success = await _bankService.UpdateUnitAsync(MBankAccount);

                if (success)
                {
                    await LoadDataAsync();
                    Reset();
                }
                else
                {
                    System.Windows.MessageBox.Show(
                        "Failed to save. The account number may already exist.",
                        "Error", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Could not reach the server.\n{ex.Message}",
                    "Error", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        private async Task DeleteAsync()
        {
            if (SelectedAccount == null) return;

            var result = System.Windows.MessageBox.Show(
                "Are you sure you want to delete this bank account?",
                "Confirm Delete",
                System.Windows.MessageBoxButton.YesNo);

            if (result != System.Windows.MessageBoxResult.Yes) return;

            try
            {
                if (await _bankService.DeleteUnitAsync(SelectedAccount.Id))
                {
                    await LoadDataAsync();
                    Reset();
                }
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Could not reach the server.\n{ex.Message}",
                    "Error", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }

        public BankViewModel()
        {
            MBankAccount = new MBankAccountMaster();
            _bankService = new BankAccountService();

            BankSaveCommand = new RelayCommand(async _ => await SaveAsync());
            BankDeleteCommand = new RelayCommand(async _ => await DeleteAsync(), _ => SelectedAccount != null);
            BankResetCommand = new RelayCommand(_ => Reset());

            _ = LoadDataAsync();
        }
    }
}