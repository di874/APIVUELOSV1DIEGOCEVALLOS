using System.Text;
using System.Text.Json;
using Aerocache.Maui.Models;

namespace Aerocache.Maui.Services;

public interface IAerocacheApiClient
{
    string BaseUrl { get; set; }
    Task<bool> PingHealthAsync();
    Task<SearchResponseDto> SearchFlightsAsync(string origin, string destination, string departureDate, int adults, string correlationId);
    Task<SeatMapResponseDto> GetSeatMapAsync(string offerId, string segmentId, string correlationId);
    Task<HoldResponseDto> CreateHoldAsync(
        string offerId,
        string itineraryId,
        string cabinClass,
        string fareBrand,
        string segmentId,
        IReadOnlyList<string> seatNumbers,
        int adults,
        string idempotencyKey,
        string correlationId);
    Task ReleaseHoldAsync(string holdId, string correlationId);
    Task<BookingDetailDto> CreateBookingAsync(
        string holdId,
        IReadOnlyList<PassengerCheckoutItem> passengers,
        string contactEmail,
        string contactPhone,
        string segmentId,
        string lockedTotalAmount,
        string paymentRef,
        string idempotencyKey,
        string correlationId,
        string? userId = null);
    Task<List<BookingSummaryDto>> GetBookingsAsync(string? email, string? pnr, string? lastName, string correlationId);
    Task<BookingDetailDto> GetBookingDetailAsync(string bookingId, string correlationId);
    Task PerformCheckInAsync(string bookingId, string correlationId);
    Task<List<BoardingPassItemDto>> GetBoardingPassesAsync(string bookingId, string correlationId);
    Task ChangeSeatAsync(string bookingId, string passengerId, string segmentId, string newSeatNumber, string idempotencyKey, string correlationId);
    Task<CancellationQuoteDto> GetCancellationQuoteAsync(string bookingId, string correlationId);
    Task<CancelBookingResponseDto> CancelBookingAsync(string bookingId, string quoteId, string reason, string idempotencyKey, string correlationId);
    Task<FlightStatusDto> GetFlightStatusAsync(string flightNumber, string date, string correlationId);
    Task<AuthUserResponseDto> LoginAsync(string email, string password, string correlationId);
    Task<AuthUserResponseDto> RegisterClientAsync(string nombre, string apellido, string email, string password, string documento, string telefono, string correlationId);
}

public class AerocacheApiClient : IAerocacheApiClient
{
    private readonly HttpClient _http;
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    // Solo URL pública del servicio (nunca llaves secretas en la app móvil)
    public const string RenderProductionUrl = "https://apivuelosv1diegocevallos.onrender.com";
    public const string LocalhostUrl = "http://localhost:5200";

    public string BaseUrl { get; set; } = RenderProductionUrl;

    public AerocacheApiClient(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
    }

    public static string NewCorrelationId() => $"corr-maui-{Guid.NewGuid():N}"[..22];

    public async Task<bool> PingHealthAsync()
    {
        try
        {
            using var resp = await _http.GetAsync($"{BaseUrl}/vuelos/health");
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<SearchResponseDto> SearchFlightsAsync(string origin, string destination, string departureDate, int adults, string correlationId)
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

        using var req = CreateJsonRequest(HttpMethod.Post, $"{BaseUrl}/vuelos/search", payload, correlationId);
        req.Headers.Add("X-Device-Fingerprint", "maui-mobile-v3");

        return await SendAndDeserializeAsync<SearchResponseDto>(req, correlationId, "Error al buscar vuelos disponibles.");
    }

    public async Task<SeatMapResponseDto> GetSeatMapAsync(string offerId, string segmentId, string correlationId)
    {
        var url = $"{BaseUrl}/vuelos/offers/{Uri.EscapeDataString(offerId)}/seatmap?segmentId={Uri.EscapeDataString(segmentId)}";
        using var req = CreateRequest(HttpMethod.Get, url, correlationId);
        return await SendAndDeserializeAsync<SeatMapResponseDto>(req, correlationId, "Error al cargar el mapa de asientos del avión.");
    }

    public async Task<HoldResponseDto> CreateHoldAsync(
        string offerId,
        string itineraryId,
        string cabinClass,
        string fareBrand,
        string segmentId,
        IReadOnlyList<string> seatNumbers,
        int adults,
        string idempotencyKey,
        string correlationId)
    {
        var assignedSeats = seatNumbers
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => new { segmentId, seatNumber = s.Trim().ToUpperInvariant() })
            .ToArray();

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

        using var req = CreateJsonRequest(HttpMethod.Post, $"{BaseUrl}/vuelos/offers/hold", payload, correlationId, idempotencyKey);
        return await SendAndDeserializeAsync<HoldResponseDto>(req, correlationId, "No se pudo bloquear el asiento o la tarifa seleccionada.");
    }

    public async Task ReleaseHoldAsync(string holdId, string correlationId)
    {
        if (string.IsNullOrWhiteSpace(holdId)) return;
        try
        {
            using var req = CreateRequest(HttpMethod.Delete, $"{BaseUrl}/vuelos/offers/hold/{Uri.EscapeDataString(holdId)}", correlationId);
            await _http.SendAsync(req);
        }
        catch
        {
            // Liberación en mejor esfuerzo
        }
    }

    public async Task<BookingDetailDto> CreateBookingAsync(
        string holdId,
        IReadOnlyList<PassengerCheckoutItem> passengers,
        string contactEmail,
        string contactPhone,
        string segmentId,
        string lockedTotalAmount,
        string paymentRef,
        string idempotencyKey,
        string correlationId,
        string? userId = null)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            throw new ArgumentException("Se requiere una Idempotency-Key fija por compra para prevenir cobros duplicados.", nameof(idempotencyKey));

        var effectiveRef = string.IsNullOrWhiteSpace(paymentRef)
            ? "PAY-MAUI-" + correlationId[^8..].ToUpperInvariant()
            : paymentRef.Trim();

        var paxArray = passengers.Select(p => new
        {
            passengerId = p.PassengerId,
            passengerType = "ADULT",
            firstName = p.FirstName.Trim(),
            lastName = p.LastName.Trim(),
            documentType = string.IsNullOrWhiteSpace(p.DocumentType) ? "NATIONAL_ID" : p.DocumentType,
            documentNumber = p.DocumentNumber.Trim(),
            nationality = string.IsNullOrWhiteSpace(p.Nationality) ? "EC" : p.Nationality.Trim().ToUpperInvariant(),
            birthDate = "1998-05-15",
            gender = "M",
            contact = new
            {
                email = contactEmail.Trim(),
                phone = string.IsNullOrWhiteSpace(contactPhone) ? "+593991234567" : contactPhone.Trim()
            },
            assignedSeats = !string.IsNullOrWhiteSpace(p.SeatNumber)
                ? new[] { new { segmentId, seatNumber = p.SeatNumber.Trim().ToUpperInvariant() } }
                : Array.Empty<object>()
        }).ToArray();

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
            passengers = paxArray
        };

        using var req = CreateJsonRequest(HttpMethod.Post, $"{BaseUrl}/vuelos/bookings", payload, correlationId, idempotencyKey);
        if (!string.IsNullOrWhiteSpace(userId))
        {
            req.Headers.Add("X-User-Id", userId);
        }

        return await SendAndDeserializeAsync<BookingDetailDto>(req, correlationId, "Error al confirmar el pago y emitir la reserva.");
    }

    /// <summary>
    /// Privacidad (Reto 3): Nunca solicita reservas sin filtro. Requiere correo del usuario autenticado
    /// o una búsqueda explícita por PNR + Apellido.
    /// </summary>
    public async Task<List<BookingSummaryDto>> GetBookingsAsync(string? email, string? pnr, string? lastName, string correlationId)
    {
        bool hasEmail = !string.IsNullOrWhiteSpace(email);
        bool hasPnrAndLastName = !string.IsNullOrWhiteSpace(pnr) && !string.IsNullOrWhiteSpace(lastName);

        if (!hasEmail && !hasPnrAndLastName)
        {
            throw new ApiOperationException(
                "Por privacidad, inicia sesión o ingresa tu código PNR y apellido para consultar tus reservas.",
                correlationId,
                400,
                "FILTER_REQUIRED");
        }

        var queryParams = new List<string> { "limit=30" };
        if (hasEmail)
            queryParams.Add($"email={Uri.EscapeDataString(email!.Trim())}");
        if (!string.IsNullOrWhiteSpace(pnr))
            queryParams.Add($"pnr={Uri.EscapeDataString(pnr.Trim().ToUpperInvariant())}");
        if (!string.IsNullOrWhiteSpace(lastName))
            queryParams.Add($"lastName={Uri.EscapeDataString(lastName.Trim())}");

        var url = $"{BaseUrl}/vuelos/bookings?" + string.Join("&", queryParams);
        using var req = CreateRequest(HttpMethod.Get, url, correlationId);
        var listResp = await SendAndDeserializeAsync<BookingListResponseDto>(req, correlationId, "Error al consultar tus reservas.");
        return listResp.Items;
    }

    public async Task<BookingDetailDto> GetBookingDetailAsync(string bookingId, string correlationId)
    {
        using var req = CreateRequest(HttpMethod.Get, $"{BaseUrl}/vuelos/bookings/{Uri.EscapeDataString(bookingId)}", correlationId);
        return await SendAndDeserializeAsync<BookingDetailDto>(req, correlationId, "No se encontró el detalle de la reserva.");
    }

    public async Task PerformCheckInAsync(string bookingId, string correlationId)
    {
        using var req = CreateJsonRequest(HttpMethod.Post, $"{BaseUrl}/vuelos/bookings/{Uri.EscapeDataString(bookingId)}/check-in", new { }, correlationId);
        await SendAsync(req, correlationId, "No se pudo completar el Check-in digital.");
    }

    public async Task<List<BoardingPassItemDto>> GetBoardingPassesAsync(string bookingId, string correlationId)
    {
        using var req = CreateRequest(HttpMethod.Get, $"{BaseUrl}/vuelos/bookings/{Uri.EscapeDataString(bookingId)}/boarding-passes", correlationId);
        var dto = await SendAndDeserializeAsync<BoardingPassListResponseDto>(req, correlationId, "Tarjetas de embarque aún no disponibles. Realiza el Check-in primero.");
        return dto.BoardingPasses;
    }

    public async Task ChangeSeatAsync(string bookingId, string passengerId, string segmentId, string newSeatNumber, string idempotencyKey, string correlationId)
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

        using var req = CreateJsonRequest(HttpMethod.Put, $"{BaseUrl}/vuelos/bookings/{Uri.EscapeDataString(bookingId)}/seats", payload, correlationId, idempotencyKey);
        await SendAsync(req, correlationId, "No se pudo actualizar el asiento.");
    }

    /// <summary>
    /// Paso 1 de cancelación en vuelos (Contrato v2): GET .../cancellation-quote
    /// </summary>
    public async Task<CancellationQuoteDto> GetCancellationQuoteAsync(string bookingId, string correlationId)
    {
        using var req = CreateRequest(HttpMethod.Get, $"{BaseUrl}/vuelos/bookings/{Uri.EscapeDataString(bookingId)}/cancellation-quote", correlationId);
        return await SendAndDeserializeAsync<CancellationQuoteDto>(req, correlationId, "No se pudo obtener la cotización de cancelación.");
    }

    /// <summary>
    /// Paso 2 de cancelación en vuelos (Contrato v2): POST .../cancel con quoteId real e Idempotency-Key fija.
    /// </summary>
    public async Task<CancelBookingResponseDto> CancelBookingAsync(string bookingId, string quoteId, string reason, string idempotencyKey, string correlationId)
    {
        if (string.IsNullOrWhiteSpace(quoteId))
            throw new ApiOperationException("Se requiere una cotización válida (quoteId) antes de cancelar.", correlationId, 400, "QUOTE_REQUIRED");

        var payload = new
        {
            quoteId,
            reason = string.IsNullOrWhiteSpace(reason) ? "Cancelado por el cliente desde App .NET MAUI" : reason
        };

        using var req = CreateJsonRequest(HttpMethod.Post, $"{BaseUrl}/vuelos/bookings/{Uri.EscapeDataString(bookingId)}/cancel", payload, correlationId, idempotencyKey);
        return await SendAndDeserializeAsync<CancelBookingResponseDto>(req, correlationId, "El servidor no confirmó la cancelación de la reserva.");
    }

    public async Task<FlightStatusDto> GetFlightStatusAsync(string flightNumber, string date, string correlationId)
    {
        var url = $"{BaseUrl}/vuelos/flights/{Uri.EscapeDataString(flightNumber.Trim().ToUpperInvariant())}/status?date={Uri.EscapeDataString(date)}";
        using var req = CreateRequest(HttpMethod.Get, url, correlationId);
        return await SendAndDeserializeAsync<FlightStatusDto>(req, correlationId, $"Estado de vuelo no disponible para {flightNumber}.");
    }

    public async Task<AuthUserResponseDto> LoginAsync(string email, string password, string correlationId)
    {
        var payload = new { email = email.Trim(), password };
        using var req = CreateJsonRequest(HttpMethod.Post, $"{BaseUrl}/auth/login", payload, correlationId);
        return await SendAndDeserializeAsync<AuthUserResponseDto>(req, correlationId, "Correo o contraseña incorrectos.");
    }

    public async Task<AuthUserResponseDto> RegisterClientAsync(string nombre, string apellido, string email, string password, string documento, string telefono, string correlationId)
    {
        var payload = new
        {
            nombre = nombre.Trim(),
            apellido = apellido.Trim(),
            email = email.Trim(),
            password,
            documento = documento.Trim(),
            telefono = telefono.Trim()
        };
        using var req = CreateJsonRequest(HttpMethod.Post, $"{BaseUrl}/auth/register", payload, correlationId);
        return await SendAndDeserializeAsync<AuthUserResponseDto>(req, correlationId, "No se pudo registrar tu cuenta.");
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, string url, string correlationId, string? idempotencyKey = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Add("X-Correlation-Id", correlationId);
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            req.Headers.Add("Idempotency-Key", idempotencyKey);
        }
        return req;
    }

    private static HttpRequestMessage CreateJsonRequest(HttpMethod method, string url, object payload, string correlationId, string? idempotencyKey = null)
    {
        var req = CreateRequest(method, url, correlationId, idempotencyKey);
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        return req;
    }

    private async Task<string> SendAsync(HttpRequestMessage req, string correlationId, string fallbackError)
    {
        try
        {
            using var resp = await _http.SendAsync(req);
            var raw = await resp.Content.ReadAsStringAsync();

            if (!resp.IsSuccessStatusCode)
            {
                var (msg, code, traceId) = ExtractErrorInfo(raw, fallbackError);
                throw new ApiOperationException(msg, traceId ?? correlationId, (int)resp.StatusCode, code);
            }

            return raw;
        }
        catch (ApiOperationException)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            throw new ApiOperationException(
                "Tiempo de espera agotado al conectar con el servidor. Puedes reintentar sin riesgo de doble cobro.",
                correlationId,
                408,
                "TIMEOUT");
        }
        catch (HttpRequestException)
        {
            throw new ApiOperationException(
                "Sin conexión con el servidor AEROCACHE. Verifica tu internet e intenta nuevamente.",
                correlationId,
                0,
                "NETWORK_ERROR");
        }
    }

    private async Task<T> SendAndDeserializeAsync<T>(HttpRequestMessage req, string correlationId, string fallbackError) where T : new()
    {
        var raw = await SendAsync(req, correlationId, fallbackError);
        if (string.IsNullOrWhiteSpace(raw))
            return new T();

        return JsonSerializer.Deserialize<T>(raw, _jsonOptions) ?? new T();
    }

    private static (string Message, string? Code, string? TraceId) ExtractErrorInfo(string rawJson, string fallback)
    {
        if (string.IsNullOrWhiteSpace(rawJson)) return (fallback, null, null);
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            string? detail = root.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
            string? title = root.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            string? message = root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
            string? code = root.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
            string? traceId = root.TryGetProperty("traceId", out var tr) && tr.ValueKind == JsonValueKind.String ? tr.GetString() : null;

            return (detail ?? message ?? title ?? fallback, code, traceId);
        }
        catch
        {
            return (fallback, null, null);
        }
    }
}
