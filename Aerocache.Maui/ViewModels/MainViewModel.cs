using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Aerocache.Maui.Models;
using Aerocache.Maui.Services;

namespace Aerocache.Maui.ViewModels;

public class MainViewModel : INotifyPropertyChanged
{
    private readonly AerocacheApiClient _api;

    // Navigation Tabs: "search" | "bookings" | "status"
    private string _activeTab = "search";
    private bool _isBusy;
    private string _statusMessage = "Conectado a AEROCACHE Cloud (Render)";
    private string _errorMessage = "";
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
    private string _selectedSeatNumber = "12A";
    private SeatCellVisual? _currentSelectedCell;
    private string _activeCorrelationId = "";
    private HoldResponseDto? _activeHold;

    public ObservableCollection<SeatRowVisual> SeatRows { get; } = new();

    // Checkout Passenger & Payment Form
    private string _paxFirstName = "Diego";
    private string _paxLastName = "Cevallos";
    private string _paxDocType = "NATIONAL_ID";
    private string _paxDocNumber = "1751030295";
    private string _paxNationality = "EC";
    private string _paxEmail = "diego.cevallos@gmail.com";
    private string _paxPhone = "+593991234567";
    private string _paymentReference = "";

    private BookingDetailDto? _confirmedBooking;

    // Tab 2: Mis Viajes / Postventa
    private string _filterPnr = "";
    private string _filterEmail = "";
    private string _filterLastName = "";
    private BookingDetailDto? _selectedBookingDetail;
    private BoardingPassItemDto? _activeBoardingPass;
    private bool _isBoardingPassVisible;
    private string _newSeatForChange = "14C";

    public ObservableCollection<BookingSummaryDto> MyBookings { get; } = new();

    // Tab 3: Flight Status
    private string _statusFlightNumber = "AC1401";
    private DateTime _statusFlightDate = DateTime.Today.AddDays(1);
    private FlightStatusDto? _flightStatusResult;

    // Client Authentication State
    private bool _isAuthModalVisible;
    private string _loginEmail = "diego.cevallos@gmail.com";
    private string _loginPassword = "cliente123";
    private UserProfileDto? _currentUser;

    public MainViewModel(AerocacheApiClient api)
    {
        _api = api;
        _selectedOrigin = Airports[0];      // UIO
        _selectedDestination = Airports[1]; // GYE
        _paymentReference = "PAY-PICHINCHA-" + Random.Shared.Next(100000, 999999);

        // Commands
        SwitchTabCommand = new Command<string>(tab => ActiveTab = tab);
        ToggleBackendCommand = new Command(async () => await ToggleBackendAsync());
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

        // Mis Viajes Commands
        SearchBookingsCommand = new Command(async () => await LoadBookingsAsync());
        ClearBookingsFilterCommand = new Command(async () =>
        {
            FilterPnr = "";
            FilterEmail = "";
            FilterLastName = "";
            await LoadBookingsAsync();
        });
        InspectBookingCommand = new Command<BookingSummaryDto>(async item => await LoadBookingDetailAsync(item.BookingId));
        CheckInBookingCommand = new Command<string>(async bId => await ExecuteCheckInAsync(bId));
        ViewBoardingPassCommand = new Command<string>(async bId => await ShowBoardingPassAsync(bId));
        CloseBoardingPassCommand = new Command(() => IsBoardingPassVisible = false);
        ChangeSeatPostSaleCommand = new Command(async () => await ExecutePostSaleSeatChangeAsync());
        CancelBookingCommand = new Command<string>(async bId => await ExecuteCancelBookingAsync(bId));

        // Flight Status Commands
        QueryFlightStatusCommand = new Command(async () => await ExecuteFlightStatusQueryAsync());
        QuickFlightStatusCommand = new Command<string>(async fNum =>
        {
            StatusFlightNumber = fNum;
            await ExecuteFlightStatusQueryAsync();
        });

        // Auth Commands
        OpenAuthModalCommand = new Command(() => IsAuthModalVisible = true);
        CloseAuthModalCommand = new Command(() => IsAuthModalVisible = false);
        LoginCommand = new Command(async () => await ExecuteLoginAsync());
        LogoutCommand = new Command(() =>
        {
            CurrentUser = null;
            StatusMessage = "Sesión cerrada.";
        });
    }

    // =========================================================
    // Properties
    // =========================================================
    public string ActiveTab
    {
        get => _activeTab;
        set
        {
            if (_activeTab != value)
            {
                _activeTab = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsSearchTab));
                OnPropertyChanged(nameof(IsBookingsTab));
                OnPropertyChanged(nameof(IsStatusTab));
                OnPropertyChanged(nameof(SearchTabBg));
                OnPropertyChanged(nameof(BookingsTabBg));
                OnPropertyChanged(nameof(StatusTabBg));

                if (_activeTab == "bookings" && MyBookings.Count == 0)
                    _ = LoadBookingsAsync();
                else if (_activeTab == "status" && FlightStatusResult == null)
                    _ = ExecuteFlightStatusQueryAsync();
            }
        }
    }

    public bool IsSearchTab => ActiveTab == "search";
    public bool IsBookingsTab => ActiveTab == "bookings";
    public bool IsStatusTab => ActiveTab == "status";

    public Color SearchTabBg => IsSearchTab ? Color.FromArgb("#E8114B") : Color.FromArgb("#162A54");
    public Color BookingsTabBg => IsBookingsTab ? Color.FromArgb("#E8114B") : Color.FromArgb("#162A54");
    public Color StatusTabBg => IsStatusTab ? Color.FromArgb("#E8114B") : Color.FromArgb("#162A54");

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

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public string BackendBadgeText => _isRenderBackend
        ? "🌐 API: Render Cloud (Producción)"
        : "💻 API: Localhost (:5200)";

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
        set { _adultsCount = value; OnPropertyChanged(); }
    }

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

    public string SelectedSeatNumber
    {
        get => _selectedSeatNumber;
        set { _selectedSeatNumber = value; OnPropertyChanged(); }
    }

    public HoldResponseDto? ActiveHold
    {
        get => _activeHold;
        set { _activeHold = value; OnPropertyChanged(); }
    }

    public string PaxFirstName
    {
        get => _paxFirstName;
        set { _paxFirstName = value; OnPropertyChanged(); }
    }

    public string PaxLastName
    {
        get => _paxLastName;
        set { _paxLastName = value; OnPropertyChanged(); }
    }

    public string PaxDocType
    {
        get => _paxDocType;
        set { _paxDocType = value; OnPropertyChanged(); }
    }

    public string PaxDocNumber
    {
        get => _paxDocNumber;
        set { _paxDocNumber = value; OnPropertyChanged(); }
    }

    public string PaxNationality
    {
        get => _paxNationality;
        set { _paxNationality = value; OnPropertyChanged(); }
    }

    public string PaxEmail
    {
        get => _paxEmail;
        set { _paxEmail = value; OnPropertyChanged(); }
    }

    public string PaxPhone
    {
        get => _paxPhone;
        set { _paxPhone = value; OnPropertyChanged(); }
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
        }
    }

    public string ConfirmedETicket => ConfirmedBooking?.Tickets.FirstOrDefault()?.ETicketNumber ?? "045-892341209";

    public string FilterPnr
    {
        get => _filterPnr;
        set { _filterPnr = value; OnPropertyChanged(); }
    }

    public string FilterEmail
    {
        get => _filterEmail;
        set { _filterEmail = value; OnPropertyChanged(); }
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
        }
    }

    public bool HasSelectedBookingDetail => SelectedBookingDetail != null;
    public BookingPassengerDto? SelectedBookingPassenger => SelectedBookingDetail?.Passengers.FirstOrDefault();
    public string SelectedBookingTicket => SelectedBookingDetail?.Tickets.FirstOrDefault()?.ETicketNumber ?? "045-ISSUED";

    public BoardingPassItemDto? ActiveBoardingPass
    {
        get => _activeBoardingPass;
        set { _activeBoardingPass = value; OnPropertyChanged(); }
    }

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

    public bool IsAuthModalVisible
    {
        get => _isAuthModalVisible;
        set { _isAuthModalVisible = value; OnPropertyChanged(); }
    }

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

    public UserProfileDto? CurrentUser
    {
        get => _currentUser;
        set
        {
            _currentUser = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsLoggedIn));
            OnPropertyChanged(nameof(IsLoggedOut));
            OnPropertyChanged(nameof(UserDisplayText));
        }
    }

    public bool IsLoggedIn => CurrentUser != null;
    public bool IsLoggedOut => CurrentUser == null;
    public string UserDisplayText => CurrentUser != null
        ? $"👤 {CurrentUser.Nombre} {CurrentUser.Apellido} ({CurrentUser.Email})"
        : "🔑 Iniciar Sesión";

    // =========================================================
    // Commands
    // =========================================================
    public ICommand SwitchTabCommand { get; }
    public ICommand ToggleBackendCommand { get; }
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
    public ICommand ClearBookingsFilterCommand { get; }
    public ICommand InspectBookingCommand { get; }
    public ICommand CheckInBookingCommand { get; }
    public ICommand ViewBoardingPassCommand { get; }
    public ICommand CloseBoardingPassCommand { get; }
    public ICommand ChangeSeatPostSaleCommand { get; }
    public ICommand CancelBookingCommand { get; }
    public ICommand QueryFlightStatusCommand { get; }
    public ICommand QuickFlightStatusCommand { get; }
    public ICommand OpenAuthModalCommand { get; }
    public ICommand CloseAuthModalCommand { get; }
    public ICommand LoginCommand { get; }
    public ICommand LogoutCommand { get; }

    // =========================================================
    // Logic & Flows
    // =========================================================
    public async Task InitializeAsync()
    {
        _ = _api.PingHealthAsync();
        await SearchFlightsAsync();
    }

    private async Task ToggleBackendAsync()
    {
        _isRenderBackend = !_isRenderBackend;
        _api.BaseUrl = _isRenderBackend ? AerocacheApiClient.RenderProductionUrl : AerocacheApiClient.LocalhostUrl;
        OnPropertyChanged(nameof(BackendBadgeText));

        StatusMessage = $"Cambiando conexión a {_api.BaseUrl}...";
        bool healthy = await _api.PingHealthAsync();
        StatusMessage = healthy
            ? $"🟢 Conectado exitosamente a {_api.BaseUrl}"
            : $"⚠️ {_api.BaseUrl} no respondió al ping; verifica que esté encendido.";
        await SearchFlightsAsync();
    }

    private void SwapAirports()
    {
        var temp = SelectedOrigin;
        SelectedOrigin = SelectedDestination;
        SelectedDestination = temp;
    }

    public async Task SearchFlightsAsync()
    {
        if (SelectedOrigin.Code == SelectedDestination.Code)
        {
            ErrorMessage = "El aeropuerto de origen y destino no pueden ser el mismo.";
            return;
        }

        IsBusy = true;
        ErrorMessage = "";
        StatusMessage = $"Buscando vuelos {SelectedOrigin.Code} ➔ {SelectedDestination.Code}...";

        try
        {
            var dateStr = DepartureDate.ToString("yyyy-MM-dd");
            var res = await _api.SearchFlightsAsync(SelectedOrigin.Code, SelectedDestination.Code, dateStr, AdultsCount);

            SearchResults.Clear();
            foreach (var offer in res.Offers)
            {
                var itin = offer.Itineraries.FirstOrDefault();
                var seg = itin?.Segments.FirstOrDefault();
                if (itin == null || seg == null) continue;

                var depIso = seg.Departure?.At ?? "";
                var arrIso = seg.Arrival?.At ?? "";

                string depTime = ExtractTime(depIso);
                string arrTime = ExtractTime(arrIso);

                var card = new FlightCardItem
                {
                    OfferId = offer.OfferId,
                    ItineraryId = itin.ItineraryId,
                    SegmentId = seg.SegmentId,
                    FlightNumber = seg.FlightNumber,
                    Aircraft = seg.Aircraft,
                    OriginIata = seg.Departure?.IataCode ?? SelectedOrigin.Code,
                    DestinationIata = seg.Arrival?.IataCode ?? SelectedDestination.Code,
                    DepartureTimeText = depTime,
                    ArrivalTimeText = arrTime,
                    DepartureDateText = dateStr,
                    DurationText = $"{seg.DurationMinutes} min • Directo",
                    StatusBadge = seg.Status
                };

                var pLight = itin.PricingOptions.FirstOrDefault(p =>
                    p.FareBrand.Equals("Light", StringComparison.OrdinalIgnoreCase) ||
                    p.FareBrand.Equals("BASIC", StringComparison.OrdinalIgnoreCase))
                    ?? itin.PricingOptions.FirstOrDefault();

                var pPlus = itin.PricingOptions.FirstOrDefault(p =>
                    p.FareBrand.Equals("Plus", StringComparison.OrdinalIgnoreCase) ||
                    p.FareBrand.Equals("PLUS", StringComparison.OrdinalIgnoreCase))
                    ?? pLight;

                var pTop = itin.PricingOptions.FirstOrDefault(p =>
                    p.FareBrand.Equals("Top", StringComparison.OrdinalIgnoreCase) ||
                    p.FareBrand.Equals("TOP", StringComparison.OrdinalIgnoreCase))
                    ?? itin.PricingOptions.LastOrDefault();

                card.LightOption = BuildFareOption(card, pLight, "LIGHT", "ECONOMY", "Light", "Bolso personal incluido", "Cambios con cargo", "#0284C7", AdultsCount);
                card.PlusOption = BuildFareOption(card, pPlus, "PLUS (Recomendada)", "ECONOMY", "Plus", "Carry-on 10kg + 1 Maleta 23kg", "Cambios sin penalidad", "#00A88F", AdultsCount);
                card.TopOption = BuildFareOption(card, pTop, "TOP PREMIUM", "PREMIUM_ECONOMY", "Top", "Cabina Premium (Filas 1-3) + 23kg", "100% Reembolsable", "#E8114B", AdultsCount);

                SearchResults.Add(card);
            }

            StatusMessage = $"✓ {SearchResults.Count} vuelos directos encontrados ({SelectedOrigin.City} ➔ {SelectedDestination.City})";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            StatusMessage = "Error en búsqueda de vuelos.";
        }
        finally
        {
            IsBusy = false;
        }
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
        decimal baseDec = decimal.TryParse(price?.BaseFare, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var b) ? b * adults : 49.00m * adults;
        decimal taxDec = decimal.TryParse(price?.Taxes, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var t) ? t * adults : 7.35m * adults;
        decimal totDec = decimal.TryParse(price?.Total, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var tot) ? tot * adults : (baseDec + taxDec);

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
            BaseFare = baseDec.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
            Taxes = taxDec.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
            TotalPrice = totDec.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
            AccentHex = accentHex
        };
    }

    private async Task OpenSeatMapForFareAsync(FareCardOption? fare)
    {
        if (fare == null) return;
        SelectedFare = fare;
        IsBusy = true;
        ErrorMessage = "";
        StatusMessage = $"Cargando mapa de asientos Airbus A320 para vuelo {fare.FlightNumber}...";

        try
        {
            var seatMap = await _api.GetSeatMapAsync(fare.OfferId, fare.SegmentId);
            SeatRows.Clear();
            _currentSelectedCell = null;

            bool wantPremium = fare.CabinClass.Equals("PREMIUM_ECONOMY", StringComparison.OrdinalIgnoreCase);
            string defaultCandidate = wantPremium ? "2A" : "12A";
            SeatCellVisual? firstAvailableCell = null;

            foreach (var cabin in seatMap.Cabins)
            {
                bool isPremCabin = cabin.CabinClass.Equals("PREMIUM_ECONOMY", StringComparison.OrdinalIgnoreCase);
                foreach (var row in cabin.Rows)
                {
                    var visualRow = new SeatRowVisual
                    {
                        RowNumber = row.RowNumber,
                        IsPremiumRow = isPremCabin,
                        CabinBadge = isPremCabin ? "PREMIUM" : "ECONOMY",
                        SeatA = CreateCell(row, "A", isPremCabin),
                        SeatB = CreateCell(row, "B", isPremCabin),
                        SeatC = CreateCell(row, "C", isPremCabin),
                        SeatD = CreateCell(row, "D", isPremCabin),
                        SeatE = CreateCell(row, "E", isPremCabin),
                        SeatF = CreateCell(row, "F", isPremCabin)
                    };

                    foreach (var cell in new[] { visualRow.SeatA, visualRow.SeatB, visualRow.SeatC, visualRow.SeatD, visualRow.SeatE, visualRow.SeatF })
                    {
                        if (cell.IsAvailable && firstAvailableCell == null && isPremCabin == wantPremium)
                        {
                            firstAvailableCell = cell;
                        }
                        if (cell.IsAvailable && cell.SeatNumber.Equals(defaultCandidate, StringComparison.OrdinalIgnoreCase))
                        {
                            firstAvailableCell = cell;
                        }
                    }

                    SeatRows.Add(visualRow);
                }
            }

            if (firstAvailableCell != null)
            {
                SelectSeatCell(firstAvailableCell);
            }

            IsSeatMapVisible = true;
            StatusMessage = $"Selecciona tu asiento en el Airbus A320 ({fare.DisplayTitle}).";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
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

    private void SelectSeatCell(SeatCellVisual? cell)
    {
        if (cell == null) return;
        if (!cell.IsAvailable)
        {
            ErrorMessage = $"El asiento {cell.SeatNumber} no está disponible ({cell.Status}). Elige otro asiento.";
            return;
        }

        ErrorMessage = "";
        if (_currentSelectedCell != null)
            _currentSelectedCell.IsSelected = false;

        cell.IsSelected = true;
        _currentSelectedCell = cell;
        SelectedSeatNumber = cell.SeatNumber;
    }

    private async Task ConfirmSeatAndCreateHoldAsync()
    {
        if (SelectedFare == null) return;

        IsBusy = true;
        ErrorMessage = "";
        StatusMessage = $"Creando bloqueo temporal (Hold) para asiento {SelectedSeatNumber}...";

        try
        {
            if (string.IsNullOrWhiteSpace(_activeCorrelationId))
            {
                _activeCorrelationId = "corr-maui-" + Guid.NewGuid().ToString("N")[..10];
            }

            var previousHoldId = ActiveHold?.HoldId;

            // Contrato v2: Cada POST /offers/hold con nuevo Idempotency-Key crea un holdId nuevo (201 Created)
            var newHold = await _api.CreateHoldAsync(
                SelectedFare.OfferId,
                SelectedFare.ItineraryId,
                SelectedFare.CabinClass,
                SelectedFare.FareBrand,
                SelectedFare.SegmentId,
                SelectedSeatNumber,
                AdultsCount,
                _activeCorrelationId);

            // Si había un hold previo en esta sesión, lo liberamos con DELETE
            if (!string.IsNullOrWhiteSpace(previousHoldId) && previousHoldId != newHold.HoldId)
            {
                await _api.ReleaseHoldAsync(previousHoldId);
            }

            ActiveHold = newHold;
            PaymentReference = "PAY-PICHINCHA-" + Random.Shared.Next(100000, 999999);
            IsSeatMapVisible = false;
            IsCheckoutVisible = true;
            StatusMessage = $"✓ Hold {newHold.HoldId[..8]} activo por {newHold.TtlMinutes} min. Asiento {SelectedSeatNumber} bloqueado.";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task CancelCheckoutHoldAsync()
    {
        IsCheckoutVisible = false;
        if (ActiveHold != null)
        {
            var holdIdToRelease = ActiveHold.HoldId;
            ActiveHold = null;
            await _api.ReleaseHoldAsync(holdIdToRelease);
            StatusMessage = "Hold liberado correctamente.";
        }
    }

    private async Task ConfirmBookingPaymentAsync()
    {
        if (ActiveHold == null || SelectedFare == null) return;

        if (string.IsNullOrWhiteSpace(PaxFirstName) || string.IsNullOrWhiteSpace(PaxLastName) || string.IsNullOrWhiteSpace(PaxDocNumber))
        {
            ErrorMessage = "Por favor completa nombre, apellido y número de documento del pasajero.";
            return;
        }

        IsBusy = true;
        ErrorMessage = "";
        StatusMessage = "Procesando pago y emitiendo reserva + boleto electrónico IATA (045)...";

        try
        {
            var lockedTotal = ActiveHold.LockedPrice?.Total ?? SelectedFare.TotalPrice;
            var booking = await _api.CreateBookingAsync(
                ActiveHold.HoldId,
                PaxFirstName,
                PaxLastName,
                PaxDocType,
                PaxDocNumber,
                PaxNationality,
                "1998-05-15",
                "M",
                PaxEmail,
                PaxPhone,
                SelectedFare.SegmentId,
                SelectedSeatNumber,
                lockedTotal,
                PaymentReference);

            ConfirmedBooking = booking;
            ActiveHold = null;
            _activeCorrelationId = "";
            IsCheckoutVisible = false;
            IsConfirmationVisible = true;
            StatusMessage = $"🎉 ¡Reserva {booking.Pnr} confirmada exitosamente!";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task LoadBookingsAsync()
    {
        IsBusy = true;
        ErrorMessage = "";
        StatusMessage = "Consultando reservas en AEROCACHE...";

        try
        {
            var items = await _api.GetBookingsAsync(FilterPnr, FilterEmail, FilterLastName);
            MyBookings.Clear();
            foreach (var b in items)
            {
                MyBookings.Add(b);
            }

            if (MyBookings.Count > 0)
            {
                await LoadBookingDetailAsync(MyBookings[0].BookingId);
            }
            else
            {
                SelectedBookingDetail = null;
            }

            StatusMessage = $"✓ {MyBookings.Count} reservas cargadas.";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadBookingDetailAsync(string bookingId)
    {
        if (string.IsNullOrWhiteSpace(bookingId)) return;
        try
        {
            var detail = await _api.GetBookingDetailAsync(bookingId);
            SelectedBookingDetail = detail;
            var currSeat = detail.Passengers.FirstOrDefault()?.CurrentSeat;
            if (!string.IsNullOrWhiteSpace(currSeat))
            {
                NewSeatForChange = currSeat;
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    private async Task ExecuteCheckInAsync(string bookingId)
    {
        if (string.IsNullOrWhiteSpace(bookingId)) return;
        IsBusy = true;
        ErrorMessage = "";
        StatusMessage = "Realizando Check-in digital y generando tarjeta de embarque...";

        try
        {
            await _api.PerformCheckInAsync(bookingId);
            await LoadBookingsAsync();
            await LoadBookingDetailAsync(bookingId);
            await ShowBoardingPassAsync(bookingId);
            StatusMessage = "✓ Check-in completado y Pase de Abordar emitido.";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ShowBoardingPassAsync(string bookingId)
    {
        if (string.IsNullOrWhiteSpace(bookingId)) return;
        IsBusy = true;
        ErrorMessage = "";

        try
        {
            var passes = await _api.GetBoardingPassesAsync(bookingId);
            var firstPass = passes.FirstOrDefault();
            if (firstPass == null && SelectedBookingDetail != null)
            {
                var p = SelectedBookingDetail.Passengers.FirstOrDefault();
                var seg = SelectedBookingDetail.Itineraries.FirstOrDefault()?.Segments.FirstOrDefault();
                firstPass = new BoardingPassItemDto
                {
                    BoardingPassId = "BP-" + SelectedBookingDetail.Pnr,
                    PassengerName = p?.FullName ?? "Pasajero Aerocache",
                    FlightNumber = seg?.FlightNumber ?? "AC1401",
                    SeatNumber = p?.CurrentSeat ?? "12A",
                    Gate = "A4",
                    BoardingGroup = "GRUPO 1",
                    BoardingTime = ExtractTime(seg?.Departure?.At ?? ""),
                    BarcodePayload = $"M1{p?.LastName}/{p?.FirstName} E{SelectedBookingDetail.Pnr} UIOGYEAC 1401"
                };
            }

            ActiveBoardingPass = firstPass;
            IsBoardingPassVisible = true;
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ExecutePostSaleSeatChangeAsync()
    {
        if (SelectedBookingDetail == null || string.IsNullOrWhiteSpace(NewSeatForChange)) return;

        var pax = SelectedBookingDetail.Passengers.FirstOrDefault();
        var seg = SelectedBookingDetail.Itineraries.FirstOrDefault()?.Segments.FirstOrDefault();
        if (pax == null) return;

        IsBusy = true;
        ErrorMessage = "";
        StatusMessage = $"Cambiando asiento a {NewSeatForChange.ToUpperInvariant()}...";

        try
        {
            await _api.ChangeSeatAsync(
                SelectedBookingDetail.BookingId,
                pax.PassengerId,
                seg?.SegmentId ?? "SEG-1",
                NewSeatForChange);

            await LoadBookingDetailAsync(SelectedBookingDetail.BookingId);
            StatusMessage = $"✓ Asiento actualizado a {NewSeatForChange.ToUpperInvariant()} en la reserva {SelectedBookingDetail.Pnr}.";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ExecuteCancelBookingAsync(string bookingId)
    {
        if (string.IsNullOrWhiteSpace(bookingId)) return;
        IsBusy = true;
        ErrorMessage = "";
        StatusMessage = "Cancelando reserva y liberando asiento...";

        try
        {
            await _api.CancelBookingAsync(bookingId);
            await LoadBookingsAsync();
            await LoadBookingDetailAsync(bookingId);
            StatusMessage = "✓ Reserva cancelada y asiento liberado en el mapa del avión.";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ExecuteFlightStatusQueryAsync()
    {
        if (string.IsNullOrWhiteSpace(StatusFlightNumber)) return;
        IsBusy = true;
        ErrorMessage = "";
        StatusMessage = $"Consultando estado operativo en tiempo real de {StatusFlightNumber}...";

        try
        {
            var dateStr = StatusFlightDate.ToString("yyyy-MM-dd");
            FlightStatusResult = await _api.GetFlightStatusAsync(StatusFlightNumber, dateStr);
            StatusMessage = $"✓ Estado de {FlightStatusResult.FlightNumber}: {FlightStatusResult.Status}";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ExecuteLoginAsync()
    {
        IsBusy = true;
        ErrorMessage = "";
        try
        {
            var user = await _api.LoginAsync(LoginEmail, LoginPassword);
            CurrentUser = user;
            PaxFirstName = user.Nombre;
            PaxLastName = user.Apellido;
            PaxEmail = user.Email;
            if (!string.IsNullOrWhiteSpace(user.Documento)) PaxDocNumber = user.Documento;
            if (!string.IsNullOrWhiteSpace(user.Telefono)) PaxPhone = user.Telefono;

            IsAuthModalVisible = false;
            StatusMessage = $"✓ Bienvenido, {user.Nombre} {user.Apellido}.";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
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
