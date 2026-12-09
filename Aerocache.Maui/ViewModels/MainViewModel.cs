using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Aerocache.Maui.Models;
using Aerocache.Maui.Services;

namespace Aerocache.Maui.ViewModels;

public class MainViewModel : INotifyPropertyChanged
{
    private readonly IAerocacheApiClient _api;
    private readonly ISessionStore _sessionStore;

    // Navigation Tabs: "search" | "bookings" | "status" | "account"
    private string _activeTab = "search";
    private double _windowWidth = 412; // Default mobile width until SizeChanged fires
    private bool _isBusy;
    private string _statusMessage = "Conectado a AEROCACHE Cloud (Render)";
    private string _errorMessage = "";
    private string _errorSupportCode = "";
    private bool _isRenderBackend = true;

    // Search form state
    public ObservableCollection<AirportOption> Airports { get; } = new()
    {
        new AirportOption { Code = "UIO", City = "Quito", AirportName = "Aeropuerto Internacional Mariscal Sucre" },
        new AirportOption { Code = "GYE", City = "Guayaquil", AirportName = "Aeropuerto Internacional José Joaquín de Olmedo" },
        new AirportOption { Code = "CUE", City = "Cuenca", AirportName = "Aeropuerto Mariscal La Mar" }
    };

    private AirportOption _selectedOrigin;
    private AirportOption _selectedDestination;
    private DateTime _departureDate = DateTime.Today.AddDays(1);
    private int _adultsCount = 1;

    public ObservableCollection<FlightCardItem> SearchResults { get; } = new();

    // Step 2 & 3: SeatMap & Hold / Checkout Flow
    private bool _isSeatMapVisible;
    private bool _isCheckoutVisible;
    private bool _isConfirmationVisible;
    private FareCardOption? _selectedFare;
    private readonly List<SeatCellVisual> _selectedSeatCells = new();
    private string _activeCorrelationId = "";
    private string _purchaseIdempotencyKey = "";
    private HoldResponseDto? _activeHold;
    private string _contactEmail = "diego.cevallos@gmail.com";
    private string _contactPhone = "+593991234567";
    private string _paymentReference = "";

    public ObservableCollection<SeatRowVisual> SeatRows { get; } = new();
    public ObservableCollection<PassengerCheckoutItem> CheckoutPassengers { get; } = new();

    private BookingDetailDto? _confirmedBooking;

    // Tab 2: Mis Reservas / Postventa (always filtered by user or PNR+Apellido)
    private string _filterPnr = "";
    private string _filterLastName = "";
    private BookingDetailDto? _selectedBookingDetail;
    private bool _isBoardingPassVisible;
    private string _newSeatForChange = "14C";

    // 2-Step Cancellation Quote Modal
    private bool _isCancelQuoteVisible;
    private CancellationQuoteDto? _activeCancelQuote;
    private string _cancelIdempotencyKey = "";
    private string _cancelReason = "Cambio de planes del pasajero";

    public ObservableCollection<BookingSummaryDto> MyBookings { get; } = new();
    public ObservableCollection<PassengerBoardingPassCard> BoardingPassCards { get; } = new();

    // Tab 3: Flight Status
    private string _statusFlightNumber = "AC1401";
    private DateTime _statusFlightDate = DateTime.Today.AddDays(1);
    private FlightStatusDto? _flightStatusResult;

    // Tab 4: Cuenta (Login + Register + Session Cifrada)
    private bool _isRegisterMode;
    private string _loginEmail = "diego.cevallos@gmail.com";
    private string _loginPassword = "cliente123";
    private string _regNombre = "";
    private string _regApellido = "";
    private string _regDocumento = "";
    private string _regTelefono = "+593991234567";
    private UserProfileDto? _currentUser;

    public MainViewModel(IAerocacheApiClient api, ISessionStore sessionStore)
    {
        _api = api;
        _sessionStore = sessionStore;
        _selectedOrigin = Airports[0];      // UIO
        _selectedDestination = Airports[1]; // GYE
        _paymentReference = "PAY-PICHINCHA-" + Random.Shared.Next(100000, 999999);

        // Navigation & Utility Commands
        SwitchTabCommand = new Command<string>(tab => ActiveTab = tab);
        ToggleBackendCommand = new Command(async () => await ToggleBackendAsync());
        DismissErrorCommand = new Command(ClearError);
        CopySupportCodeCommand = new Command(async () => await CopySupportCodeAsync());

        // Search & Purchase Commands
        SwapAirportsCommand = new Command(SwapAirports);
        ChangeAdultsCommand = new Command<string>(delta =>
        {
            if (int.TryParse(delta, out int d))
                AdultsCount = Math.Clamp(AdultsCount + d, 1, 6);
        });
        SearchFlightsCommand = new Command(async () => await SearchFlightsAsync());
        SelectFareCommand = new Command<FareCardOption>(async fare => await OpenSeatMapForFareAsync(fare));
        SelectSeatCellCommand = new Command<SeatCellVisual>(SelectSeatCell);
        ConfirmSeatAndHoldCommand = new Command(async () => await ConfirmSeatAndCreateHoldAsync());
        CloseSeatMapCommand = new Command(() => IsSeatMapVisible = false);
        CloseCheckoutCommand = new Command(async () => await CancelCheckoutHoldAsync());
        ConfirmPaymentCommand = new Command(async () => await ConfirmBookingPaymentAsync());
        CloseConfirmationCommand = new Command(() =>
        {
            IsConfirmationVisible = false;
            ActiveTab = "bookings";
            _ = LoadBookingsAsync();
        });
        CheckInFromConfirmationCommand = new Command(async () =>
        {
            if (ConfirmedBooking != null)
            {
                IsConfirmationVisible = false;
                ActiveTab = "bookings";
                await ExecuteCheckInAsync(ConfirmedBooking.BookingId);
            }
        });

        // Mis Reservas & Post-Sale Commands
        SearchBookingsCommand = new Command(async () => await LoadBookingsAsync());
        InspectBookingCommand = new Command<BookingSummaryDto>(async item => await LoadBookingDetailAsync(item.BookingId));
        CloseBookingDetailCommand = new Command(() => SelectedBookingDetail = null);
        CheckInBookingCommand = new Command<string>(async bId => await ExecuteCheckInAsync(bId));
        ViewBoardingPassCommand = new Command<string>(async bId => await ShowBoardingPassAsync(bId));
        CloseBoardingPassCommand = new Command(() => IsBoardingPassVisible = false);
        ChangeSeatPostSaleCommand = new Command(async () => await ExecutePostSaleSeatChangeAsync());
        RequestCancellationQuoteCommand = new Command<string>(async bId => await RequestCancellationQuoteAsync(bId));
        ConfirmCancellationWithQuoteCommand = new Command(async () => await ConfirmCancellationWithQuoteAsync());
        CloseCancelQuoteCommand = new Command(() =>
        {
            IsCancelQuoteVisible = false;
            ActiveCancelQuote = null;
            _cancelIdempotencyKey = "";
        });

        // Flight Status Commands
        QueryFlightStatusCommand = new Command(async () => await ExecuteFlightStatusQueryAsync());
        QuickFlightStatusCommand = new Command<string>(async fNum =>
        {
            StatusFlightNumber = fNum;
            await ExecuteFlightStatusQueryAsync();
        });

        // Account Commands
        ToggleAuthModeCommand = new Command(() => IsRegisterMode = !IsRegisterMode);
        LoginCommand = new Command(async () => await ExecuteLoginAsync());
        RegisterCommand = new Command(async () => await ExecuteRegisterAsync());
        LogoutCommand = new Command(async () => await ExecuteLogoutAsync());
    }

    // =========================================================
    // Responsive & Navigation Properties (Breakpoint: 600 px)
    // =========================================================
    public double WindowWidth
    {
        get => _windowWidth;
        set
        {
            if (Math.Abs(_windowWidth - value) > 1)
            {
                _windowWidth = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsCompactPhone));
                OnPropertyChanged(nameof(IsWideScreen));
                OnPropertyChanged(nameof(ResponsiveMaxWidth));
            }
        }
    }

    public bool IsCompactPhone => WindowWidth < 600;
    public bool IsWideScreen => WindowWidth >= 600;
    public double ResponsiveMaxWidth => IsCompactPhone ? 599 : 860;

    public string ActiveTab
    {
        get => _activeTab;
        set
        {
            if (_activeTab != value)
            {
                _activeTab = value;
                ClearError();
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsSearchTab));
                OnPropertyChanged(nameof(IsBookingsTab));
                OnPropertyChanged(nameof(IsStatusTab));
                OnPropertyChanged(nameof(IsAccountTab));
                OnPropertyChanged(nameof(SearchTabColor));
                OnPropertyChanged(nameof(BookingsTabColor));
                OnPropertyChanged(nameof(StatusTabColor));
                OnPropertyChanged(nameof(AccountTabColor));

                if (_activeTab == "bookings" && IsLoggedIn && MyBookings.Count == 0)
                    _ = LoadBookingsAsync();
                else if (_activeTab == "status" && FlightStatusResult == null)
                    _ = ExecuteFlightStatusQueryAsync();
            }
        }
    }

    public bool IsSearchTab => ActiveTab == "search";
    public bool IsBookingsTab => ActiveTab == "bookings";
    public bool IsStatusTab => ActiveTab == "status";
    public bool IsAccountTab => ActiveTab == "account";

    public Color SearchTabColor => IsSearchTab ? Color.FromArgb("#E8114B") : Color.FromArgb("#94A3B8");
    public Color BookingsTabColor => IsBookingsTab ? Color.FromArgb("#E8114B") : Color.FromArgb("#94A3B8");
    public Color StatusTabColor => IsStatusTab ? Color.FromArgb("#E8114B") : Color.FromArgb("#94A3B8");
    public Color AccountTabColor => IsAccountTab ? Color.FromArgb("#E8114B") : Color.FromArgb("#94A3B8");

    public bool IsBusy
    {
        get => _isBusy;
        set { _isBusy = value; OnPropertyChanged(); }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set { _statusMessage = value; OnPropertyChanged(); }
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        set
        {
            _errorMessage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasError));
        }
    }

    public string ErrorSupportCode
    {
        get => _errorSupportCode;
        set
        {
            _errorSupportCode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSupportCode));
            OnPropertyChanged(nameof(SupportCodeLabel));
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasSupportCode => !string.IsNullOrWhiteSpace(ErrorSupportCode);
    public string SupportCodeLabel => $"Código de soporte: {ErrorSupportCode}";

    public string BackendBadgeText => _isRenderBackend
        ? "🌐 Producción: Render Cloud (EQ10)"
        : "💻 Localhost (http://localhost:5200)";

    public string CurrentPurchaseIdempotencyKey => _purchaseIdempotencyKey;

    // =========================================================
    // Search & SeatMap Properties
    // =========================================================
    public AirportOption SelectedOrigin
    {
        get => _selectedOrigin;
        set { _selectedOrigin = value; OnPropertyChanged(); }
    }

    public AirportOption SelectedDestination
    {
        get => _selectedDestination;
        set { _selectedDestination = value; OnPropertyChanged(); }
    }

    public DateTime DepartureDate
    {
        get => _departureDate;
        set { _departureDate = value; OnPropertyChanged(); }
    }

    public int AdultsCount
    {
        get => _adultsCount;
        set
        {
            if (_adultsCount != value)
            {
                _adultsCount = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(PassengersSummaryText));
            }
        }
    }

    public string PassengersSummaryText => AdultsCount == 1 ? "1 Adulto" : $"{AdultsCount} Adultos";

    public bool IsSeatMapVisible
    {
        get => _isSeatMapVisible;
        set { _isSeatMapVisible = value; OnPropertyChanged(); }
    }

    public bool IsCheckoutVisible
    {
        get => _isCheckoutVisible;
        set { _isCheckoutVisible = value; OnPropertyChanged(); }
    }

    public bool IsConfirmationVisible
    {
        get => _isConfirmationVisible;
        set { _isConfirmationVisible = value; OnPropertyChanged(); }
    }

    public FareCardOption? SelectedFare
    {
        get => _selectedFare;
        set { _selectedFare = value; OnPropertyChanged(); }
    }

    public IReadOnlyList<string> SelectedSeatNumbers => _selectedSeatCells.Select(c => c.SeatNumber).ToList();

    public string SelectedSeatsDisplayText => _selectedSeatCells.Count == 0
        ? "Ninguno"
        : string.Join(", ", _selectedSeatCells.Select(c => c.SeatNumber));

    public string SeatSelectionProgressText =>
        $"Asientos elegidos ({_selectedSeatCells.Count}/{AdultsCount}): {SelectedSeatsDisplayText}";

    public HoldResponseDto? ActiveHold
    {
        get => _activeHold;
        set { _activeHold = value; OnPropertyChanged(); }
    }

    public string ContactEmail
    {
        get => _contactEmail;
        set { _contactEmail = value; OnPropertyChanged(); }
    }

    public string ContactPhone
    {
        get => _contactPhone;
        set { _contactPhone = value; OnPropertyChanged(); }
    }

    public string PaymentReference
    {
        get => _paymentReference;
        set { _paymentReference = value; OnPropertyChanged(); }
    }

    public BookingDetailDto? ConfirmedBooking
    {
        get => _confirmedBooking;
        set
        {
            _confirmedBooking = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ConfirmedETicket));
            OnPropertyChanged(nameof(ConfirmedSeatsSummary));
        }
    }

    public string ConfirmedETicket => ConfirmedBooking?.Tickets.FirstOrDefault()?.ETicketNumber ?? "045-ISSUED";
    public string ConfirmedSeatsSummary => ConfirmedBooking != null
        ? string.Join(", ", ConfirmedBooking.Passengers.Select(p => p.CurrentSeat))
        : SelectedSeatsDisplayText;

    // =========================================================
    // Mis Reservas & 2-Step Cancellation Properties
    // =========================================================
    public string FilterPnr
    {
        get => _filterPnr;
        set { _filterPnr = value; OnPropertyChanged(); }
    }

    public string FilterLastName
    {
        get => _filterLastName;
        set { _filterLastName = value; OnPropertyChanged(); }
    }

    public BookingDetailDto? SelectedBookingDetail
    {
        get => _selectedBookingDetail;
        set
        {
            _selectedBookingDetail = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelectedBookingDetail));
            OnPropertyChanged(nameof(SelectedBookingPassenger));
            OnPropertyChanged(nameof(SelectedBookingTicket));
            OnPropertyChanged(nameof(SelectedBookingAllSeats));
        }
    }

    public bool HasSelectedBookingDetail => SelectedBookingDetail != null;
    public BookingPassengerDto? SelectedBookingPassenger => SelectedBookingDetail?.Passengers.FirstOrDefault();
    public string SelectedBookingTicket => SelectedBookingDetail?.Tickets.FirstOrDefault()?.ETicketNumber ?? "045-ISSUED";
    public string SelectedBookingAllSeats => SelectedBookingDetail == null
        ? ""
        : string.Join(", ", SelectedBookingDetail.Passengers.Select(p => $"{p.FirstName}: {p.CurrentSeat}"));

    public bool IsBoardingPassVisible
    {
        get => _isBoardingPassVisible;
        set { _isBoardingPassVisible = value; OnPropertyChanged(); }
    }

    public string NewSeatForChange
    {
        get => _newSeatForChange;
        set { _newSeatForChange = value; OnPropertyChanged(); }
    }

    public bool IsCancelQuoteVisible
    {
        get => _isCancelQuoteVisible;
        set { _isCancelQuoteVisible = value; OnPropertyChanged(); }
    }

    public CancellationQuoteDto? ActiveCancelQuote
    {
        get => _activeCancelQuote;
        set { _activeCancelQuote = value; OnPropertyChanged(); }
    }

    public string CancelReason
    {
        get => _cancelReason;
        set { _cancelReason = value; OnPropertyChanged(); }
    }

    // =========================================================
    // Flight Status & Account Properties
    // =========================================================
    public string StatusFlightNumber
    {
        get => _statusFlightNumber;
        set { _statusFlightNumber = value; OnPropertyChanged(); }
    }

    public DateTime StatusFlightDate
    {
        get => _statusFlightDate;
        set { _statusFlightDate = value; OnPropertyChanged(); }
    }

    public FlightStatusDto? FlightStatusResult
    {
        get => _flightStatusResult;
        set
        {
            _flightStatusResult = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasFlightStatusResult));
        }
    }

    public bool HasFlightStatusResult => FlightStatusResult != null;

    public bool IsRegisterMode
    {
        get => _isRegisterMode;
        set
        {
            _isRegisterMode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsLoginMode));
            OnPropertyChanged(nameof(AuthModeToggleText));
        }
    }

    public bool IsLoginMode => !IsRegisterMode;
    public string AuthModeToggleText => IsRegisterMode
        ? "¿Ya tienes cuenta? Inicia sesión aquí"
        : "¿Nuevo en AEROCACHE? Crear cuenta gratis";

    public string LoginEmail
    {
        get => _loginEmail;
        set { _loginEmail = value; OnPropertyChanged(); }
    }

    public string LoginPassword
    {
        get => _loginPassword;
        set { _loginPassword = value; OnPropertyChanged(); }
    }

    public string RegNombre
    {
        get => _regNombre;
        set { _regNombre = value; OnPropertyChanged(); }
    }

    public string RegApellido
    {
        get => _regApellido;
        set { _regApellido = value; OnPropertyChanged(); }
    }

    public string RegDocumento
    {
        get => _regDocumento;
        set { _regDocumento = value; OnPropertyChanged(); }
    }

    public string RegTelefono
    {
        get => _regTelefono;
        set { _regTelefono = value; OnPropertyChanged(); }
    }

    public UserProfileDto? CurrentUser
    {
        get => _currentUser;
        set
        {
            _currentUser = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsLoggedIn));
            OnPropertyChanged(nameof(IsLoggedOut));
            OnPropertyChanged(nameof(BookingsPrivacyBannerText));
        }
    }

    public bool IsLoggedIn => CurrentUser != null;
    public bool IsLoggedOut => CurrentUser == null;
    public string BookingsPrivacyBannerText => IsLoggedIn
        ? $"🔒 Mostrando únicamente reservas de {CurrentUser!.Email}"
        : "🔒 Por privacidad, inicia sesión en Cuenta o busca con tu PNR + Apellido.";

    // =========================================================
    // Commands
    // =========================================================
    public ICommand SwitchTabCommand { get; }
    public ICommand ToggleBackendCommand { get; }
    public ICommand DismissErrorCommand { get; }
    public ICommand CopySupportCodeCommand { get; }
    public ICommand SwapAirportsCommand { get; }
    public ICommand ChangeAdultsCommand { get; }
    public ICommand SearchFlightsCommand { get; }
    public ICommand SelectFareCommand { get; }
    public ICommand SelectSeatCellCommand { get; }
    public ICommand ConfirmSeatAndHoldCommand { get; }
    public ICommand CloseSeatMapCommand { get; }
    public ICommand CloseCheckoutCommand { get; }
    public ICommand ConfirmPaymentCommand { get; }
    public ICommand CloseConfirmationCommand { get; }
    public ICommand CheckInFromConfirmationCommand { get; }
    public ICommand SearchBookingsCommand { get; }
    public ICommand InspectBookingCommand { get; }
    public ICommand CloseBookingDetailCommand { get; }
    public ICommand CheckInBookingCommand { get; }
    public ICommand ViewBoardingPassCommand { get; }
    public ICommand CloseBoardingPassCommand { get; }
    public ICommand ChangeSeatPostSaleCommand { get; }
    public ICommand RequestCancellationQuoteCommand { get; }
    public ICommand ConfirmCancellationWithQuoteCommand { get; }
    public ICommand CloseCancelQuoteCommand { get; }
    public ICommand QueryFlightStatusCommand { get; }
    public ICommand QuickFlightStatusCommand { get; }
    public ICommand ToggleAuthModeCommand { get; }
    public ICommand LoginCommand { get; }
    public ICommand RegisterCommand { get; }
    public ICommand LogoutCommand { get; }

    // =========================================================
    // Initialization & Session Restore (Encrypted SecureStorage)
    // =========================================================
    private bool _realtimeSyncStarted;
    private int _syncTickCount;

    public async Task InitializeAsync()
    {
        var (savedUser, _) = await _sessionStore.LoadSessionAsync();
        if (savedUser != null)
        {
            ApplyUserProfile(savedUser);
        }

        _ = _api.PingHealthAsync();
        await SearchFlightsAsync();
        StartRealtimeSyncLoop();
    }

    /// <summary>
    /// Sincronización automática en tiempo real (sin necesidad de refrescar manualmente):
    /// - Cada 3s actualiza el mapa de asientos en vivo (HELD/BOOKED/AVAILABLE) sin perder selección ni scroll.
    /// - Cada 6s actualiza Mis Reservas / detalle activo y Estado de Vuelo en vivo.
    /// - Cada 12s actualiza silenciosamente los vuelos disponibles.
    /// </summary>
    private void StartRealtimeSyncLoop()
    {
        if (_realtimeSyncStarted) return;
        _realtimeSyncStarted = true;

        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
            while (await timer.WaitForNextTickAsync())
            {
                try
                {
                    if (IsBusy || IsCheckoutVisible || IsCancelQuoteVisible)
                        continue;

                    _syncTickCount++;

                    if (IsSeatMapVisible && SelectedFare != null)
                    {
                        await RefreshSeatMapInPlaceAsync();
                    }
                    else if (IsBookingsTab && _syncTickCount % 2 == 0)
                    {
                        await RefreshBookingsSilentlyAsync();
                    }
                    else if (IsStatusTab && HasFlightStatusResult && _syncTickCount % 2 == 0)
                    {
                        await RefreshFlightStatusSilentlyAsync();
                    }
                    else if (IsSearchTab && !IsConfirmationVisible && !IsBoardingPassVisible && _syncTickCount % 4 == 0)
                    {
                        await RefreshSearchResultsSilentlyAsync();
                    }
                }
                catch
                {
                    // El polling en segundo plano nunca interrumpe al usuario
                }
            }
        });
    }

    private async Task RefreshSeatMapInPlaceAsync()
    {
        var fare = SelectedFare;
        if (fare == null) return;

        var seatMap = await _api.GetSeatMapAsync(fare.OfferId, fare.SegmentId, AerocacheApiClient.NewCorrelationId());
        var freshLookup = seatMap.Cabins
            .SelectMany(c => c.Rows)
            .SelectMany(r => r.Seats)
            .ToDictionary(s => s.SeatNumber, s => s, StringComparer.OrdinalIgnoreCase);

        MainThread.BeginInvokeOnMainThread(() =>
        {
            bool deselectedByConflict = false;
            foreach (var row in SeatRows)
            {
                foreach (var cell in new[] { row.SeatA, row.SeatB, row.SeatC, row.SeatD, row.SeatE, row.SeatF })
                {
                    if (freshLookup.TryGetValue(cell.SeatNumber, out var fresh))
                    {
                        cell.IsAvailable = fresh.IsAvailable;
                        cell.Status = fresh.Status;

                        if (!fresh.IsAvailable && cell.IsSelected)
                        {
                            cell.IsSelected = false;
                            _selectedSeatCells.Remove(cell);
                            deselectedByConflict = true;
                        }
                    }
                }
            }

            if (deselectedByConflict)
            {
                NotifySeatSelectionChanged();
                ErrorMessage = "Uno de los asientos que elegiste acaba de ser tomado en vivo. Selecciona otro asiento libre.";
                ErrorSupportCode = string.IsNullOrWhiteSpace(_activeCorrelationId) ? AerocacheApiClient.NewCorrelationId() : _activeCorrelationId;
            }
        });
    }

    private async Task RefreshBookingsSilentlyAsync()
    {
        string? emailFilter = CurrentUser?.Email;
        bool hasManualFilter = !string.IsNullOrWhiteSpace(FilterPnr) && !string.IsNullOrWhiteSpace(FilterLastName);
        if (string.IsNullOrWhiteSpace(emailFilter) && !hasManualFilter) return;

        var corrId = AerocacheApiClient.NewCorrelationId();
        var items = await _api.GetBookingsAsync(
            hasManualFilter ? null : emailFilter,
            FilterPnr,
            FilterLastName,
            corrId);

        BookingDetailDto? refreshedDetail = null;
        var activeDetailId = SelectedBookingDetail?.BookingId;
        if (!string.IsNullOrWhiteSpace(activeDetailId))
        {
            refreshedDetail = await _api.GetBookingDetailAsync(activeDetailId, corrId);
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            MyBookings.Clear();
            foreach (var item in items)
            {
                MyBookings.Add(item);
            }

            if (refreshedDetail != null && SelectedBookingDetail?.BookingId == refreshedDetail.BookingId)
            {
                SelectedBookingDetail = refreshedDetail;
            }
        });
    }

    private async Task RefreshFlightStatusSilentlyAsync()
    {
        if (string.IsNullOrWhiteSpace(StatusFlightNumber)) return;
        var fresh = await _api.GetFlightStatusAsync(StatusFlightNumber, StatusFlightDate.ToString("yyyy-MM-dd"), AerocacheApiClient.NewCorrelationId());
        MainThread.BeginInvokeOnMainThread(() =>
        {
            FlightStatusResult = fresh;
        });
    }

    private async Task RefreshSearchResultsSilentlyAsync()
    {
        if (SelectedOrigin.Code == SelectedDestination.Code) return;
        var dateStr = DepartureDate.ToString("yyyy-MM-dd");
        var res = await _api.SearchFlightsAsync(SelectedOrigin.Code, SelectedDestination.Code, dateStr, AdultsCount, AerocacheApiClient.NewCorrelationId());

        var newCards = new List<FlightCardItem>();
        foreach (var offer in res.Offers)
        {
            var itin = offer.Itineraries.FirstOrDefault();
            var seg = itin?.Segments.FirstOrDefault();
            if (itin == null || seg == null) continue;

            var card = new FlightCardItem
            {
                OfferId = offer.OfferId,
                ItineraryId = itin.ItineraryId,
                SegmentId = seg.SegmentId,
                FlightNumber = seg.FlightNumber,
                Aircraft = seg.Aircraft,
                OriginIata = seg.Departure?.IataCode ?? SelectedOrigin.Code,
                DestinationIata = seg.Arrival?.IataCode ?? SelectedDestination.Code,
                DepartureTimeText = ExtractTime(seg.Departure?.At ?? ""),
                ArrivalTimeText = ExtractTime(seg.Arrival?.At ?? ""),
                DepartureDateText = dateStr,
                DurationText = $"{seg.DurationMinutes} min • Directo",
                StatusBadge = seg.Status
            };

            var pLight = FindPricingByFareBrand(itin.PricingOptions, "Light", "BASIC") ?? itin.PricingOptions.FirstOrDefault();
            var pPlus = FindPricingByFareBrand(itin.PricingOptions, "Plus", "PLUS") ?? itin.PricingOptions.FirstOrDefault(p => p != pLight) ?? pLight;
            var pTop = FindPricingByFareBrand(itin.PricingOptions, "Top", "TOP") ?? itin.PricingOptions.FirstOrDefault(p => p.CabinClass.Equals("PREMIUM_ECONOMY", StringComparison.OrdinalIgnoreCase)) ?? itin.PricingOptions.LastOrDefault();

            card.LightOption = BuildFareOption(card, pLight, "LIGHT", "ECONOMY", "Light", "Bolso personal incluido", "Cambios con cargo", "#0284C7", AdultsCount);
            card.PlusOption = BuildFareOption(card, pPlus, "PLUS (Recomendada)", "ECONOMY", "Plus", "Carry-on 10kg + Maleta 23kg", "Cambios sin penalidad", "#00A88F", AdultsCount);
            card.TopOption = BuildFareOption(card, pTop, "TOP PREMIUM", "PREMIUM_ECONOMY", "Top", "Cabina Premium (Filas 1-3) + 23kg", "100% Reembolsable", "#E8114B", AdultsCount);
            newCards.Add(card);
        }

        // Evitar parpadeo: solo reemplazar si cambió la cantidad de vuelos, estados o precios
        string newSig = string.Join("|", newCards.Select(c => $"{c.OfferId}:{c.StatusBadge}:{c.LightOption.TotalPrice}:{c.PlusOption.TotalPrice}:{c.TopOption.TotalPrice}"));
        string oldSig = string.Join("|", SearchResults.Select(c => $"{c.OfferId}:{c.StatusBadge}:{c.LightOption.TotalPrice}:{c.PlusOption.TotalPrice}:{c.TopOption.TotalPrice}"));

        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (newSig != oldSig)
            {
                SearchResults.Clear();
                foreach (var c in newCards)
                {
                    SearchResults.Add(c);
                }
            }
            StatusMessage = $"🟢 En vivo ({DateTime.Now:HH:mm:ss}) • {SearchResults.Count} vuelos ({SelectedOrigin.Code} ➔ {SelectedDestination.Code})";
        });
    }

    private void ApplyUserProfile(UserProfileDto user)
    {
        CurrentUser = user;
        ContactEmail = user.Email;
        if (!string.IsNullOrWhiteSpace(user.Telefono)) ContactPhone = user.Telefono;
    }

    private void ClearError()
    {
        ErrorMessage = "";
        ErrorSupportCode = "";
    }

    private void SetError(Exception ex, string fallbackCorrelationId)
    {
        if (ex is ApiOperationException apiEx)
        {
            ErrorMessage = apiEx.Message;
            ErrorSupportCode = apiEx.CorrelationId;
        }
        else
        {
            ErrorMessage = ex.Message;
            ErrorSupportCode = fallbackCorrelationId;
        }
    }

    private async Task CopySupportCodeAsync()
    {
        if (!HasSupportCode) return;
        try
        {
            await Clipboard.Default.SetTextAsync(ErrorSupportCode);
            StatusMessage = $"📋 Código de soporte {ErrorSupportCode} copiado.";
        }
        catch { }
    }

    private async Task ToggleBackendAsync()
    {
        _isRenderBackend = !_isRenderBackend;
        _api.BaseUrl = _isRenderBackend ? AerocacheApiClient.RenderProductionUrl : AerocacheApiClient.LocalhostUrl;
        OnPropertyChanged(nameof(BackendBadgeText));

        StatusMessage = $"Verificando conexión con {_api.BaseUrl}...";
        bool healthy = await _api.PingHealthAsync();
        StatusMessage = healthy
            ? $"🟢 Conectado a {_api.BaseUrl}"
            : $"⚠️ {_api.BaseUrl} no respondió al health check.";
        await SearchFlightsAsync();
    }

    private void SwapAirports()
    {
        var temp = SelectedOrigin;
        SelectedOrigin = SelectedDestination;
        SelectedDestination = temp;
    }

    // =========================================================
    // 1. Flight Search (Explicit fareBrand matching per v2)
    // =========================================================
    public async Task SearchFlightsAsync()
    {
        var corrId = AerocacheApiClient.NewCorrelationId();
        if (SelectedOrigin.Code == SelectedDestination.Code)
        {
            ErrorMessage = "El aeropuerto de origen y destino no pueden ser iguales.";
            ErrorSupportCode = corrId;
            return;
        }

        IsBusy = true;
        ClearError();
        StatusMessage = $"Buscando vuelos {SelectedOrigin.Code} ➔ {SelectedDestination.Code}...";

        try
        {
            var dateStr = DepartureDate.ToString("yyyy-MM-dd");
            var res = await _api.SearchFlightsAsync(SelectedOrigin.Code, SelectedDestination.Code, dateStr, AdultsCount, corrId);

            SearchResults.Clear();
            foreach (var offer in res.Offers)
            {
                var itin = offer.Itineraries.FirstOrDefault();
                var seg = itin?.Segments.FirstOrDefault();
                if (itin == null || seg == null) continue;

                var card = new FlightCardItem
                {
                    OfferId = offer.OfferId,
                    ItineraryId = itin.ItineraryId,
                    SegmentId = seg.SegmentId,
                    FlightNumber = seg.FlightNumber,
                    Aircraft = seg.Aircraft,
                    OriginIata = seg.Departure?.IataCode ?? SelectedOrigin.Code,
                    DestinationIata = seg.Arrival?.IataCode ?? SelectedDestination.Code,
                    DepartureTimeText = ExtractTime(seg.Departure?.At ?? ""),
                    ArrivalTimeText = ExtractTime(seg.Arrival?.At ?? ""),
                    DepartureDateText = dateStr,
                    DurationText = $"{seg.DurationMinutes} min • Directo",
                    StatusBadge = seg.Status
                };

                // Seleccionar explícitamente por fareBrand (no solo por cabinClass, ya que Light y Plus comparten ECONOMY)
                var pLight = FindPricingByFareBrand(itin.PricingOptions, "Light", "BASIC")
                    ?? itin.PricingOptions.FirstOrDefault();

                var pPlus = FindPricingByFareBrand(itin.PricingOptions, "Plus", "PLUS")
                    ?? itin.PricingOptions.FirstOrDefault(p => p != pLight)
                    ?? pLight;

                var pTop = FindPricingByFareBrand(itin.PricingOptions, "Top", "TOP")
                    ?? itin.PricingOptions.FirstOrDefault(p => p.CabinClass.Equals("PREMIUM_ECONOMY", StringComparison.OrdinalIgnoreCase))
                    ?? itin.PricingOptions.LastOrDefault();

                card.LightOption = BuildFareOption(card, pLight, "LIGHT", "ECONOMY", "Light", "Bolso personal incluido", "Cambios con cargo", "#0284C7", AdultsCount);
                card.PlusOption = BuildFareOption(card, pPlus, "PLUS (Recomendada)", "ECONOMY", "Plus", "Carry-on 10kg + Maleta 23kg", "Cambios sin penalidad", "#00A88F", AdultsCount);
                card.TopOption = BuildFareOption(card, pTop, "TOP PREMIUM", "PREMIUM_ECONOMY", "Top", "Cabina Premium (Filas 1-3) + 23kg", "100% Reembolsable", "#E8114B", AdultsCount);

                SearchResults.Add(card);
            }

            StatusMessage = $"✓ {SearchResults.Count} vuelos disponibles ({SelectedOrigin.Code} ➔ {SelectedDestination.Code})";
        }
        catch (Exception ex)
        {
            SetError(ex, corrId);
            StatusMessage = "No se pudo completar la búsqueda.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public static PricingOptionDto? FindPricingByFareBrand(IEnumerable<PricingOptionDto> options, params string[] brands)
    {
        foreach (var brand in brands)
        {
            var exact = options.FirstOrDefault(p => string.Equals(p.FareBrand, brand, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;
        }
        return null;
    }

    private static FareCardOption BuildFareOption(
        FlightCardItem card,
        PricingOptionDto? pricing,
        string title,
        string defaultCabin,
        string defaultBrand,
        string bagText,
        string flexText,
        string accentHex,
        int adults)
    {
        var price = pricing?.PricePerPassengerType.FirstOrDefault()?.Price;
        decimal baseDec = decimal.TryParse(price?.BaseFare, NumberStyles.Any, CultureInfo.InvariantCulture, out var b) ? b * adults : 49.00m * adults;
        decimal taxDec = decimal.TryParse(price?.Taxes, NumberStyles.Any, CultureInfo.InvariantCulture, out var t) ? t * adults : 7.35m * adults;
        decimal totDec = decimal.TryParse(price?.Total, NumberStyles.Any, CultureInfo.InvariantCulture, out var tot) ? tot * adults : (baseDec + taxDec);

        return new FareCardOption
        {
            OfferId = card.OfferId,
            ItineraryId = card.ItineraryId,
            SegmentId = card.SegmentId,
            FlightNumber = card.FlightNumber,
            RouteLabel = $"{card.OriginIata} ➔ {card.DestinationIata} ({card.DepartureDateText})",
            ScheduleLabel = $"{card.DepartureTimeText} - {card.ArrivalTimeText}",
            CabinClass = pricing?.CabinClass ?? defaultCabin,
            FareBrand = pricing?.FareBrand ?? defaultBrand,
            DisplayTitle = title,
            BaggageText = bagText,
            FlexibilityText = flexText,
            BaseFare = baseDec.ToString("F2", CultureInfo.InvariantCulture),
            Taxes = taxDec.ToString("F2", CultureInfo.InvariantCulture),
            TotalPrice = totDec.ToString("F2", CultureInfo.InvariantCulture),
            AccentHex = accentHex
        };
    }

    // =========================================================
    // 2. SeatMap (cabins -> rows -> seats) & Multi-Passenger Selection
    // =========================================================
    public async Task OpenSeatMapForFareAsync(FareCardOption? fare)
    {
        if (fare == null) return;
        var corrId = AerocacheApiClient.NewCorrelationId();
        _activeCorrelationId = corrId;
        SelectedFare = fare;
        IsBusy = true;
        ClearError();
        StatusMessage = $"Cargando mapa de asientos A320 ({fare.FlightNumber})...";

        try
        {
            var seatMap = await _api.GetSeatMapAsync(fare.OfferId, fare.SegmentId, corrId);
            SeatRows.Clear();
            _selectedSeatCells.Clear();

            bool wantPremium = fare.CabinClass.Equals("PREMIUM_ECONOMY", StringComparison.OrdinalIgnoreCase);
            var autoCandidates = new List<SeatCellVisual>();

            foreach (var cabin in seatMap.Cabins)
            {
                bool isPremCabin = cabin.CabinClass.Equals("PREMIUM_ECONOMY", StringComparison.OrdinalIgnoreCase);
                foreach (var row in cabin.Rows)
                {
                    var visualRow = new SeatRowVisual
                    {
                        RowNumber = row.RowNumber,
                        IsPremiumRow = isPremCabin,
                        CabinBadge = isPremCabin ? "PREM" : "ECON",
                        SeatA = CreateCell(row, "A", isPremCabin),
                        SeatB = CreateCell(row, "B", isPremCabin),
                        SeatC = CreateCell(row, "C", isPremCabin),
                        SeatD = CreateCell(row, "D", isPremCabin),
                        SeatE = CreateCell(row, "E", isPremCabin),
                        SeatF = CreateCell(row, "F", isPremCabin)
                    };

                    foreach (var cell in new[] { visualRow.SeatA, visualRow.SeatB, visualRow.SeatC, visualRow.SeatD, visualRow.SeatE, visualRow.SeatF })
                    {
                        if (cell.IsAvailable && isPremCabin == wantPremium && autoCandidates.Count < AdultsCount)
                        {
                            autoCandidates.Add(cell);
                        }
                    }

                    SeatRows.Add(visualRow);
                }
            }

            foreach (var candidate in autoCandidates)
            {
                SelectSeatCell(candidate);
            }

            NotifySeatSelectionChanged();
            IsSeatMapVisible = true;
            StatusMessage = $"Elige {AdultsCount} asiento(s) para continuar.";
        }
        catch (Exception ex)
        {
            SetError(ex, corrId);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static SeatCellVisual CreateCell(SeatRowDto row, string col, bool isPremium)
    {
        var seatNum = $"{row.RowNumber}{col}";
        var found = row.Seats.FirstOrDefault(s => s.SeatNumber.Equals(seatNum, StringComparison.OrdinalIgnoreCase));
        return new SeatCellVisual
        {
            SeatNumber = seatNum,
            IsAvailable = found?.IsAvailable ?? true,
            Status = found?.Status ?? "AVAILABLE",
            IsPremium = isPremium
        };
    }

    public void SelectSeatCell(SeatCellVisual? cell)
    {
        if (cell == null) return;
        if (!cell.IsAvailable)
        {
            ErrorMessage = $"El asiento {cell.SeatNumber} no está disponible ({cell.Status}). Elige otro.";
            ErrorSupportCode = string.IsNullOrWhiteSpace(_activeCorrelationId) ? AerocacheApiClient.NewCorrelationId() : _activeCorrelationId;
            return;
        }

        ClearError();

        // Deseleccionar si ya estaba elegido (y hay más de 1 pasajero o se quiere cambiar)
        if (_selectedSeatCells.Contains(cell))
        {
            cell.IsSelected = false;
            _selectedSeatCells.Remove(cell);
            NotifySeatSelectionChanged();
            return;
        }

        // Si ya alcanzamos el número de pasajeros, reemplazamos el asiento más antiguo seleccionado
        while (_selectedSeatCells.Count >= AdultsCount && _selectedSeatCells.Count > 0)
        {
            var oldest = _selectedSeatCells[0];
            oldest.IsSelected = false;
            _selectedSeatCells.RemoveAt(0);
        }

        cell.IsSelected = true;
        _selectedSeatCells.Add(cell);
        NotifySeatSelectionChanged();
    }

    private void NotifySeatSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedSeatNumbers));
        OnPropertyChanged(nameof(SelectedSeatsDisplayText));
        OnPropertyChanged(nameof(SeatSelectionProgressText));
    }

    // =========================================================
    // 3. Create Hold (Updates ActiveHold to new holdId & Prepares Single Idempotency-Key for Purchase)
    // =========================================================
    public async Task ConfirmSeatAndCreateHoldAsync()
    {
        if (SelectedFare == null) return;

        if (_selectedSeatCells.Count < AdultsCount)
        {
            ErrorMessage = $"Debes seleccionar {AdultsCount} asiento(s) antes de continuar.";
            ErrorSupportCode = string.IsNullOrWhiteSpace(_activeCorrelationId) ? AerocacheApiClient.NewCorrelationId() : _activeCorrelationId;
            return;
        }

        IsBusy = true;
        ClearError();
        if (string.IsNullOrWhiteSpace(_activeCorrelationId))
            _activeCorrelationId = AerocacheApiClient.NewCorrelationId();

        var holdIdempKey = Guid.NewGuid().ToString();
        StatusMessage = $"Bloqueando tarifa y asiento(s) {SelectedSeatsDisplayText}...";

        try
        {
            var previousHoldId = ActiveHold?.HoldId;
            var seatsList = _selectedSeatCells.Select(c => c.SeatNumber).ToList();

            var newHold = await _api.CreateHoldAsync(
                SelectedFare.OfferId,
                SelectedFare.ItineraryId,
                SelectedFare.CabinClass,
                SelectedFare.FareBrand,
                SelectedFare.SegmentId,
                seatsList,
                AdultsCount,
                holdIdempKey,
                _activeCorrelationId);

            // Si la respuesta trajo un holdId nuevo, la compra SIEMPRE usa el nuevo y liberamos el anterior
            if (!string.IsNullOrWhiteSpace(previousHoldId) && previousHoldId != newHold.HoldId)
            {
                await _api.ReleaseHoldAsync(previousHoldId, _activeCorrelationId);
            }

            ActiveHold = newHold;

            // Generamos UNA SOLA Idempotency-Key para toda esta compra (se reutilizará en todos los reintentos de pago)
            _purchaseIdempotencyKey = $"buy-{newHold.HoldId}";
            PaymentReference = "PAY-PICHINCHA-" + Random.Shared.Next(100000, 999999);

            // Construir lista de pasajeros con su asiento individual en assignedSeats
            CheckoutPassengers.Clear();
            for (int i = 0; i < AdultsCount; i++)
            {
                CheckoutPassengers.Add(new PassengerCheckoutItem
                {
                    Index = i + 1,
                    FirstName = i == 0 ? (CurrentUser?.Nombre ?? "Diego") : $"Acompañante {i}",
                    LastName = i == 0 ? (CurrentUser?.Apellido ?? "Cevallos") : (CurrentUser?.Apellido ?? "Cevallos"),
                    DocumentType = "NATIONAL_ID",
                    DocumentNumber = i == 0 ? (CurrentUser?.Documento ?? "1751030295") : $"175103029{i}",
                    Nationality = "EC",
                    SeatNumber = seatsList[i]
                });
            }

            IsSeatMapVisible = false;
            IsCheckoutVisible = true;
            StatusMessage = $"✓ Hold activo ({newHold.HoldId[..Math.Min(8, newHold.HoldId.Length)]}) por {newHold.TtlMinutes} min.";
        }
        catch (Exception ex)
        {
            SetError(ex, _activeCorrelationId);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task CancelCheckoutHoldAsync()
    {
        IsCheckoutVisible = false;
        _purchaseIdempotencyKey = "";
        if (ActiveHold != null)
        {
            var holdIdToRelease = ActiveHold.HoldId;
            ActiveHold = null;
            await _api.ReleaseHoldAsync(holdIdToRelease, string.IsNullOrWhiteSpace(_activeCorrelationId) ? AerocacheApiClient.NewCorrelationId() : _activeCorrelationId);
            StatusMessage = "Bloqueo temporal liberado.";
        }
    }

    // =========================================================
    // 4. Confirm Payment (Single Idempotency-Key Preserved Across Retries!)
    // =========================================================
    public async Task ConfirmBookingPaymentAsync()
    {
        if (ActiveHold == null || SelectedFare == null) return;

        var corrId = string.IsNullOrWhiteSpace(_activeCorrelationId)
            ? AerocacheApiClient.NewCorrelationId()
            : _activeCorrelationId;

        foreach (var pax in CheckoutPassengers)
        {
            if (string.IsNullOrWhiteSpace(pax.FirstName) ||
                string.IsNullOrWhiteSpace(pax.LastName) ||
                string.IsNullOrWhiteSpace(pax.DocumentNumber))
            {
                ErrorMessage = $"Completa nombre, apellido y documento para {pax.HeaderLabel}.";
                ErrorSupportCode = corrId;
                return;
            }
        }

        if (string.IsNullOrWhiteSpace(ContactEmail))
        {
            ErrorMessage = "Ingresa un correo electrónico de contacto para enviar tu boleto.";
            ErrorSupportCode = corrId;
            return;
        }

        // Regla crítica de dinero (Reto 3): Si por alguna razón no existiera, se inicializa una vez;
        // si el usuario reintenta tras corte de red, se envía EXACTAMENTE la misma _purchaseIdempotencyKey.
        if (string.IsNullOrWhiteSpace(_purchaseIdempotencyKey))
        {
            _purchaseIdempotencyKey = $"buy-{ActiveHold.HoldId}";
        }

        IsBusy = true;
        ClearError();
        StatusMessage = "Procesando pago seguro y emitiendo boletos IATA...";

        try
        {
            var lockedTotal = ActiveHold.LockedPrice?.Total ?? SelectedFare.TotalPrice;
            var booking = await _api.CreateBookingAsync(
                ActiveHold.HoldId,
                CheckoutPassengers,
                ContactEmail,
                ContactPhone,
                SelectedFare.SegmentId,
                lockedTotal,
                PaymentReference,
                _purchaseIdempotencyKey,
                corrId,
                CurrentUser?.Id);

            // Solo limpiamos la Idempotency-Key cuando la compra finalizó con éxito
            ConfirmedBooking = booking;
            ActiveHold = null;
            _purchaseIdempotencyKey = "";
            _activeCorrelationId = "";
            IsCheckoutVisible = false;
            IsConfirmationVisible = true;
            FilterPnr = booking.Pnr;
            FilterLastName = CheckoutPassengers.FirstOrDefault()?.LastName ?? "";
            StatusMessage = $"🎉 ¡Compra confirmada! PNR {booking.Pnr} emitido.";
        }
        catch (Exception ex)
        {
            // IMPORTANTE: NO borramos _purchaseIdempotencyKey en error para que el reintento sea 100% idempotente
            SetError(ex, corrId);
            StatusMessage = "El pago no pudo completarse. Puedes reintentar de forma segura.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    // =========================================================
    // 5. Mis Reservas (Filtered Only), Boarding Passes & 2-Step Cancel
    // =========================================================
    public async Task LoadBookingsAsync()
    {
        var corrId = AerocacheApiClient.NewCorrelationId();
        ClearError();

        // Privacidad (Reto 3): Nunca pedir lista sin filtro
        string? emailFilter = CurrentUser?.Email;
        bool hasManualFilter = !string.IsNullOrWhiteSpace(FilterPnr) && !string.IsNullOrWhiteSpace(FilterLastName);

        if (string.IsNullOrWhiteSpace(emailFilter) && !hasManualFilter)
        {
            MyBookings.Clear();
            SelectedBookingDetail = null;
            ErrorMessage = "Inicia sesión en la pestaña Cuenta o ingresa tu PNR y Apellido para ver únicamente tus reservas.";
            ErrorSupportCode = corrId;
            return;
        }

        IsBusy = true;
        StatusMessage = "Consultando tus reservas...";

        try
        {
            var items = await _api.GetBookingsAsync(
                hasManualFilter ? null : emailFilter,
                FilterPnr,
                FilterLastName,
                corrId);

            MyBookings.Clear();
            foreach (var b in items)
            {
                MyBookings.Add(b);
            }

            if (MyBookings.Count == 1)
            {
                await LoadBookingDetailAsync(MyBookings[0].BookingId);
            }
            else if (MyBookings.Count == 0)
            {
                SelectedBookingDetail = null;
            }

            StatusMessage = $"✓ {MyBookings.Count} reserva(s) encontrada(s).";
        }
        catch (Exception ex)
        {
            SetError(ex, corrId);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task LoadBookingDetailAsync(string bookingId)
    {
        if (string.IsNullOrWhiteSpace(bookingId)) return;
        var corrId = AerocacheApiClient.NewCorrelationId();
        IsBusy = true;
        ClearError();

        try
        {
            var detail = await _api.GetBookingDetailAsync(bookingId, corrId);
            SelectedBookingDetail = detail;
            var currSeat = detail.Passengers.FirstOrDefault()?.CurrentSeat;
            if (!string.IsNullOrWhiteSpace(currSeat))
            {
                NewSeatForChange = currSeat;
            }
        }
        catch (Exception ex)
        {
            SetError(ex, corrId);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ExecuteCheckInAsync(string bookingId)
    {
        if (string.IsNullOrWhiteSpace(bookingId)) return;
        var corrId = AerocacheApiClient.NewCorrelationId();
        IsBusy = true;
        ClearError();
        StatusMessage = "Realizando Check-in digital...";

        try
        {
            await _api.PerformCheckInAsync(bookingId, corrId);
            await LoadBookingDetailAsync(bookingId);
            await ShowBoardingPassAsync(bookingId);
            if (IsLoggedIn || (!string.IsNullOrWhiteSpace(FilterPnr) && !string.IsNullOrWhiteSpace(FilterLastName)))
            {
                await LoadBookingsAsync();
            }
            StatusMessage = "✓ Check-in completado y pases de abordar listos.";
        }
        catch (Exception ex)
        {
            SetError(ex, corrId);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ShowBoardingPassAsync(string bookingId)
    {
        if (string.IsNullOrWhiteSpace(bookingId)) return;
        var corrId = AerocacheApiClient.NewCorrelationId();
        IsBusy = true;
        ClearError();

        try
        {
            var detail = SelectedBookingDetail?.BookingId == bookingId
                ? SelectedBookingDetail
                : await _api.GetBookingDetailAsync(bookingId, corrId);

            var passes = await _api.GetBoardingPassesAsync(bookingId, corrId);
            var cards = MatchBoardingPassesToPassengers(detail, passes);

            BoardingPassCards.Clear();
            foreach (var card in cards)
            {
                BoardingPassCards.Add(card);
            }

            IsBoardingPassVisible = true;
            StatusMessage = $"✓ {BoardingPassCards.Count} pase(s) de abordar cargado(s).";
        }
        catch (Exception ex)
        {
            SetError(ex, corrId);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Contrato v2: Empareja cada pase de abordar por passengerId y usa campos seat, barcode, boardingGroup y gate.
    /// </summary>
    public static List<PassengerBoardingPassCard> MatchBoardingPassesToPassengers(
        BookingDetailDto detail,
        IReadOnlyList<BoardingPassItemDto> passes)
    {
        var seg = detail.Itineraries.FirstOrDefault()?.Segments.FirstOrDefault();
        var flightNum = seg?.FlightNumber ?? "AC1401";
        var routeLabel = $"{seg?.Departure?.IataCode ?? "UIO"} ➔ {seg?.Arrival?.IataCode ?? "GYE"}";

        var result = new List<PassengerBoardingPassCard>();
        var matchedPassIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var pax in detail.Passengers)
        {
            var bp = passes.FirstOrDefault(p =>
                string.Equals(p.PassengerId, pax.PassengerId, StringComparison.OrdinalIgnoreCase));

            if (bp != null)
            {
                matchedPassIds.Add(bp.PassengerId);
                result.Add(new PassengerBoardingPassCard
                {
                    PassengerId = pax.PassengerId,
                    PassengerName = !string.IsNullOrWhiteSpace(bp.PassengerName) ? bp.PassengerName : pax.FullName,
                    DocumentNumber = pax.DocumentNumber,
                    Pnr = detail.Pnr,
                    FlightNumber = !string.IsNullOrWhiteSpace(bp.FlightNumber) ? bp.FlightNumber : flightNum,
                    RouteLabel = routeLabel,
                    Seat = bp.EffectiveSeat,
                    Gate = bp.EffectiveGate,
                    BoardingGroup = bp.EffectiveGroup,
                    Barcode = bp.EffectiveBarcode
                });
            }
        }

        // Si el servidor devolvió pases adicionales que no estaban en detail.Passengers, incluirlos también
        foreach (var bp in passes)
        {
            if (!matchedPassIds.Contains(bp.PassengerId))
            {
                result.Add(new PassengerBoardingPassCard
                {
                    PassengerId = bp.PassengerId,
                    PassengerName = bp.PassengerName ?? $"Pasajero {bp.PassengerId}",
                    DocumentNumber = "",
                    Pnr = detail.Pnr,
                    FlightNumber = bp.FlightNumber ?? flightNum,
                    RouteLabel = routeLabel,
                    Seat = bp.EffectiveSeat,
                    Gate = bp.EffectiveGate,
                    BoardingGroup = bp.EffectiveGroup,
                    Barcode = bp.EffectiveBarcode
                });
            }
        }

        return result;
    }

    public async Task ExecutePostSaleSeatChangeAsync()
    {
        if (SelectedBookingDetail == null || string.IsNullOrWhiteSpace(NewSeatForChange)) return;

        var pax = SelectedBookingDetail.Passengers.FirstOrDefault();
        var seg = SelectedBookingDetail.Itineraries.FirstOrDefault()?.Segments.FirstOrDefault();
        if (pax == null) return;

        var corrId = AerocacheApiClient.NewCorrelationId();
        IsBusy = true;
        ClearError();
        StatusMessage = $"Cambiando asiento a {NewSeatForChange.ToUpperInvariant()}...";

        try
        {
            await _api.ChangeSeatAsync(
                SelectedBookingDetail.BookingId,
                pax.PassengerId,
                seg?.SegmentId ?? "SEG-1",
                NewSeatForChange,
                Guid.NewGuid().ToString(),
                corrId);

            await LoadBookingDetailAsync(SelectedBookingDetail.BookingId);
            StatusMessage = $"✓ Asiento actualizado a {NewSeatForChange.ToUpperInvariant()}.";
        }
        catch (Exception ex)
        {
            SetError(ex, corrId);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Paso 1 de cancelación (Contrato v2): GET .../cancellation-quote
    /// </summary>
    public async Task RequestCancellationQuoteAsync(string bookingId)
    {
        if (string.IsNullOrWhiteSpace(bookingId)) return;
        var corrId = AerocacheApiClient.NewCorrelationId();
        IsBusy = true;
        ClearError();
        StatusMessage = "Cotizando reembolso de cancelación...";

        try
        {
            var quote = await _api.GetCancellationQuoteAsync(bookingId, corrId);
            ActiveCancelQuote = quote;
            _cancelIdempotencyKey = $"cancel-{bookingId}-{quote.QuoteId}";
            IsCancelQuoteVisible = true;
            StatusMessage = $"Cotización {quote.QuoteId} lista. Confirma para cancelar en el servidor.";
        }
        catch (Exception ex)
        {
            SetError(ex, corrId);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Paso 2 de cancelación (Contrato v2): POST .../cancel con quoteId real.
    /// Solo muestra "cancelada" si el servidor confirma status == CANCELLED.
    /// </summary>
    public async Task ConfirmCancellationWithQuoteAsync()
    {
        if (SelectedBookingDetail == null || ActiveCancelQuote == null) return;
        var bookingId = SelectedBookingDetail.BookingId;
        var corrId = AerocacheApiClient.NewCorrelationId();

        IsBusy = true;
        ClearError();
        StatusMessage = "Confirmando cancelación en el servidor...";

        try
        {
            var cancelResp = await _api.CancelBookingAsync(
                bookingId,
                ActiveCancelQuote.QuoteId,
                CancelReason,
                _cancelIdempotencyKey,
                corrId);

            // Re-consultar el detalle real del servidor para asegurar que quedó CANCELLED
            var verifiedDetail = await _api.GetBookingDetailAsync(bookingId, corrId);
            SelectedBookingDetail = verifiedDetail;

            bool serverConfirmedCancelled =
                string.Equals(cancelResp.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(verifiedDetail.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase);

            if (!serverConfirmedCancelled)
            {
                throw new ApiOperationException(
                    $"El servidor devolvió estado '{verifiedDetail.Status}' en lugar de CANCELLED. Verifica la reserva antes de asumirla cancelada.",
                    corrId,
                    409,
                    "CANCEL_NOT_CONFIRMED");
            }

            IsCancelQuoteVisible = false;
            ActiveCancelQuote = null;
            _cancelIdempotencyKey = "";

            if (IsLoggedIn || (!string.IsNullOrWhiteSpace(FilterPnr) && !string.IsNullOrWhiteSpace(FilterLastName)))
            {
                await LoadBookingsAsync();
                SelectedBookingDetail = verifiedDetail;
            }

            StatusMessage = $"✓ Reserva {verifiedDetail.Pnr} CANCELADA (confirmado por servidor). Asiento liberado.";
        }
        catch (Exception ex)
        {
            SetError(ex, corrId);
        }
        finally
        {
            IsBusy = false;
        }
    }

    // =========================================================
    // 6. Flight Status & Account (Login / Register / Logout)
    // =========================================================
    public async Task ExecuteFlightStatusQueryAsync()
    {
        if (string.IsNullOrWhiteSpace(StatusFlightNumber)) return;
        var corrId = AerocacheApiClient.NewCorrelationId();
        IsBusy = true;
        ClearError();
        StatusMessage = $"Consultando vuelo {StatusFlightNumber}...";

        try
        {
            var dateStr = StatusFlightDate.ToString("yyyy-MM-dd");
            FlightStatusResult = await _api.GetFlightStatusAsync(StatusFlightNumber, dateStr, corrId);
            StatusMessage = $"✓ Vuelo {FlightStatusResult.FlightNumber}: {FlightStatusResult.Status}";
        }
        catch (Exception ex)
        {
            SetError(ex, corrId);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ExecuteLoginAsync()
    {
        var corrId = AerocacheApiClient.NewCorrelationId();
        IsBusy = true;
        ClearError();
        StatusMessage = "Iniciando sesión segura...";

        try
        {
            var auth = await _api.LoginAsync(LoginEmail, LoginPassword, corrId);
            var user = auth.User ?? new UserProfileDto { Email = LoginEmail, Nombre = "Cliente", Apellido = "Aerocache" };
            await _sessionStore.SaveSessionAsync(user, auth.Token);
            ApplyUserProfile(user);
            StatusMessage = $"✓ Sesión cifrada iniciada: {user.FullName}";
            await LoadBookingsAsync();
        }
        catch (Exception ex)
        {
            SetError(ex, corrId);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ExecuteRegisterAsync()
    {
        var corrId = AerocacheApiClient.NewCorrelationId();
        if (string.IsNullOrWhiteSpace(RegNombre) || string.IsNullOrWhiteSpace(RegApellido) ||
            string.IsNullOrWhiteSpace(LoginEmail) || string.IsNullOrWhiteSpace(LoginPassword))
        {
            ErrorMessage = "Completa nombre, apellido, correo y contraseña para registrarte.";
            ErrorSupportCode = corrId;
            return;
        }

        IsBusy = true;
        ClearError();
        StatusMessage = "Creando cuenta en AEROCACHE...";

        try
        {
            var auth = await _api.RegisterClientAsync(RegNombre, RegApellido, LoginEmail, LoginPassword, RegDocumento, RegTelefono, corrId);
            var user = auth.User ?? new UserProfileDto
            {
                Nombre = RegNombre,
                Apellido = RegApellido,
                Email = LoginEmail,
                Documento = RegDocumento,
                Telefono = RegTelefono
            };
            await _sessionStore.SaveSessionAsync(user, auth.Token);
            ApplyUserProfile(user);
            IsRegisterMode = false;
            StatusMessage = $"✓ Cuenta creada y sesión guardada: {user.FullName}";
        }
        catch (Exception ex)
        {
            SetError(ex, corrId);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ExecuteLogoutAsync()
    {
        await _sessionStore.ClearSessionAsync();
        CurrentUser = null;
        MyBookings.Clear();
        SelectedBookingDetail = null;
        StatusMessage = "Sesión eliminada del almacenamiento cifrado.";
    }

    private static string ExtractTime(string iso)
    {
        if (string.IsNullOrWhiteSpace(iso)) return "06:30";
        int tIdx = iso.IndexOf('T');
        if (tIdx >= 0 && iso.Length >= tIdx + 6)
            return iso.Substring(tIdx + 1, 5);
        return iso;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
