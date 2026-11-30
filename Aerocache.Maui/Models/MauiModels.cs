using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace Aerocache.Maui.Models;

public class AirportOption
{
    public string Code { get; set; } = "";
    public string City { get; set; } = "";
    public string AirportName { get; set; } = "";
    public string DisplayName => $"{City} ({Code}) — {AirportName}";
}

// =========================================================
// API Contract v2 Search & Offer Models
// =========================================================
public class SearchResponseDto
{
    [JsonPropertyName("totalOffers")]
    public int TotalOffers { get; set; }

    [JsonPropertyName("offers")]
    public List<FlightOfferDto> Offers { get; set; } = new();
}

public class FlightOfferDto
{
    [JsonPropertyName("offerId")]
    public string OfferId { get; set; } = "";

    [JsonPropertyName("itineraries")]
    public List<ItineraryDto> Itineraries { get; set; } = new();

    [JsonPropertyName("grandTotal")]
    public MoneyDto? GrandTotal { get; set; }
}

public class ItineraryDto
{
    [JsonPropertyName("itineraryId")]
    public string ItineraryId { get; set; } = "";

    [JsonPropertyName("totalDurationMinutes")]
    public int TotalDurationMinutes { get; set; }

    [JsonPropertyName("segments")]
    public List<SegmentDto> Segments { get; set; } = new();

    [JsonPropertyName("pricingOptions")]
    public List<PricingOptionDto> PricingOptions { get; set; } = new();
}

public class SegmentDto
{
    [JsonPropertyName("segmentId")]
    public string SegmentId { get; set; } = "";

    [JsonPropertyName("flightNumber")]
    public string FlightNumber { get; set; } = "";

    [JsonPropertyName("aircraft")]
    public string Aircraft { get; set; } = "Airbus A320";

    [JsonPropertyName("durationMinutes")]
    public int DurationMinutes { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "SCHEDULED";

    [JsonPropertyName("departure")]
    public EndpointDto? Departure { get; set; }

    [JsonPropertyName("arrival")]
    public EndpointDto? Arrival { get; set; }
}

public class EndpointDto
{
    [JsonPropertyName("iataCode")]
    public string IataCode { get; set; } = "";

    [JsonPropertyName("at")]
    public string At { get; set; } = "";

    [JsonPropertyName("terminal")]
    public string Terminal { get; set; } = "T1";
}

public class PricingOptionDto
{
    [JsonPropertyName("cabinClass")]
    public string CabinClass { get; set; } = "ECONOMY";

    [JsonPropertyName("fareBrand")]
    public string FareBrand { get; set; } = "Light";

    [JsonPropertyName("availableSeats")]
    public int AvailableSeats { get; set; }

    [JsonPropertyName("baggageAllowance")]
    public BaggageAllowanceDto? BaggageAllowance { get; set; }

    [JsonPropertyName("fareRules")]
    public FareRulesDto? FareRules { get; set; }

    [JsonPropertyName("pricePerPassengerType")]
    public List<PassengerPriceDto> PricePerPassengerType { get; set; } = new();
}

public class BaggageAllowanceDto
{
    [JsonPropertyName("personalItemIncluded")]
    public bool PersonalItemIncluded { get; set; }

    [JsonPropertyName("carryOnIncluded")]
    public int CarryOnIncluded { get; set; }

    [JsonPropertyName("checkedBaggageIncluded")]
    public int CheckedBaggageIncluded { get; set; }
}

public class FareRulesDto
{
    [JsonPropertyName("isRefundable")]
    public bool IsRefundable { get; set; }

    [JsonPropertyName("isChangeable")]
    public bool IsChangeable { get; set; }
}

public class PassengerPriceDto
{
    [JsonPropertyName("passengerType")]
    public string PassengerType { get; set; } = "ADULT";

    [JsonPropertyName("price")]
    public MoneyDto? Price { get; set; }
}

public class MoneyDto
{
    [JsonPropertyName("currency")]
    public string Currency { get; set; } = "USD";

    [JsonPropertyName("baseFare")]
    public string? BaseFare { get; set; }

    [JsonPropertyName("taxes")]
    public string? Taxes { get; set; }

    [JsonPropertyName("total")]
    public string Total { get; set; } = "0.00";
}

// =========================================================
// UI View Card for a Flight + 3 Cabins (Light / Plus / Top)
// =========================================================
public class FlightCardItem
{
    public string OfferId { get; set; } = "";
    public string ItineraryId { get; set; } = "";
    public string SegmentId { get; set; } = "";
    public string FlightNumber { get; set; } = "";
    public string Aircraft { get; set; } = "Airbus A320";
    public string OriginIata { get; set; } = "";
    public string DestinationIata { get; set; } = "";
    public string DepartureTimeText { get; set; } = "";
    public string ArrivalTimeText { get; set; } = "";
    public string DepartureDateText { get; set; } = "";
    public string DurationText { get; set; } = "";
    public string StatusBadge { get; set; } = "DIRECTO";

    public FareCardOption LightOption { get; set; } = new();
    public FareCardOption PlusOption { get; set; } = new();
    public FareCardOption TopOption { get; set; } = new();
}

public class FareCardOption
{
    public string OfferId { get; set; } = "";
    public string ItineraryId { get; set; } = "";
    public string SegmentId { get; set; } = "";
    public string FlightNumber { get; set; } = "";
    public string RouteLabel { get; set; } = "";
    public string ScheduleLabel { get; set; } = "";
    public string CabinClass { get; set; } = "ECONOMY";
    public string FareBrand { get; set; } = "Light";
    public string DisplayTitle { get; set; } = "LIGHT";
    public string BaggageText { get; set; } = "Bolso personal";
    public string FlexibilityText { get; set; } = "Tarifa económica";
    public string BaseFare { get; set; } = "49.00";
    public string Taxes { get; set; } = "7.35";
    public string TotalPrice { get; set; } = "56.35";
    public string AccentHex { get; set; } = "#0284C7";
}

// =========================================================
// SeatMap Models (Airbus A320 Rows 1-24, Cols A-F)
// =========================================================
public class SeatMapResponseDto
{
    [JsonPropertyName("segmentId")]
    public string SegmentId { get; set; } = "";

    [JsonPropertyName("cabins")]
    public List<SeatCabinDto> Cabins { get; set; } = new();
}

public class SeatCabinDto
{
    [JsonPropertyName("cabinClass")]
    public string CabinClass { get; set; } = "";

    [JsonPropertyName("rows")]
    public List<SeatRowDto> Rows { get; set; } = new();
}

public class SeatRowDto
{
    [JsonPropertyName("rowNumber")]
    public int RowNumber { get; set; }

    [JsonPropertyName("seats")]
    public List<SeatItemDto> Seats { get; set; } = new();
}

public class SeatItemDto
{
    [JsonPropertyName("seatNumber")]
    public string SeatNumber { get; set; } = "";

    [JsonPropertyName("isAvailable")]
    public bool IsAvailable { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "AVAILABLE";

    [JsonPropertyName("characteristics")]
    public List<string> Characteristics { get; set; } = new();
}

public class SeatRowVisual
{
    public int RowNumber { get; set; }
    public string CabinBadge { get; set; } = "";
    public bool IsPremiumRow { get; set; }
    public SeatCellVisual SeatA { get; set; } = new();
    public SeatCellVisual SeatB { get; set; } = new();
    public SeatCellVisual SeatC { get; set; } = new();
    public SeatCellVisual SeatD { get; set; } = new();
    public SeatCellVisual SeatE { get; set; } = new();
    public SeatCellVisual SeatF { get; set; } = new();
}

public class SeatCellVisual : INotifyPropertyChanged
{
    private bool _isSelected;

    public string SeatNumber { get; set; } = "";
    public bool IsAvailable { get; set; } = true;
    public string Status { get; set; } = "AVAILABLE";
    public bool IsPremium { get; set; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(BackgroundColor));
                OnPropertyChanged(nameof(TextColor));
                OnPropertyChanged(nameof(BorderColor));
            }
        }
    }

    public Color BackgroundColor
    {
        get
        {
            if (IsSelected) return Color.FromArgb("#E8114B"); // LATAM Coral Selected
            if (!IsAvailable || Status == "BOOKED" || Status == "CHECKED_IN" || Status == "TICKETED")
                return Color.FromArgb("#CBD5E1"); // Occupied grey
            if (Status == "HELD")
                return Color.FromArgb("#FDE68A"); // Held amber
            return IsPremium ? Color.FromArgb("#EDE9FE") : Color.FromArgb("#E0F2FE");
        }
    }

    public Color TextColor
    {
        get
        {
            if (IsSelected) return Colors.White;
            if (!IsAvailable) return Color.FromArgb("#64748B");
            return IsPremium ? Color.FromArgb("#5B21B6") : Color.FromArgb("#0369A1");
        }
    }

    public Color BorderColor
    {
        get
        {
            if (IsSelected) return Color.FromArgb("#9F1239");
            if (!IsAvailable) return Color.FromArgb("#94A3B8");
            return IsPremium ? Color.FromArgb("#C4B5FD") : Color.FromArgb("#7DD3FC");
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

// =========================================================
// Hold, Booking, Boarding Pass & Flight Status Models
// =========================================================
public class HoldResponseDto
{
    [JsonPropertyName("holdId")]
    public string HoldId { get; set; } = "";

    [JsonPropertyName("status")]
    public string Status { get; set; } = "HELD";

    [JsonPropertyName("expiresAt")]
    public string ExpiresAt { get; set; } = "";

    [JsonPropertyName("ttlMinutes")]
    public int TtlMinutes { get; set; }

    [JsonPropertyName("lockedPrice")]
    public MoneyDto? LockedPrice { get; set; }
}

public class BookingListResponseDto
{
    [JsonPropertyName("items")]
    public List<BookingSummaryDto> Items { get; set; } = new();
}

public class BookingSummaryDto
{
    [JsonPropertyName("bookingId")]
    public string BookingId { get; set; } = "";

    [JsonPropertyName("pnr")]
    public string Pnr { get; set; } = "";

    [JsonPropertyName("status")]
    public string Status { get; set; } = "";

    [JsonPropertyName("origin")]
    public string? Origin { get; set; }

    [JsonPropertyName("destination")]
    public string? Destination { get; set; }

    [JsonPropertyName("departureDate")]
    public string? DepartureDate { get; set; }

    [JsonPropertyName("flightNumber")]
    public string? FlightNumber { get; set; }

    [JsonPropertyName("passengerName")]
    public string? PassengerName { get; set; }

    [JsonPropertyName("contactEmail")]
    public string? ContactEmail { get; set; }

    [JsonPropertyName("createdAt")]
    public string? CreatedAt { get; set; }

    [JsonPropertyName("grandTotal")]
    public MoneyDto? GrandTotal { get; set; }

    public string RouteSummary => $"{Origin ?? "UIO"} ➔ {Destination ?? "GYE"}  •  Vuelo {FlightNumber ?? "AC1401"}";
    public string TotalSummary => $"${GrandTotal?.Total ?? "56.35"} {GrandTotal?.Currency ?? "USD"}";
    public Color StatusColor => Status switch
    {
        "CHECKED_IN" => Color.FromArgb("#059669"),
        "CONFIRMED" => Color.FromArgb("#0284C7"),
        "CANCELLED" => Color.FromArgb("#DC2626"),
        _ => Color.FromArgb("#475569")
    };
}

public class BookingDetailDto
{
    [JsonPropertyName("bookingId")]
    public string BookingId { get; set; } = "";

    [JsonPropertyName("pnr")]
    public string Pnr { get; set; } = "";

    [JsonPropertyName("status")]
    public string Status { get; set; } = "";

    [JsonPropertyName("createdAt")]
    public string CreatedAt { get; set; } = "";

    [JsonPropertyName("grandTotal")]
    public MoneyDto? GrandTotal { get; set; }

    [JsonPropertyName("itineraries")]
    public List<ItineraryDto> Itineraries { get; set; } = new();

    [JsonPropertyName("passengers")]
    public List<BookingPassengerDto> Passengers { get; set; } = new();

    [JsonPropertyName("tickets")]
    public List<BookingTicketDto> Tickets { get; set; } = new();
}

public class BookingPassengerDto
{
    [JsonPropertyName("passengerId")]
    public string PassengerId { get; set; } = "";

    [JsonPropertyName("firstName")]
    public string FirstName { get; set; } = "";

    [JsonPropertyName("lastName")]
    public string LastName { get; set; } = "";

    [JsonPropertyName("documentNumber")]
    public string DocumentNumber { get; set; } = "";

    [JsonPropertyName("nationality")]
    public string Nationality { get; set; } = "EC";

    [JsonPropertyName("assignedSeats")]
    public List<AssignedSeatDto> AssignedSeats { get; set; } = new();

    public string FullName => $"{FirstName} {LastName}".Trim();
    public string CurrentSeat => AssignedSeats.FirstOrDefault()?.SeatNumber ?? "12A";
}

public class AssignedSeatDto
{
    [JsonPropertyName("segmentId")]
    public string SegmentId { get; set; } = "";

    [JsonPropertyName("seatNumber")]
    public string SeatNumber { get; set; } = "";
}

public class BookingTicketDto
{
    [JsonPropertyName("ticketId")]
    public string TicketId { get; set; } = "";

    [JsonPropertyName("eTicketNumber")]
    public string ETicketNumber { get; set; } = "";

    [JsonPropertyName("status")]
    public string Status { get; set; } = "ISSUED";

    [JsonPropertyName("issuedAt")]
    public string IssuedAt { get; set; } = "";
}

public class BoardingPassListResponseDto
{
    [JsonPropertyName("bookingId")]
    public string BookingId { get; set; } = "";

    [JsonPropertyName("boardingPasses")]
    public List<BoardingPassItemDto> BoardingPasses { get; set; } = new();
}

public class BoardingPassItemDto
{
    [JsonPropertyName("boardingPassId")]
    public string BoardingPassId { get; set; } = "";

    [JsonPropertyName("passengerId")]
    public string PassengerId { get; set; } = "";

    [JsonPropertyName("passengerName")]
    public string? PassengerName { get; set; }

    [JsonPropertyName("flightNumber")]
    public string? FlightNumber { get; set; }

    [JsonPropertyName("seatNumber")]
    public string SeatNumber { get; set; } = "";

    [JsonPropertyName("gate")]
    public string Gate { get; set; } = "A4";

    [JsonPropertyName("boardingGroup")]
    public string BoardingGroup { get; set; } = "GRUPO 1";

    [JsonPropertyName("boardingTime")]
    public string BoardingTime { get; set; } = "";

    [JsonPropertyName("barcodePayload")]
    public string BarcodePayload { get; set; } = "";
}

public class FlightStatusDto
{
    [JsonPropertyName("flightNumber")]
    public string FlightNumber { get; set; } = "";

    [JsonPropertyName("status")]
    public string Status { get; set; } = "";

    [JsonPropertyName("gate")]
    public string? Gate { get; set; }

    [JsonPropertyName("terminal")]
    public string? Terminal { get; set; }

    [JsonPropertyName("departure")]
    public EndpointDto? Departure { get; set; }

    [JsonPropertyName("arrival")]
    public EndpointDto? Arrival { get; set; }

    [JsonPropertyName("updatedAt")]
    public string? UpdatedAt { get; set; }
}

public class AuthUserResponseDto
{
    [JsonPropertyName("token")]
    public string? Token { get; set; }

    [JsonPropertyName("user")]
    public UserProfileDto? User { get; set; }
}

public class UserProfileDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("nombre")]
    public string Nombre { get; set; } = "";

    [JsonPropertyName("apellido")]
    public string Apellido { get; set; } = "";

    [JsonPropertyName("email")]
    public string Email { get; set; } = "";

    [JsonPropertyName("rol")]
    public string Rol { get; set; } = "CLIENTE";

    [JsonPropertyName("documento")]
    public string? Documento { get; set; }

    [JsonPropertyName("telefono")]
    public string? Telefono { get; set; }
}
