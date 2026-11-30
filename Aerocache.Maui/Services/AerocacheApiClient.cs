using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Aerocache.Maui.Models;

namespace Aerocache.Maui.Services;

public class AerocacheApiClient
{
    private readonly HttpClient _http;
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public const string RenderProductionUrl = "https://apivuelosv1diegocevallos.onrender.com";
    public const string LocalhostUrl = "http://localhost:5200";

    public string BaseUrl { get; set; } = RenderProductionUrl;

    public AerocacheApiClient()
    {
        _http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
    }

    public async Task<bool> PingHealthAsync()
    {
        try
        {
            var resp = await _http.GetAsync($"{BaseUrl}/vuelos/health");
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<SearchResponseDto> SearchFlightsAsync(string origin, string destination, string departureDate, int adults = 1)
    {
        var payload = new
        {
            itineraries = new[]
            {
                new
                {
                    origin = origin.ToUpperInvariant(),
                    destination = destination.ToUpperInvariant(),
                    departureDate
                }
            },
            passengers = new
            {
                adults = Math.Max(1, adults),
                youths = 0,
                children = 0,
                infants = 0
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/vuelos/search")
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        req.Headers.Add("X-Device-Fingerprint", "maui-client-" + Guid.NewGuid().ToString("N")[..8]);

        using var resp = await _http.SendAsync(req);
        var raw = await resp.Content.ReadAsStringAsync();

        if (!resp.IsSuccessStatusCode)
        {
            throw new Exception(ExtractErrorDetail(raw, "Error al buscar vuelos disponibles."));
        }

        return JsonSerializer.Deserialize<SearchResponseDto>(raw, _jsonOptions) ?? new SearchResponseDto();
    }

    public async Task<SeatMapResponseDto> GetSeatMapAsync(string offerId, string segmentId)
    {
        var url = $"{BaseUrl}/vuelos/offers/{Uri.EscapeDataString(offerId)}/seatmap?segmentId={Uri.EscapeDataString(segmentId)}";
        using var resp = await _http.GetAsync(url);
        var raw = await resp.Content.ReadAsStringAsync();

        if (!resp.IsSuccessStatusCode)
        {
            throw new Exception(ExtractErrorDetail(raw, "Error al cargar el mapa de asientos."));
        }

        return JsonSerializer.Deserialize<SeatMapResponseDto>(raw, _jsonOptions) ?? new SeatMapResponseDto();
    }

    public async Task<HoldResponseDto> CreateHoldAsync(
        string offerId,
        string itineraryId,
        string cabinClass,
        string fareBrand,
        string segmentId,
        string? seatNumber,
        int adults = 1,
        string? correlationId = null)
    {
        var assignedSeats = !string.IsNullOrWhiteSpace(seatNumber)
            ? new[] { new { segmentId, seatNumber = seatNumber.Trim().ToUpperInvariant() } }
            : Array.Empty<object>();

        var payload = new
        {
            offerId,
            itinerarySelections = new[]
            {
                new { itineraryId, cabinClass, fareBrand }
            },
            passengersBreakdown = new
            {
                adults = Math.Max(1, adults),
                youths = 0,
                children = 0,
                infants = 0
            },
            assignedSeats,
            ttlMinutes = 15
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/vuelos/offers/hold")
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        if (!string.IsNullOrWhiteSpace(correlationId))
        {
            req.Headers.Add("X-Correlation-Id", correlationId);
        }

        using var resp = await _http.SendAsync(req);
        var raw = await resp.Content.ReadAsStringAsync();

        if (!resp.IsSuccessStatusCode)
        {
            throw new Exception(ExtractErrorDetail(raw, "No se pudo bloquear el asiento o tarifa seleccionada."));
        }

        return JsonSerializer.Deserialize<HoldResponseDto>(raw, _jsonOptions)
               ?? throw new Exception("Respuesta de hold vacía.");
    }

    public async Task ReleaseHoldAsync(string holdId)
    {
        if (string.IsNullOrWhiteSpace(holdId)) return;
        try
        {
            await _http.DeleteAsync($"{BaseUrl}/vuelos/offers/hold/{Uri.EscapeDataString(holdId)}");
        }
        catch { }
    }

    public async Task<BookingDetailDto> CreateBookingAsync(
        string holdId,
        string firstName,
        string lastName,
        string documentType,
        string documentNumber,
        string nationality,
        string birthDate,
        string gender,
        string email,
        string phone,
        string segmentId,
        string seatNumber,
        string lockedTotalAmount,
        string paymentRef)
    {
        var effectiveRef = string.IsNullOrWhiteSpace(paymentRef)
            ? "PAY-MAUI-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()
            : paymentRef.Trim();

        var payload = new
        {
            holdId,
            payment = new
            {
                paymentReference = effectiveRef,
                paymentReferenceValue = effectiveRef,
                provider = "BANCO_PICHINCHA",
                amount = new
                {
                    currency = "USD",
                    total = lockedTotalAmount
                }
            },
            passengers = new[]
            {
                new
                {
                    passengerId = "PAX-1",
                    passengerType = "ADULT",
                    firstName = firstName.Trim(),
                    lastName = lastName.Trim(),
                    documentType = string.IsNullOrWhiteSpace(documentType) ? "NATIONAL_ID" : documentType,
                    documentNumber = documentNumber.Trim(),
                    nationality = string.IsNullOrWhiteSpace(nationality) ? "EC" : nationality.Trim().ToUpperInvariant(),
                    birthDate = string.IsNullOrWhiteSpace(birthDate) ? "1998-05-15" : birthDate,
                    gender = string.IsNullOrWhiteSpace(gender) ? "M" : gender,
                    contact = new
                    {
                        email = email.Trim(),
                        phone = string.IsNullOrWhiteSpace(phone) ? "+593991234567" : phone.Trim()
                    },
                    assignedSeats = new[]
                    {
                        new
                        {
                            segmentId,
                            seatNumber = seatNumber.Trim().ToUpperInvariant()
                        }
                    }
                }
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/vuelos/bookings")
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        using var resp = await _http.SendAsync(req);
        var raw = await resp.Content.ReadAsStringAsync();

        if (!resp.IsSuccessStatusCode)
        {
            throw new Exception(ExtractErrorDetail(raw, "Error al confirmar y pagar la reserva."));
        }

        return JsonSerializer.Deserialize<BookingDetailDto>(raw, _jsonOptions)
               ?? throw new Exception("Respuesta de reserva vacía.");
    }

    public async Task<List<BookingSummaryDto>> GetBookingsAsync(string? pnr = null, string? email = null, string? lastName = null)
    {
        var queryParams = new List<string> { "limit=30" };
        if (!string.IsNullOrWhiteSpace(pnr))
            queryParams.Add($"pnr={Uri.EscapeDataString(pnr.Trim())}");
        if (!string.IsNullOrWhiteSpace(email))
            queryParams.Add($"email={Uri.EscapeDataString(email.Trim())}");
        if (!string.IsNullOrWhiteSpace(lastName))
            queryParams.Add($"lastName={Uri.EscapeDataString(lastName.Trim())}");

        var url = $"{BaseUrl}/vuelos/bookings?" + string.Join("&", queryParams);
        using var resp = await _http.GetAsync(url);
        var raw = await resp.Content.ReadAsStringAsync();

        if (!resp.IsSuccessStatusCode)
        {
            throw new Exception(ExtractErrorDetail(raw, "Error al consultar las reservas."));
        }

        var listResp = JsonSerializer.Deserialize<BookingListResponseDto>(raw, _jsonOptions);
        return listResp?.Items ?? new List<BookingSummaryDto>();
    }

    public async Task<BookingDetailDto> GetBookingDetailAsync(string bookingId)
    {
        using var resp = await _http.GetAsync($"{BaseUrl}/vuelos/bookings/{Uri.EscapeDataString(bookingId)}");
        var raw = await resp.Content.ReadAsStringAsync();

        if (!resp.IsSuccessStatusCode)
        {
            throw new Exception(ExtractErrorDetail(raw, "No se encontró el detalle de la reserva."));
        }

        return JsonSerializer.Deserialize<BookingDetailDto>(raw, _jsonOptions)
               ?? throw new Exception("Detalle de reserva vacío.");
    }

    public async Task PerformCheckInAsync(string bookingId)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/vuelos/bookings/{Uri.EscapeDataString(bookingId)}/check-in")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };
        using var resp = await _http.SendAsync(req);
        var raw = await resp.Content.ReadAsStringAsync();

        if (!resp.IsSuccessStatusCode)
        {
            throw new Exception(ExtractErrorDetail(raw, "No se pudo completar el Check-in."));
        }
    }

    public async Task<List<BoardingPassItemDto>> GetBoardingPassesAsync(string bookingId)
    {
        using var resp = await _http.GetAsync($"{BaseUrl}/vuelos/bookings/{Uri.EscapeDataString(bookingId)}/boarding-passes");
        var raw = await resp.Content.ReadAsStringAsync();

        if (!resp.IsSuccessStatusCode)
        {
            throw new Exception(ExtractErrorDetail(raw, "Tarjetas de embarque aún no disponibles. Realiza el Check-in primero."));
        }

        var dto = JsonSerializer.Deserialize<BoardingPassListResponseDto>(raw, _jsonOptions);
        return dto?.BoardingPasses ?? new List<BoardingPassItemDto>();
    }

    public async Task ChangeSeatAsync(string bookingId, string passengerId, string segmentId, string newSeatNumber)
    {
        var payload = new
        {
            seats = new[]
            {
                new
                {
                    passengerId,
                    segmentId,
                    seatNumber = newSeatNumber.Trim().ToUpperInvariant()
                }
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Put, $"{BaseUrl}/vuelos/bookings/{Uri.EscapeDataString(bookingId)}/seats")
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        using var resp = await _http.SendAsync(req);
        var raw = await resp.Content.ReadAsStringAsync();

        if (!resp.IsSuccessStatusCode)
        {
            throw new Exception(ExtractErrorDetail(raw, "No se pudo cambiar el asiento."));
        }
    }

    public async Task CancelBookingAsync(string bookingId, string reason = "Cancelado por el cliente desde App .NET MAUI")
    {
        var payload = new
        {
            quoteId = "Q-" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(),
            reason
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/vuelos/bookings/{Uri.EscapeDataString(bookingId)}/cancel")
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        using var resp = await _http.SendAsync(req);
        var raw = await resp.Content.ReadAsStringAsync();

        if (!resp.IsSuccessStatusCode)
        {
            throw new Exception(ExtractErrorDetail(raw, "No se pudo cancelar la reserva."));
        }
    }

    public async Task<FlightStatusDto> GetFlightStatusAsync(string flightNumber, string date)
    {
        var url = $"{BaseUrl}/vuelos/flights/{Uri.EscapeDataString(flightNumber.Trim().ToUpperInvariant())}/status?date={Uri.EscapeDataString(date)}";
        using var resp = await _http.GetAsync(url);
        var raw = await resp.Content.ReadAsStringAsync();

        if (!resp.IsSuccessStatusCode)
        {
            throw new Exception(ExtractErrorDetail(raw, $"No se encontró estado operativo para el vuelo {flightNumber}."));
        }

        return JsonSerializer.Deserialize<FlightStatusDto>(raw, _jsonOptions)
               ?? throw new Exception("Respuesta de estado de vuelo vacía.");
    }

    public async Task<UserProfileDto> LoginAsync(string email, string password)
    {
        var payload = new { email = email.Trim(), password };
        using var resp = await _http.PostAsJsonAsync($"{BaseUrl}/auth/login", payload);
        var raw = await resp.Content.ReadAsStringAsync();

        if (!resp.IsSuccessStatusCode)
        {
            throw new Exception(ExtractErrorDetail(raw, "Credenciales incorrectas."));
        }

        var auth = JsonSerializer.Deserialize<AuthUserResponseDto>(raw, _jsonOptions);
        return auth?.User ?? new UserProfileDto { Email = email, Nombre = "Cliente", Apellido = "Aerocache" };
    }

    private static string ExtractErrorDetail(string rawJson, string fallback)
    {
        if (string.IsNullOrWhiteSpace(rawJson)) return fallback;
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            if (root.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String)
                return d.GetString() ?? fallback;
            if (root.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String)
                return t.GetString() ?? fallback;
            if (root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                return m.GetString() ?? fallback;
        }
        catch { }
        return fallback;
    }
}
