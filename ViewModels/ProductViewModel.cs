using ClosedXML.Excel;
using ExcelDataReader;
using Microsoft.Win32;
using MyWPFCRUDApp.Helpers;
using MyWPFCRUDApp.Models;
using MyWPFCRUDApp.Services;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using static MyWPFCRUDApp.Services.ProductService;
using static MyWPFCRUDApp.Services.SubCategoryService;

namespace MyWPFCRUDApp.ViewModels
{
    public class ProductViewModel : BaseViewModel
    {
        // ─── Commands ──────────────────────────────────────────────────────────
        public ICommand ProductSaveCommand { get; }
        public ICommand ProductDeleteCommand { get; }
        public ICommand ProductResetCommand { get; }
        public ICommand ImportExcelCommand => new RelayCommand(_ => ExecuteImportWizard());
        public ICommand ExportExcelCommand => new RelayCommand(_ => ExportToExcel());
        public ICommand DeleteSelectedCommand => new RelayCommand(_ => DeleteSelected(), _ => CheckedProducts.Any());
        public ICommand ClearSelectionCommand => new RelayCommand(_ => ClearSelection());

        // ─── Filtering ─────────────────────────────────────────────────────────
        // The column/value pair chosen via the Filter window (FilterProductsWindow).
        // Kept separate from the barcode search box so the two can combine instead
        // of silently overwriting each other's result.
        private (string FieldKey, string Value)? _activeColumnFilter;

        private bool _isFilterActive;
        public bool IsFilterActive
        {
            get => _isFilterActive;
            private set
            {
                if (SetProperty(ref _isFilterActive, value))
                    OnPropertyChanged(nameof(ClearFilterVisibility));
            }
        }

        public Visibility ClearFilterVisibility =>
            IsFilterActive ? Visibility.Visible : Visibility.Collapsed;

        // Read-only view of the master list for the filter window to build its
        // "distinct values" dropdown from — never mutated by the window itself.
        public IReadOnlyList<ProductDisplayModel> AllProductsSnapshot => _allProducts;

        private long _quantity;
        public long Quantity
        {
            get => _quantity;
            set
            {
                if (_quantity != value)
                {
                    _quantity = value;
                    OnPropertyChanged();
                }
            }
        }
        // Master, unfiltered list — the source of truth for both the live barcode
        // filter and the column filter. Products is always derived from this via
        // RecomputeVisibleProducts(), never edited directly.
        private List<ProductDisplayModel> _allProducts = new();

        // True while the grid is showing the full, unfiltered list. Lets
        // RecomputeVisibleProducts() skip rebuilding thousands of grid rows when nothing
        // would change (e.g. every Reset / "next barcode" refresh).
        private bool _showingAllProducts;

        // The barcode auto-generated for the next new product. Restored into
        // BarcodeInput whenever the user clears the textbox entirely.
        private string _lastGeneratedBarcode = string.Empty;
        private long _quantityInput;
        public long QuantityInput
        {
            get => _quantityInput;
            set => SetProperty(ref _quantityInput, value);
        }

        // ─── Services ──────────────────────────────────────────────────────────
        private readonly ProductService _productService;
        private readonly CategoryService _categoryService;
        private readonly SubCategoryService _subCategoryService;
        private readonly UnitService _unitService;

        // ─── Product List (DataGrid) ───────────────────────────────────────────
        private ObservableCollection<ProductDisplayModel> _products;
        public ObservableCollection<ProductDisplayModel> Products
        {
            get => _products;
            set
            {
                // Any assignment invalidates the "showing everything" shortcut; the code that
                // knows it just assigned the full list sets the flag again right afterwards.
                if (SetProperty(ref _products, value))
                    _showingAllProducts = false;
            }
        }

        // ─── Multi-select tracking ─────────────────────────────────────────────
        // The code-behind calls SyncSelectedItems() on SelectionChanged.
        private List<ProductDisplayModel> _checkedProducts = new();
        public IReadOnlyList<ProductDisplayModel> CheckedProducts => _checkedProducts;

        public void SyncSelectedItems(List<ProductDisplayModel> selected)
        {
            _checkedProducts = selected;
            OnPropertyChanged(nameof(SelectedCountText));
            OnPropertyChanged(nameof(MultiSelectBarVisibility));
            CommandManager.InvalidateRequerySuggested();
        }

        public string SelectedCountText =>
            _checkedProducts.Count > 0
                ? $"{_checkedProducts.Count} product(s) selected"
                : string.Empty;

        public Visibility MultiSelectBarVisibility =>
            _checkedProducts.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

        // "Select All" header checkbox support
        private bool? _allSelected = false;
        public bool? AllSelected
        {
            get => _allSelected;
            set
            {
                if (SetProperty(ref _allSelected, value))
                {
                    bool select = value.GetValueOrDefault();
                    if (Products != null)
                    {
                        foreach (var p in Products)
                            p.IsSelected = select;
                    }
                }
            }
        }
        // ─── Barcode entry — drives the live filter as the user types ─────────
        private string _barcodeInput = string.Empty;
        public string BarcodeInput
        {
            get => _barcodeInput;
            set
            {
                if (SetProperty(ref _barcodeInput, value))
                {
                    MProduct.Barcode = value;
                    FilterProductsByBarcode(value);
                }
            }
        }

        // Delegates to RecomputeVisibleProducts() so the barcode search combines
        // with any active column filter instead of overwriting it.
        private void FilterProductsByBarcode(string barcodeText)
        {
            if (_allProducts == null) return;

            if (string.IsNullOrWhiteSpace(barcodeText))
            {
                // Box was cleared — recompute (column filter, if any, still
                // applies), and bring back whatever barcode was waiting before
                // the user started typing.
                RecomputeVisibleProducts();

                if (!string.IsNullOrWhiteSpace(_lastGeneratedBarcode))
                    BarcodeInput = _lastGeneratedBarcode;   // re-enters setter once; non-empty, so no further recursion
                return;
            }

            RecomputeVisibleProducts();
        }

        // Single place that combines the column filter (Filter button) with the
        // live barcode search box, so neither one silently undoes the other.
        private void RecomputeVisibleProducts()
        {
            if (_allProducts == null) return;

            IEnumerable<ProductDisplayModel> query = _allProducts;

            if (_activeColumnFilter.HasValue)
            {
                var (fieldKey, value) = _activeColumnFilter.Value;
                query = query.Where(p => string.Equals(GetFieldValue(p, fieldKey), value, StringComparison.OrdinalIgnoreCase));
            }

            // Only treat the barcode box as an active search when it holds
            // something the user actually typed — NOT the auto-generated
            // "next barcode" placeholder.
            bool isUserBarcodeSearch =
                !string.IsNullOrWhiteSpace(_barcodeInput) &&
                !string.Equals(_barcodeInput, _lastGeneratedBarcode, StringComparison.OrdinalIgnoreCase);

            if (isUserBarcodeSearch)
                query = query.Where(p => !string.IsNullOrEmpty(p.Barcode) &&
                                          p.Barcode.IndexOf(_barcodeInput, StringComparison.OrdinalIgnoreCase) >= 0);

            // Nothing narrows the list and the grid already shows all of it: nothing to do.
            bool showingAll = !_activeColumnFilter.HasValue && !isUserBarcodeSearch;
            if (showingAll && _showingAllProducts && Products != null)
                return;

            var result = query.ToList();

            // "Found nothing → show everything so a new barcode can be typed",
            // but only when the barcode box is the active narrowing factor and
            // no column filter is applied.
            if (!result.Any() && isUserBarcodeSearch && !_activeColumnFilter.HasValue)
                result = _allProducts;

            Products = new ObservableCollection<ProductDisplayModel>(result);
            _showingAllProducts = showingAll;
        }

        // Single place that knows how to pull each filterable field off a
        // ProductDisplayModel — keep this in sync with FilterProductsWindow's
        // own copy of this switch.
        private static string GetFieldValue(ProductDisplayModel p, string fieldKey) => fieldKey switch
        {
            "ProductName" => p.ProductName,
            "Barcode" => p.Barcode,
            "CategoryName" => p.CategoryName,
            "SubCategoryName" => p.SubCategoryName,
            "UnitName" => p.UnitName,
            "Colour" => p.Colour,
            "Size" => p.Size,
            "HSNCode" => p.HSNCode,
            "Rack" => p.Rack?.ToString(),
            "OpeningStock" => p.OpeningStock?.ToString(),
            _ => null
        };

        public void ApplyProductFilter(string fieldKey, string value)
        {
            if (_allProducts == null || string.IsNullOrEmpty(fieldKey) || value == null) return;

            _activeColumnFilter = (fieldKey, value);
            IsFilterActive = true;
            RecomputeVisibleProducts();
        }

        public void ClearProductFilter()
        {
            _activeColumnFilter = null;
            IsFilterActive = false;
            RecomputeVisibleProducts();
        }

        // ─── Column Visibility ─────────────────────────────────────────────────
        public ObservableCollection<ProductColumnOption> ProductColumns { get; } = new();

        private void InitProductColumns()
        {
            var cols = new[]
            {
                ("Barcode",         "Barcode"),
                ("ProductCode",     "Product Code"),
                ("ProductName",     "Product Name"),
                ("CategoryName",    "Category"),
                ("SubCategoryName", "SubCategory"),
                ("Quantity",        "Quantity"),

                ("PurchasePrice",   "Purchase"),
                ("RetailSalePrice", "Sale"),
                ("MRP",             "MRP"),
                ("CGST",            "CGST"),
                ("SGST",            "SGST"),
                ("IGST",            "IGST"),
                ("UnitName",        "Unit"),
                ("Size",            "Size"),
                ("Colour",          "Colour"),
                ("Rack",            "Rack"),
                ("OpeningStock",    "Opening Stock"),
                ("HSNCode",         "HSN"),
                ("DiscountPercentage","DiscountPercentage")
            };

            foreach (var (key, header) in cols)
                ProductColumns.Add(new ProductColumnOption { Key = key, Header = header, IsVisible = true });
        }

        // ─── Excel Mapping ─────────────────────────────────────────────────────
        private ObservableCollection<string> _excelHeaders;
        public ObservableCollection<string> ExcelHeaders
        {
            get => _excelHeaders;
            set => SetProperty(ref _excelHeaders, value);
        }

        public ObservableCollection<ColumnMapping> Mappings { get; set; } = new();

        // ─── Selected Row ──────────────────────────────────────────────────────
        private ProductDisplayModel _selectedProduct;
        public ProductDisplayModel SelectedProduct
        {
            get => _selectedProduct;
            set
            {
                if (SetProperty(ref _selectedProduct, value) && value != null)
                {
                    MProduct = new MProducts
                    {
                        Id = value.Id,
                        ProductCode = value.ProductCode,
                        ProductName = value.ProductName,
                        Barcode = value.Barcode,
                        CategoryId = value.CategoryId,
                        SubCategoryId = value.SubCategoryId,
                        UnitId = value.UnitId,
                        PurchasePrice = value.PurchasePrice,
                        RetailSalePrice = value.RetailSalePrice,
                        WholesalePrice = value.WholesalePrice,
                        MRP = value.MRP,
                        DiscountPercentage = value.DiscountPercentage,
                        CGST = value.CGST,
                        SGST = value.SGST,
                        IGST = value.IGST,
                        CESS = value.CESS,
                        HSNCode = value.HSNCode,
                        PartGroup = value.PartGroup,
                        Description = value.Description,
                        Godown = value.Godown,
                        Rack = value.Rack,
                        OpeningStock = value.OpeningStock,
                        Batch = value.Batch,
                        MfgDate = value.MfgDate,
                        ExpDate = value.ExpDate,
                        Size = value.Size,
                        Colour = value.Colour,
                        IMEI1 = value.IMEI1,
                        IMEI2 = value.IMEI2,
                    };

                    // Reflect the barcode in the textbox WITHOUT re-triggering the
                    // live filter — otherwise clicking a row would narrow the grid
                    // down to just that single product.
                    _barcodeInput = value.Barcode ?? string.Empty;
                    OnPropertyChanged(nameof(BarcodeInput));

                    SelectedCategory = Categories.FirstOrDefault(c => c.Id == value.CategoryId);
                    SelectedSubCategory = FilteredSubCategories.FirstOrDefault(s => s.Id == value.SubCategoryId);
                    SelectedUnit = Units.FirstOrDefault(u => u.Id == value.UnitId);

                    _quantityInput = value.Quantity;
                    OnPropertyChanged(nameof(QuantityInput));
                }
            }
        }

        // ─── Form Model ────────────────────────────────────────────────────────
        private MProducts _mProduct;
        public MProducts MProduct
        {
            get => _mProduct;
            set
            {
                if (SetProperty(ref _mProduct, value))
                {
                    // Reset percentages when product changes
                    WholesalePricePercentage = 0;
                    MRPPercentage = 0;
                }
            }
        }

        // ─── Price Percentage Auto-Calculation ──────────────────────────────
        private double _wholesalePricePercentage = 0;
        public double WholesalePricePercentage
        {
            get => _wholesalePricePercentage;
            set
            {
                if (SetProperty(ref _wholesalePricePercentage, value))
                    RecalculateWholesalePrice();
            }
        }

        private double _mrpPercentage = 0;
        public double MRPPercentage
        {
            get => _mrpPercentage;
            set
            {
                if (SetProperty(ref _mrpPercentage, value))
                    RecalculateMRP();
            }
        }

        // Auto-calculate wholesale price from purchase price and percentage
        private void RecalculateWholesalePrice()
        {
            if (MProduct != null && MProduct.PurchasePrice > 0 && WholesalePricePercentage > 0)
            {
                MProduct.WholesalePrice = MProduct.PurchasePrice * ((decimal)WholesalePricePercentage / 100);
                OnPropertyChanged(nameof(MProduct));
            }
        }

        // Auto-calculate MRP from purchase price and percentage
        private void RecalculateMRP()
        {
            if (MProduct != null && MProduct.PurchasePrice > 0 && MRPPercentage > 0)
            {
                MProduct.MRP = MProduct.PurchasePrice * ((decimal)MRPPercentage / 100);
                OnPropertyChanged(nameof(MProduct));
            }
        }

        // ─── Category Dropdown ─────────────────────────────────────────────────
        private ObservableCollection<MCategory> _categories;
        public ObservableCollection<MCategory> Categories
        {
            get => _categories;
            set => SetProperty(ref _categories, value);
        }

        private MCategory _selectedCategory;
        public MCategory SelectedCategory
        {
            get => _selectedCategory;
            set
            {
                if (SetProperty(ref _selectedCategory, value))
                {
                    if (value != null)
                    {
                        MProduct.CategoryId = value.Id;
                        FilteredSubCategories = new ObservableCollection<MSubCategory>(
                            _allSubCategories.Where(s => s.CategoryId == value.Id));
                    }
                    else
                    {
                        FilteredSubCategories = new ObservableCollection<MSubCategory>();
                    }
                    SelectedSubCategory = null;
                }
            }
        }

        // ─── SubCategory Dropdown ──────────────────────────────────────────────
        private List<MSubCategory> _allSubCategories = new();

        // Full, unfiltered SubCategory list — used by the bulk-edit panel.
        public IReadOnlyList<MSubCategory> AllSubCategories => _allSubCategories;

        private ObservableCollection<MSubCategory> _filteredSubCategories;
        public ObservableCollection<MSubCategory> FilteredSubCategories
        {
            get => _filteredSubCategories;
            set => SetProperty(ref _filteredSubCategories, value);
        }

        private MSubCategory _selectedSubCategory;
        public MSubCategory SelectedSubCategory
        {
            get => _selectedSubCategory;
            set
            {
                if (SetProperty(ref _selectedSubCategory, value) && value != null)
                    MProduct.SubCategoryId = value.Id;
            }
        }

        // ─── Unit Dropdown ─────────────────────────────────────────────────────
        private ObservableCollection<MUnit> _units;
        public ObservableCollection<MUnit> Units
        {
            get => _units;
            set => SetProperty(ref _units, value);
        }

        private MUnit _selectedUnit;
        public MUnit SelectedUnit
        {
            get => _selectedUnit;
            set
            {
                if (SetProperty(ref _selectedUnit, value) && value != null)
                    MProduct.UnitId = value.Id;
            }
        }

        // ─── Constructor ───────────────────────────────────────────────────────
        public ProductViewModel()
        {
            _productService = new ProductService();
            _categoryService = new CategoryService();
            _subCategoryService = new SubCategoryService();
            _unitService = new UnitService();

            MProduct = new MProducts();
            FilteredSubCategories = new ObservableCollection<MSubCategory>();

            ProductSaveCommand = new RelayCommand(_ => Save());
            ProductDeleteCommand = new RelayCommand(_ => Delete(), _ => SelectedProduct != null || CheckedProducts.Any());
            ProductResetCommand = new RelayCommand(_ => Reset());

            InitProductColumns();

            // Open the screen immediately; the dropdowns, product list and next barcode
            // fill in as soon as the server answers (the UI thread is no longer blocked).
            _ = InitializeDataAsync();
        }

        private bool _isLoading;
        public bool IsLoading
        {
            get => _isLoading;
            private set => SetProperty(ref _isLoading, value);
        }

        // The five server calls this screen needs are independent, so they all start at once.
        // Runs on the UI thread between awaits, so it is safe to touch bound collections here.
        private async Task InitializeDataAsync()
        {
            IsLoading = true;
            try
            {
                var categoriesTask = Task.Run(() => _categoryService.GetCategory());
                var subCategoriesTask = Task.Run(() => _subCategoryService.GetSubCategoryList());
                var unitsTask = Task.Run(() => _unitService.GetUnit());
                var productsTask = Task.Run(() => _productService.GetProductDisplay());
                var barcodeTask = Task.Run(() => FetchLastAutoBarcode());

                // Small lists first, so the form dropdowns work while the big list is still loading.
                ApplyDropdownData(await categoriesTask, await subCategoriesTask, await unitsTask);
                ApplyProducts(await productsTask);
                GenerateNextBarcode(await barcodeTask);   // pre-fill barcode for the first new product
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not load products: " + ex.Message, "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsLoading = false;
            }
        }

        // ─── Dropdown data ─────────────────────────────────────────────────────
        private void ApplyDropdownData(
            IEnumerable<MCategory> categories,
            List<MSubCategory> subCategories,
            IEnumerable<MUnit> units)
        {
            Categories = new ObservableCollection<MCategory>(categories);
            _allSubCategories = subCategories;
            Units = new ObservableCollection<MUnit>(units);
        }

        // ─── LoadData ──────────────────────────────────────────────────────────
        public void LoadData() => ApplyProducts(_productService.GetProductDisplay());

        // Same as LoadData() but does not freeze the window while the list downloads.
        // Prefer this from the view's Loaded event / refresh buttons.
        public async Task LoadDataAsync()
        {
            IsLoading = true;
            try { ApplyProducts(await _productService.GetProductDisplayAsync()); }
            finally { IsLoading = false; }
        }

        // Reload the product list and the next barcode together (one round trip instead of two),
        // then reset the form. Used after delete (a save now refreshes only the one row).
        private void ReloadAndReset()
        {
            var productsTask = Task.Run(() => _productService.GetProductDisplay());
            var barcodeTask = Task.Run(() => FetchLastAutoBarcode());

            ApplyProducts(productsTask.GetAwaiter().GetResult());
            Reset(barcodeTask.GetAwaiter().GetResult());
        }

        private void ApplyProducts(List<ProductDisplayModel> loaded)
        {
            if (_allProducts != null)
            {
                foreach (var p in _allProducts)
                    p.PropertyChanged -= Product_PropertyChanged;
            }

            _allProducts = loaded;

            // A fresh load always shows everything — any filter that was
            // active before this reload no longer applies to the new data.
            _activeColumnFilter = null;
            IsFilterActive = false;

            Products = new ObservableCollection<ProductDisplayModel>(_allProducts);
            _showingAllProducts = true;

            foreach (var p in _allProducts)
                p.PropertyChanged += Product_PropertyChanged;

            _checkedProducts.Clear();
            OnPropertyChanged(nameof(SelectedCountText));
            OnPropertyChanged(nameof(MultiSelectBarVisibility));
        }

        // Swaps ONE freshly-saved row into the existing lists instead of reloading
        // the whole product list from the server.
        private void ApplySavedProduct(ProductDisplayModel? fresh)
        {
            if (fresh == null) { LoadData(); return; }   // fallback: full reload

            fresh.PropertyChanged += Product_PropertyChanged;

            int i = _allProducts.FindIndex(x => x.Id == fresh.Id);
            ProductDisplayModel? old = null;
            if (i >= 0)
            {
                old = _allProducts[i];
                old.PropertyChanged -= Product_PropertyChanged;
                _allProducts[i] = fresh;
            }
            else
            {
                _allProducts.Add(fresh);
            }

            _checkedProducts = _allProducts.Where(x => x.IsSelected).ToList();
            OnPropertyChanged(nameof(SelectedCountText));
            OnPropertyChanged(nameof(MultiSelectBarVisibility));

            int j = old != null && Products != null ? Products.IndexOf(old) : -1;
            if (j >= 0)
            {
                Products[j] = fresh;              // in place: the grid updates just that row
            }
            else
            {
                _showingAllProducts = false;      // new row: rebuild the visible list
                RecomputeVisibleProducts();
            }
        }

        // ─── Selection tracking — driven by each row's checkbox ────────────────
        private void Product_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(ProductDisplayModel.IsSelected)) return;

            _checkedProducts = _allProducts.Where(p => p.IsSelected).ToList();
            OnPropertyChanged(nameof(SelectedCountText));
            OnPropertyChanged(nameof(MultiSelectBarVisibility));
            CommandManager.InvalidateRequerySuggested();
        }


        // Server call only (safe to run on a background thread). Ok = false when the server
        // couldn't be reached, in which case the barcode box is simply left blank.
        private (bool Ok, string Last) FetchLastAutoBarcode()
        {
            try { return (true, _productService.GetLastAutoBarcode()); }
            catch { return (false, null); }
        }

        private void GenerateNextBarcode() => GenerateNextBarcode(FetchLastAutoBarcode());

        private void GenerateNextBarcode((bool Ok, string Last) fetched)
        {
            if (!fetched.Ok) return;   // DB unavailable – leave blank

            try
            {
                string lastBarcode = fetched.Last;
                string prefix = "GR";
                long nextNumber = 1;

                if (!string.IsNullOrWhiteSpace(lastBarcode))
                {
                    var match = System.Text.RegularExpressions.Regex.Match(lastBarcode, @"^([A-Za-z]+)(\d+)$");
                    if (match.Success)
                    {
                        prefix = match.Groups[1].Value;
                        nextNumber = long.Parse(match.Groups[2].Value) + 1;
                    }
                }

                string generated = $"{prefix}{nextNumber}";
                _lastGeneratedBarcode = generated;
                BarcodeInput = generated;
            }
            catch { /* DB unavailable – leave blank */ }
        }

        // Puts the waiting "next barcode" back into the box and the form model,
        // even when the box already shows the same text (the setter would skip that).
        private void RestoreGeneratedBarcode()
        {
            if (string.IsNullOrWhiteSpace(_lastGeneratedBarcode)) return;

            _barcodeInput = _lastGeneratedBarcode;
            OnPropertyChanged(nameof(BarcodeInput));
            MProduct.Barcode = _lastGeneratedBarcode;
            RecomputeVisibleProducts();
        }

        // ─── Save ──────────────────────────────────────────────────────────────
        // Runs the server calls off the UI thread, and refreshes only the saved row
        // instead of reloading the whole product list.
        private async void Save()
        {
            try
            {
                // A product must have a name — nothing is processed without one.
                if (string.IsNullOrWhiteSpace(MProduct.ProductName))
                {
                    MessageBox.Show("At least a product name is required to add a product.",
                        "Name Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var p = MProduct;
                long qtyInput = QuantityInput;
                var selected = SelectedProduct;   // null for a new product

                if (string.IsNullOrWhiteSpace(p.Barcode))
                    p.Barcode = $"M{await Task.Run(() => _productService.GetProductCount()) + 1}";

                // Default Category/SubCategory/Unit to first available if not selected
                if (p.CategoryId <= 0)
                    p.CategoryId = Categories.FirstOrDefault()?.Id ?? 1;
                if (p.SubCategoryId <= 0)
                    p.SubCategoryId = _allSubCategories.FirstOrDefault()?.Id ?? 1;
                if (p.UnitId <= 0)
                    p.UnitId = Units.FirstOrDefault()?.Id ?? 1;

                bool isNew = p.Id <= 0;

                // Opening stock already recorded for this product (0 for a new one).
                // Taken from the row already in memory — no server call needed.
                double previousOpening = selected?.OpeningStock ?? 0;

                // Never insert a second row for a barcode that already exists —
                // if one is found, treat this Save as an update to that record.
                // Only a NEW product needs this check.
                if (isNew)
                {
                    var existing = await Task.Run(() => _productService.GetByBarcode(p.Barcode));
                    if (existing != null)
                    {
                        p.Id = existing.Id;
                        isNew = false;
                        previousOpening = existing.OpeningStock ?? 0;
                    }
                }

                // The API applies opening-stock changes to current stock itself (on Create and
                // on Update), so AddQuantity must NOT be called for them — that double-counts.
                long openingDelta = (long)Math.Round((p.OpeningStock ?? 0) - previousOpening);
                bool qtyChanged = isNew
                    ? qtyInput > 0
                    : (selected == null || selected.Quantity != qtyInput);
                string barcode = p.Barcode;

                (bool ok, bool qtyOk, ProductDisplayModel? fresh) = await Task.Run<(bool, bool, ProductDisplayModel?)>(() =>
                {
                    bool saved = isNew ? _productService.InsertProduct(p) : _productService.UpdateProduct(p);
                    if (!saved) return (false, true, null);

                    bool q = true;
                    if (qtyChanged)
                    {
                        q = isNew
                            // new stock row already starts at the opening stock; add the typed quantity on top
                            ? _productService.AddToProductQuantity(barcode, qtyInput)
                            // typed quantity replaces stock; keep the opening-stock change on top of it
                            : _productService.SetProductQuantity(barcode, qtyInput + openingDelta);
                    }

                    // ONE small call for the saved row instead of GetAll for every product.
                    return (true, q, _productService.GetDisplayByBarcode(barcode));
                });

                if (!ok)
                {
                    MessageBox.Show("Failed to save. " + (_productService.LastError ?? "Barcode may already exist."));
                    return;
                }

                if (!qtyOk)
                    MessageBox.Show("Product saved, but quantity update failed.", "Warning",
                        MessageBoxButton.OK, MessageBoxImage.Warning);

                ApplySavedProduct(fresh);

                // Reset the form; the next barcode is worked out locally (no server call).
                bool usedGenerated = string.Equals(barcode, _lastGeneratedBarcode, StringComparison.OrdinalIgnoreCase);
                ResetForm();
                if (isNew && usedGenerated)
                    GenerateNextBarcode((true, barcode));   // "GR7809" -> "GR7810"
                else
                    RestoreGeneratedBarcode();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Save failed: " + ex.Message, "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public ICommand UpdateQuantityCommand => new RelayCommand(p => UpdateQuantity(p as ProductDisplayModel));

        private void UpdateQuantity(ProductDisplayModel row)
        {
            if (row == null) return;

            bool ok = _productService.SetProductQuantity(row.Barcode, row.Quantity);
            if (ok)
                LoadData();   // refresh so the grid reflects the persisted value
            else
                MessageBox.Show($"Failed to update quantity for '{row.ProductName}'.",
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        // ─── Save Purchase Batch Order ─────────────────────────────────────────
        public bool SavePurchaseBatchOrder(ProductDisplayModel product)
        {
            if (product == null || string.IsNullOrWhiteSpace(product.Barcode)) return false;

            bool ok = _productService.SavePurchaseBatchOrder(
                product.Barcode, product.PurchaseBatches.Select(b => b.Source));

            if (!ok)
                MessageBox.Show("Failed to save order: " + (_productService.LastError ?? "unknown error"),
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            return ok;
        }

        // ─── Delete (single OR multiple, depending on checkbox state) ──────────
        private void Delete()
        {
            // If any rows are checked via the checkbox column, treat this as a
            // bulk delete and ignore whichever single row happens to be selected.
            if (_checkedProducts.Any())
            {
                var result = MessageBox.Show(
                    $"Delete {_checkedProducts.Count} selected product(s)? This cannot be undone.",
                    "Confirm Bulk Delete", MessageBoxButton.YesNo, MessageBoxImage.Warning);

                if (result != MessageBoxResult.Yes) return;

                int deleted = 0;
                foreach (var p in _checkedProducts.ToList())
                {
                    if (_productService.DeleteProduct(p.Id)) deleted++;
                }

                MessageBox.Show($"{deleted} product(s) deleted.");
                ReloadAndReset();   // also clears _checkedProducts internally
                return;
            }

            // No checkboxes ticked — fall back to single-row delete
            if (SelectedProduct == null) return;

            var singleResult = MessageBox.Show(
                "Are you sure you want to delete this product?",
                "Confirm Delete", MessageBoxButton.YesNo);

            if (singleResult == MessageBoxResult.Yes)
            {
                if (_productService.DeleteProduct(SelectedProduct.Id))
                    ReloadAndReset();
            }
        }

        // ─── Delete Selected (multi) ───────────────────────────────────────────
        private void DeleteSelected()
        {
            if (!_checkedProducts.Any()) return;

            var result = MessageBox.Show(
                $"Delete {_checkedProducts.Count} selected product(s)? This cannot be undone.",
                "Confirm Bulk Delete", MessageBoxButton.YesNo, MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes) return;

            int deleted = 0;
            foreach (var p in _checkedProducts.ToList())
            {
                if (_productService.DeleteProduct(p.Id)) deleted++;
            }

            MessageBox.Show($"{deleted} product(s) deleted.");
            _checkedProducts.Clear();
            OnPropertyChanged(nameof(SelectedCountText));
            OnPropertyChanged(nameof(MultiSelectBarVisibility));
            ReloadAndReset();
        }

        // ─── Clear Selection ───────────────────────────────────────────────────
        private void ClearSelection()
        {
            _checkedProducts.Clear();
            OnPropertyChanged(nameof(SelectedCountText));
            OnPropertyChanged(nameof(MultiSelectBarVisibility));
        }

        // ─── Reset ─────────────────────────────────────────────────────────────
        // Clears the form only — no server call.
        private void ResetForm()
        {
            MProduct = new MProducts();
            SelectedProduct = null;
            SelectedCategory = null;
            SelectedSubCategory = null;
            SelectedUnit = null;
            QuantityInput = 0;
            FilteredSubCategories = new ObservableCollection<MSubCategory>();
        }

        // prefetchedBarcode: pass the result of FetchLastAutoBarcode() when it was already fetched
        // (ReloadAndReset does this); omit it to fetch the next barcode here.
        private void Reset((bool Ok, string Last)? prefetchedBarcode = null)
        {
            ResetForm();

            if (prefetchedBarcode.HasValue)
                GenerateNextBarcode(prefetchedBarcode.Value);
            else
                GenerateNextBarcode();
        }

        // ─── Export to Excel ───────────────────────────────────────────────────
        private void ExportToExcel()
        {
            if (Products == null || !Products.Any())
            {
                MessageBox.Show("No products to export.");
                return;
            }

            var sfd = new SaveFileDialog
            {
                Filter = "Excel Files|*.xlsx",
                FileName = $"Products_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx"
            };
            if (sfd.ShowDialog() != true) return;

            try
            {
                using var wb = new XLWorkbook();
                var ws = wb.Worksheets.Add("Products");

                // Only export visible columns (respect the column toggle)
                var visibleKeys = ProductColumns
                    .Where(c => c.IsVisible)
                    .Select(c => c.Key)
                    .ToList();

                // Header row
                int col = 1;
                foreach (var key in visibleKeys)
                {
                    var colOpt = ProductColumns.First(c => c.Key == key);
                    ws.Cell(1, col).Value = colOpt.Header;
                    ws.Cell(1, col).Style.Font.Bold = true;
                    ws.Cell(1, col).Style.Fill.BackgroundColor = XLColor.FromHtml("#1F3A5F");
                    ws.Cell(1, col).Style.Font.FontColor = XLColor.White;
                    col++;
                }

                // Data rows
                int row = 2;
                foreach (var p in Products)
                {
                    col = 1;
                    foreach (var key in visibleKeys)
                    {
                        object? val = key switch
                        {
                            "Barcode" => p.Barcode,
                            "ProductCode" => p.ProductCode,
                            "ProductName" => p.ProductName,
                            "CategoryName" => p.CategoryName,
                            "SubCategoryName" => p.SubCategoryName,
                            "Quantity" => p.Quantity,
                            "PurchasePrice" => p.PurchasePrice,
                            "RetailSalePrice" => p.RetailSalePrice,
                            "MRP" => p.MRP,
                            "CGST" => p.CGST,
                            "SGST" => p.SGST,
                            "IGST" => p.IGST,
                            "UnitName" => p.UnitName,
                            "Size" => p.Size,
                            "Colour" => p.Colour,
                            "Rack" => p.Rack,                  // long? — null stays blank
                            "OpeningStock" => p.OpeningStock,  // double? — null stays blank
                            "HSNCode" => p.HSNCode,
                            _ => null
                        };
                        if (val != null) ws.Cell(row, col).Value = val.ToString();
                        col++;
                    }
                    row++;
                }

                // Auto-fit columns
                ws.Columns().AdjustToContents();

                // Freeze header row
                ws.SheetView.FreezeRows(1);

                wb.SaveAs(sfd.FileName);
                MessageBox.Show($"Exported {Products.Count} products successfully.", "Export Complete",
                                MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Export failed: " + ex.Message);
            }
        }

        // ─── Bulk Column Update ─────────────────────────────────────────────────
        // Applies any number of (field, value) pairs — picked in
        // BulkEditColumnsWindow — to every currently-checked product.
        public void ApplyBulkColumnUpdates(List<BulkFieldUpdate> updates)
        {
            if (updates == null || !updates.Any() || !_checkedProducts.Any()) return;

            var quantityUpdate = updates.FirstOrDefault(u => u.FieldKey == "Quantity");
            var productFieldUpdates = updates.Where(u => u.FieldKey != "Quantity").ToList();

            int updatedCount = 0;
            foreach (var p in _checkedProducts.ToList())
            {
                // Load the FULL row (every MProducts column) so UpdateProduct
                // never blanks out fields the display model doesn't carry.
                var full = _productService.GetByBarcode(p.Barcode);
                if (full == null) continue;

                double previousOpeningStock = full.OpeningStock ?? 0;

                foreach (var upd in productFieldUpdates)
                {
                    switch (upd.FieldKey)
                    {
                        case "CategoryId":
                            if (upd.Value is MCategory cat) full.CategoryId = cat.Id;
                            break;
                        case "SubCategoryId":
                            if (upd.Value is MSubCategory sub) full.SubCategoryId = sub.Id;
                            break;
                        case "UnitId":
                            if (upd.Value is MUnit unit) full.UnitId = unit.Id;
                            break;
                        case "PurchasePrice":
                            if (decimal.TryParse(upd.Value?.ToString(), out var pp)) full.PurchasePrice = pp;
                            break;
                        case "RetailSalePrice":
                            if (decimal.TryParse(upd.Value?.ToString(), out var rsp)) full.RetailSalePrice = rsp;
                            break;
                        case "MRP":
                            if (decimal.TryParse(upd.Value?.ToString(), out var mrp)) full.MRP = mrp;
                            break;
                        case "CGST":
                            if (double.TryParse(upd.Value?.ToString(), out var cgst)) full.CGST = cgst;
                            break;
                        case "SGST":
                            if (double.TryParse(upd.Value?.ToString(), out var sgst)) full.SGST = sgst;
                            break;
                        case "IGST":
                            if (double.TryParse(upd.Value?.ToString(), out var igst)) full.IGST = igst;
                            break;
                        case "DiscountPercentage":
                            if (double.TryParse(upd.Value?.ToString(), out var disc)) full.DiscountPercentage = disc;
                            break;
                        case "Size":
                            full.Size = upd.Value?.ToString();
                            break;
                        case "Colour":
                            full.Colour = upd.Value?.ToString();
                            break;
                        case "Rack":
                            // Rack is long? — empty clears it, numbers are parsed,
                            // anything non-numeric is ignored.
                            var rackText = upd.Value?.ToString();
                            if (string.IsNullOrWhiteSpace(rackText))
                                full.Rack = null;
                            else if (long.TryParse(rackText, out var rack))
                                full.Rack = rack;
                            break;
                        case "OpeningStock":
                            // OpeningStock is double? — empty clears it, numbers are
                            // parsed, anything non-numeric is ignored.
                            var osText = upd.Value?.ToString();
                            if (string.IsNullOrWhiteSpace(osText))
                                full.OpeningStock = null;
                            else if (double.TryParse(osText, out var os))
                                full.OpeningStock = os;
                            break;
                        case "HSNCode":
                            full.HSNCode = upd.Value?.ToString();
                            break;
                    }
                }

                if (_productService.UpdateProduct(full))
                {
                    updatedCount++;

                    // The API already applied any opening-stock change to current stock,
                    // so AddQuantity is NOT called here (it would double-count).
                    // Quantity lives in ProductQuantity, not MProducts. When the user sets
                    // a quantity, keep the opening-stock change on top of it, as before.
                    if (quantityUpdate != null && long.TryParse(quantityUpdate.Value?.ToString(), out var qty))
                    {
                        long openingDelta = (long)Math.Round((full.OpeningStock ?? 0) - previousOpeningStock);
                        _productService.SetProductQuantity(full.Barcode, qty + openingDelta);
                    }
                }
            }

            MessageBox.Show($"Updated {updatedCount} product(s).", "Bulk Update Applied",
                MessageBoxButton.OK, MessageBoxImage.Information);

            LoadData(); // refresh grid so updated values show immediately
        }

        // ─── Import from Excel ─────────────────────────────────────────────────
        private void ExecuteImportWizard()
        {
            var openFileDialog = new OpenFileDialog { Filter = "Excel Files|*.xls;*.xlsx;*.xlsm" };
            if (openFileDialog.ShowDialog() != true) return;

            try
            {
                System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
                using var stream = File.Open(openFileDialog.FileName, FileMode.Open, FileAccess.Read);
                using var reader = ExcelReaderFactory.CreateReader(stream);
                var result = reader.AsDataSet();
                DataTable dt = result.Tables[0];

                var headers = new List<string> { "[ None ]" };
                foreach (DataColumn col in dt.Columns)
                {
                    var headerName = dt.Rows[0][col]?.ToString();
                    if (!string.IsNullOrEmpty(headerName)) headers.Add(headerName);
                }
                ExcelHeaders = new ObservableCollection<string>(headers);

                Mappings.Clear();
                var properties = typeof(MProducts).GetProperties();

                foreach (var prop in properties)
                {
                    if (prop.PropertyType.IsPrimitive ||
                        prop.PropertyType == typeof(string) ||
                        prop.PropertyType == typeof(decimal) ||
                        prop.PropertyType == typeof(double) ||
                        prop.PropertyType == typeof(DateTime) ||
                        prop.PropertyType == typeof(DateTime?) ||
                        prop.PropertyType == typeof(long) ||
                        prop.PropertyType == typeof(long?) ||
                        prop.PropertyType == typeof(double?))      // OpeningStock is double?
                    {
                        if (prop.Name == "Id" || prop.Name.Contains("Date") || prop.Name.Contains("By")) continue;

                        var map = new ColumnMapping
                        {
                            DbPropertyName = prop.Name,
                            DisplayName = prop.Name,
                            SelectedExcelColumn = "[ None ]"
                        };

                        map.SelectedExcelColumn = ExcelHeaders.FirstOrDefault(h =>
                            h.Replace(" ", "").Replace("_", "").ToLower() ==
                            prop.Name.ToLower()) ?? "[ None ]";

                        Mappings.Add(map);
                    }
                }

                var mappingWin = new MyWPFCRUDApp.Views.ExcelMappingWindow(this);
                if (mappingWin.ShowDialog() == true)
                    ProcessExcelData(dt);
            }
            catch (Exception ex) { MessageBox.Show("Selection Error: " + ex.Message); }
        }

        private void ProcessExcelData(DataTable dt)
        {
            int successCount = 0;
            int skippedNoName = 0;   // rows skipped because the name is missing
            var productType = typeof(MProducts);

            for (int i = 1; i < dt.Rows.Count; i++)
            {
                var dr = dt.Rows[i];
                var p = new MProducts();

                foreach (var map in Mappings)
                {
                    if (string.IsNullOrEmpty(map.SelectedExcelColumn) || map.SelectedExcelColumn == "[ None ]")
                        continue;

                    int colIdx = ExcelHeaders.IndexOf(map.SelectedExcelColumn) - 1;
                    var val = dr[colIdx]?.ToString();
                    if (string.IsNullOrWhiteSpace(val)) continue;

                    var prop = productType.GetProperty(map.DbPropertyName);
                    if (prop != null && prop.CanWrite)
                    {
                        try
                        {
                            // Nullable.GetUnderlyingType unwraps long? -> long and
                            // double? -> double, so Rack / OpeningStock parse normally.
                            // A non-numeric value throws and is skipped by the catch
                            // below, leaving the property at its default.
                            var targetType = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
                            object convertedVal =
                                targetType == typeof(decimal) ? decimal.Parse(val) :
                                targetType == typeof(double) ? double.Parse(val) :
                                targetType == typeof(long) ? long.Parse(val) :
                                targetType == typeof(int) ? int.Parse(val) :
                                targetType == typeof(DateTime) ? DateTime.Parse(val) :
                                (object)val;
                            prop.SetValue(p, convertedVal);
                        }
                        catch { }
                    }
                }

                if (p.CategoryId == 0) p.CategoryId = Categories.FirstOrDefault()?.Id ?? 0;
                if (p.SubCategoryId == 0) p.SubCategoryId = _allSubCategories.FirstOrDefault()?.Id ?? 0;
                if (p.UnitId == 0) p.UnitId = Units.FirstOrDefault()?.Id ?? 0;

                // No name, don't process this row.
                if (string.IsNullOrWhiteSpace(p.ProductName))
                {
                    skippedNoName++;
                    continue;
                }

                if (!string.IsNullOrEmpty(p.Barcode))
                {
                    if (_productService.InsertProduct(p))
                    {
                        successCount++;

                        // The API creates the stock row starting at the product's opening
                        // stock, so only the sheet's quantity is added on top. No separate
                        // opening-stock call (that would double-count it).
                        if (p.Quantity > 0)
                            _productService.AddToProductQuantity(p.Barcode, (long)p.Quantity);
                    }
                }
            }

            string msg = $"{successCount} products imported successfully.";
            if (skippedNoName > 0)
                msg += $"\n{skippedNoName} row(s) skipped: at least a product name is required to add a product.";

            MessageBox.Show(msg);
            LoadData();
        }
    }
}