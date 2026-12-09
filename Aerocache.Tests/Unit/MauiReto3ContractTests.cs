using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Xunit;
using Aerocache.Business.DTOs;
using Aerocache.Business.Services;
using Aerocache.DataAccess.Context;
using Aerocache.DataAccess.Entities;
using Aerocache.DataManagement.Repositories;

namespace Aerocache.Tests.Unit
{
    /// <summary>
    /// Suite de pruebas automáticas del Reto 3 (App Móvil .NET MAUI):
    /// Verifica idempotencia única en reintentos de pago, cancelación en 2 pasos (quote -> cancel),
    /// mapa de asientos jerárquico (cabins -> rows -> seats), selección por fareBrand,
    /// pases de abordar multi-pasajero emparejados por passengerId y aislamiento de Mis Reservas.
    /// </summary>
    public class MauiReto3ContractTests : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly AerocacheDbContext _dbContext;
        private readonly UnitOfWork _uow;
        private readonly IMemoryCache _cache;
        private readonly FlightSearchService _searchService;
        private readonly HoldService _holdService;
        private readonly BookingService _bookingService;
        private readonly CheckInService _checkInService;
        private readonly PostSaleService _postSaleService;

        public MauiReto3ContractTests()
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();

            var options = new DbContextOptionsBuilder<AerocacheDbContext>()
                .UseSqlite(_connection)
                .Options;

            _dbContext = new AerocacheDbContext(options);
            _dbContext.Database.EnsureCreated();

            _uow = new UnitOfWork(_dbContext);
            _cache = new MemoryCache(new MemoryCacheOptions());

            _searchService = new FlightSearchService(_uow, _cache);
            _holdService = new HoldService(_uow);
            _bookingService = new BookingService(_uow);
            _checkInService = new CheckInService(_uow);
            _postSaleService = new PostSaleService(_uow);
        }

        public void Dispose()
        {
            _cache.Dispose();
            _uow.Dispose();
            _dbContext.Dispose();
            _connection.Close();
            _connection.Dispose();
        }

        private async Task SeedFlightWithSameCabinMultipleFareBrandsAsync()
        {
            var flightId = "AC1401-20261210";
            var flight = new Vuelo
            {
                Id = flightId,
                NumeroVuelo = "AC1401",
                OrigenIata = "UIO",
                DestinoIata = "GYE",
                SalidaProgramada = new DateTime(2026, 12, 10, 6, 30, 0, DateTimeKind.Utc),
                LlegadaProgramada = new DateTime(2026, 12, 10, 7, 20, 0, DateTimeKind.Utc),
                DuracionMinutos = 50,
                Estado = "SCHEDULED",
                TarifasCabina = new List<TarifaCabina>
                {
                    new() { Id = Guid.NewGuid().ToString(), VueloId = flightId, ClaseCabina = "ECONOMY", MarcaTarifa = "Light", TarifaBase = 49.00m, Impuestos = 7.35m, PrecioTotal = 56.35m, AsientosDisponibles = 40 },
                    new() { Id = Guid.NewGuid().ToString(), VueloId = flightId, ClaseCabina = "ECONOMY", MarcaTarifa = "Plus", TarifaBase = 74.00m, Impuestos = 11.10m, PrecioTotal = 85.10m, AsientosDisponibles = 30 },
                    new() { Id = Guid.NewGuid().ToString(), VueloId = flightId, ClaseCabina = "PREMIUM_ECONOMY", MarcaTarifa = "Top", TarifaBase = 104.00m, Impuestos = 15.60m, PrecioTotal = 119.60m, AsientosDisponibles = 12 }
                }
            };

            await _uow.Vuelos.AddAsync(flight);
            await _uow.CompleteAsync();
        }

        [Fact]
        public async Task Reto3_SingleIdempotencyKeyAcrossPaymentRetries_NeverDoubleCharges()
        {
            await SeedFlightWithSameCabinMultipleFareBrandsAsync();

            var (hold, _) = await _holdService.CreateHoldAsync(new HoldRequest
            {
                OfferId = "OFF-AC1401-20261210",
                ItinerarySelections = new List<ItinerarySelectionDto>
                {
                    new() { ItineraryId = "ITIN-AC1401-20261210", CabinClass = "ECONOMY", FareBrand = "Plus" }
                },
                AssignedSeats = new List<AssignedSeatDto>
                {
                    new() { SegmentId = "SEG-AC1401-20261210", SeatNumber = "10A" }
                }
            }, "hold-key-1", "corr-maui-retry");

            string singlePurchaseKey = $"buy-{hold.HoldId}";
            var bookReq = new BookingRequest
            {
                HoldId = hold.HoldId,
                Payment = new PaymentReference
                {
                    PaymentReferenceValue = "PAY-MAUI-001",
                    Amount = new MoneyAmount { Currency = "USD", Total = hold.LockedPrice.Total }
                },
                Passengers = new List<PassengerItem>
                {
                    new()
                    {
                        PassengerId = "PAX-1",
                        FirstName = "Diego",
                        LastName = "Cevallos",
                        DocumentType = "NATIONAL_ID",
                        DocumentNumber = "1751030295",
                        Nationality = "EC",
                        Contact = new ContactInfo { Email = "diego.cevallos@gmail.com", Phone = "+593991234567" },
                        AssignedSeats = new List<AssignedSeatDto>
                        {
                            new() { SegmentId = "SEG-AC1401-20261210", SeatNumber = "10A" }
                        }
                    }
                }
            };

            // Primer intento de pago -> crea reserva (201)
            var (firstBooking, isReplay1) = await _bookingService.CreateBookingAsync(bookReq, singlePurchaseKey);
            Assert.False(isReplay1);

            // Reintento por corte de red con EXACTAMENTE la misma Idempotency-Key -> replay (200), mismo BookingId y PNR
            var (retryBooking, isReplay2) = await _bookingService.CreateBookingAsync(bookReq, singlePurchaseKey);
            Assert.True(isReplay2);
            Assert.Equal(firstBooking.BookingId, retryBooking.BookingId);
            Assert.Equal(firstBooking.Pnr, retryBooking.Pnr);

            // Confirmar que solo existe 1 reserva en la base de datos (cero doble cobro)
            var allBookings = await _uow.Reservas.Query().ToListAsync();
            Assert.Equal(1, allBookings.Count);
        }

        [Fact]
        public async Task Reto3_FullMobileFlow_Search_SeatMap_MultiPassengerHold_Book_CheckIn_BoardingPass_TwoStepCancel()
        {
            await SeedFlightWithSameCabinMultipleFareBrandsAsync();

            // 1. Buscar y elegir explícitamente por fareBrand = "Plus" (aunque Light y Plus comparten ECONOMY)
            var search = await _searchService.SearchFlightsAsync(new SearchRequest
            {
                Itineraries = new List<ItinerarySearchItem>
                {
                    new() { Origin = "UIO", Destination = "GYE", DepartureDate = "2026-12-10" }
                },
                Passengers = new PassengerBreakdown { Adults = 2 }
            }, "maui-test");

            var offer = search.Offers.First();
            var itin = offer.Itineraries.First();
            var seg = itin.Segments.First();
            var plusFare = itin.PricingOptions.First(p => p.FareBrand.Equals("Plus", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("ECONOMY", plusFare.CabinClass);
            Assert.Equal("Plus", plusFare.FareBrand);

            // 2. Mapa de asientos en estructura cabins -> rows -> seats
            var seatMap = await _searchService.GetSeatMapAsync(offer.OfferId, seg.SegmentId);
            Assert.True(seatMap.Cabins.Count >= 2);
            var economyCabin = seatMap.Cabins.First(c => c.CabinClass == "ECONOMY");
            var seat12A = economyCabin.Rows.SelectMany(r => r.Seats).First(s => s.SeatNumber == "12A");
            var seat12B = economyCabin.Rows.SelectMany(r => r.Seats).First(s => s.SeatNumber == "12B");
            Assert.True(seat12A.IsAvailable);
            Assert.True(seat12B.IsAvailable);

            // 3. Hold inicial y reemplazo por Hold con assignedSeats (debe devolver holdId nuevo)
            var (hold1, _) = await _holdService.CreateHoldAsync(new HoldRequest
            {
                OfferId = offer.OfferId,
                ItinerarySelections = new List<ItinerarySelectionDto>
                {
                    new() { ItineraryId = itin.ItineraryId, CabinClass = plusFare.CabinClass, FareBrand = plusFare.FareBrand }
                },
                PassengersBreakdown = new PassengerBreakdown { Adults = 2 }
            }, "hold-initial", "corr-maui-e2e");

            var (hold2, _) = await _holdService.CreateHoldAsync(new HoldRequest
            {
                OfferId = offer.OfferId,
                ItinerarySelections = new List<ItinerarySelectionDto>
                {
                    new() { ItineraryId = itin.ItineraryId, CabinClass = plusFare.CabinClass, FareBrand = plusFare.FareBrand }
                },
                PassengersBreakdown = new PassengerBreakdown { Adults = 2 },
                AssignedSeats = new List<AssignedSeatDto>
                {
                    new() { SegmentId = seg.SegmentId, SeatNumber = "12A" },
                    new() { SegmentId = seg.SegmentId, SeatNumber = "12B" }
                }
            }, "hold-with-seats", "corr-maui-e2e");

            Assert.NotEqual(hold1.HoldId, hold2.HoldId);
            await _holdService.ReleaseHoldAsync(hold1.HoldId);

            // 4. Pagar usando el holdId NUEVO con assignedSeats por cada pasajero
            var (booking, _) = await _bookingService.CreateBookingAsync(new BookingRequest
            {
                HoldId = hold2.HoldId,
                Payment = new PaymentReference
                {
                    PaymentReferenceValue = "PAY-MAUI-MULTI",
                    Amount = new MoneyAmount { Currency = "USD", Total = hold2.LockedPrice.Total }
                },
                Passengers = new List<PassengerItem>
                {
                    new()
                    {
                        PassengerId = "PAX-1",
                        FirstName = "Diego",
                        LastName = "Cevallos",
                        DocumentType = "NATIONAL_ID",
                        DocumentNumber = "1751030295",
                        Nationality = "EC",
                        Contact = new ContactInfo { Email = "diego.cevallos@gmail.com", Phone = "+593991234567" },
                        AssignedSeats = new List<AssignedSeatDto> { new() { SegmentId = seg.SegmentId, SeatNumber = "12A" } }
                    },
                    new()
                    {
                        PassengerId = "PAX-2",
                        FirstName = "Daniel",
                        LastName = "Cevallos",
                        DocumentType = "NATIONAL_ID",
                        DocumentNumber = "1751030296",
                        Nationality = "EC",
                        Contact = new ContactInfo { Email = "diego.cevallos@gmail.com", Phone = "+593991234567" },
                        AssignedSeats = new List<AssignedSeatDto> { new() { SegmentId = seg.SegmentId, SeatNumber = "12B" } }
                    }
                }
            }, $"buy-{hold2.HoldId}");

            Assert.Equal("CONFIRMED", booking.Status);
            Assert.Equal(2, booking.Passengers.Count);

            // 5. Mis Reservas filtrado por usuario solo devuelve sus reservas
            var myList = await _bookingService.ListBookingsAsync(null, null, null, null, 20, null, "diego.cevallos@gmail.com");
            Assert.Equal(1, myList.Items.Count);
            Assert.Equal(booking.Pnr, myList.Items[0].Pnr);

            var otherUserList = await _bookingService.ListBookingsAsync(null, null, null, null, 20, null, "otro@correo.com");
            Assert.Equal(0, otherUserList.Items.Count);

            // 6. Check-in y Pases de Abordar emparejados por passengerId con campos seat y barcode
            var checkIn = await _checkInService.PerformCheckInAsync(booking.BookingId);
            Assert.Equal("COMPLETED", checkIn.Status);

            var passesResp = await _checkInService.GetBoardingPassesAsync(booking.BookingId);
            Assert.Equal(2, passesResp.BoardingPasses.Count);
            foreach (var pax in booking.Passengers)
            {
                var matchedPass = passesResp.BoardingPasses.FirstOrDefault(bp => bp.PassengerId == pax.PassengerId);
                Assert.NotNull(matchedPass);
                Assert.False(string.IsNullOrWhiteSpace(matchedPass!.Seat));
                Assert.False(string.IsNullOrWhiteSpace(matchedPass.Barcode));
                Assert.False(string.IsNullOrWhiteSpace(matchedPass.BoardingGroup));
            }

            // 7. Cancelación en 2 pasos: GET cancellation-quote -> POST cancel con quoteId -> verificar CANCELLED
            var quote = await _postSaleService.GetCancellationQuoteAsync(booking.BookingId);
            Assert.False(string.IsNullOrWhiteSpace(quote.QuoteId));

            var cancelResp = await _postSaleService.CancelBookingAsync(booking.BookingId, new CancelBookingRequest
            {
                QuoteId = quote.QuoteId,
                Reason = "Prueba Reto 3 MAUI"
            }, $"cancel-{booking.BookingId}-{quote.QuoteId}");

            Assert.Equal("CANCELLED", cancelResp.Status);

            var verifiedAfterCancel = await _bookingService.GetBookingDetailAsync(booking.BookingId);
            Assert.Equal("CANCELLED", verifiedAfterCancel.Status);
        }
    }
}
