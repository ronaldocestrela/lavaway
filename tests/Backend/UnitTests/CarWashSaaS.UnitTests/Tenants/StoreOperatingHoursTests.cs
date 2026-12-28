using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.Tenants.Application;
using CarWashSaaS.Tenants.Domain;
using CarWashSaaS.WhatsApp.Application;
using CarWashSaaS.WhatsApp.Domain;
using CarWashSaaS.YardOperations.Application;
using CarWashSaaS.YardOperations.Domain;

namespace CarWashSaaS.UnitTests.Tenants;

public sealed class StoreOperatingHoursTests
{
    private readonly Guid _tenantId = Guid.NewGuid();

    [Fact]
    public void OperatingHoursRules_GenerateSlotStartTimes_ShouldUse30MinStepAndExclusiveEnd()
    {
        var day = new OperatingDayDto(
            DayOfWeek.Monday,
            true,
            new TimeOnly(9, 0),
            new TimeOnly(12, 0),
            new TimeOnly(14, 0),
            new TimeOnly(15, 30));

        var slots = OperatingHoursRules.GenerateSlotStartTimes(day);

        var expected = new[]
        {
            new TimeOnly(9, 0),
            new TimeOnly(9, 30),
            new TimeOnly(10, 0),
            new TimeOnly(10, 30),
            new TimeOnly(11, 0),
            new TimeOnly(11, 30),
            new TimeOnly(14, 0),
            new TimeOnly(14, 30),
            new TimeOnly(15, 0)
        };

        Assert.Equal(expected, slots);
        Assert.Equal("09:00 - 12:00, 14:00 - 15:30", OperatingHoursRules.FormatDayPeriods(day));
    }

    [Theory]
    [InlineData(8, 59, false)]
    [InlineData(9, 0, true)]
    [InlineData(11, 59, true)]
    [InlineData(12, 0, false)]
    [InlineData(13, 30, false)]
    [InlineData(14, 0, true)]
    [InlineData(15, 29, true)]
    [InlineData(15, 30, false)]
    public void OperatingHoursRules_IsWithinOperatingHours_ShouldRespectExclusiveClosingTime(int hour, int minute, bool expected)
    {
        var day = new OperatingDayDto(
            DayOfWeek.Tuesday,
            true,
            new TimeOnly(9, 0),
            new TimeOnly(12, 0),
            new TimeOnly(14, 0),
            new TimeOnly(15, 30));

        Assert.Equal(expected, OperatingHoursRules.IsWithinOperatingHours(day, new TimeOnly(hour, minute)));
    }

    [Fact]
    public void StoreOperatingDay_Create_ShouldRejectOverlapAndIncompletePeriods()
    {
        var overlap = StoreOperatingDay.Create(
            _tenantId,
            DayOfWeek.Monday,
            true,
            new TimeOnly(9, 0),
            new TimeOnly(14, 0),
            new TimeOnly(13, 0),
            new TimeOnly(17, 0));

        Assert.False(overlap.IsSuccess);
        Assert.Equal("operating_hours.periods.overlap", overlap.Error!.Code);

        var incomplete = StoreOperatingDay.Create(
            _tenantId,
            DayOfWeek.Monday,
            true,
            new TimeOnly(9, 0),
            null,
            null,
            null);

        Assert.False(incomplete.IsSuccess);
        Assert.Equal("operating_hours.morning.incomplete", incomplete.Error!.Code);

        var openNoPeriods = StoreOperatingDay.Create(
            _tenantId,
            DayOfWeek.Monday,
            true,
            null,
            null,
            null,
            null);

        Assert.False(openNoPeriods.IsSuccess);
        Assert.Equal("operating_hours.periods.required", openNoPeriods.Error!.Code);
    }

    [Fact]
    public async Task StoreOperatingHoursApplicationService_WhenNotConfigured_ShouldReturnCommercialDefaults()
    {
        var repo = new InMemoryOperatingHoursRepository();
        var sut = new StoreOperatingHoursApplicationService(repo);

        var result = await sut.GetOperatingHoursAsync(_tenantId);

        Assert.True(result.IsSuccess);
        Assert.Equal(7, result.Value!.Days.Count);

        var monday = OperatingHoursRules.GetDay(result.Value, DayOfWeek.Monday);
        Assert.True(monday.IsOpen);
        Assert.Equal("08:00 - 12:00, 14:00 - 18:00", OperatingHoursRules.FormatDayPeriods(monday));

        var saturday = OperatingHoursRules.GetDay(result.Value, DayOfWeek.Saturday);
        Assert.True(saturday.IsOpen);
        Assert.Equal("08:00 - 12:00", OperatingHoursRules.FormatDayPeriods(saturday));

        var sunday = OperatingHoursRules.GetDay(result.Value, DayOfWeek.Sunday);
        Assert.False(sunday.IsOpen);
    }

    [Fact]
    public async Task BookingApplicationService_ShouldEnforceOperatingHoursForBotAndAllowOverrideForManual()
    {
        var bookingRepo = new TestBookingRepository();
        var serviceRepo = new TestServiceRepository();
        var capacityRepo = new TestCapacityRepository();
        var customerSearchRepo = new TestCustomerSearchRepository();
        var uow = new TestUnitOfWork();

        var customSchedule = BuildCustomSchedule();
        var hoursLookup = new FakeOperatingHoursLookup(customSchedule);

        var sut = new BookingApplicationService(
            bookingRepo,
            serviceRepo,
            capacityRepo,
            customerSearchRepo,
            uow,
            operatingHoursLookup: hoursLookup);

        var prices = new[] { ServicePrice.Create(_tenantId, VehicleSize.HatchSedan, 80m, 60).Value! };
        var service = Service.Create(_tenantId, "Lavagem Completa", "Lavagens", prices).Value!;
        serviceRepo.Services.Add(service);

        var nextMonday = GetNextDayOfWeek(DayOfWeek.Monday);
        var nextSunday = GetNextDayOfWeek(DayOfWeek.Sunday);

        // Slots on Monday follow 09:00-12:00, 14:00-15:30 in 30-min steps
        var mondaySlots = await sut.GetAvailableTimeSlotsAsync(_tenantId, nextMonday, service.Id, VehicleSizeConstants.HatchSedan);
        Assert.True(mondaySlots.IsSuccess);
        Assert.Equal(9, mondaySlots.Value!.Count);
        Assert.Equal(new TimeOnly(9, 0), mondaySlots.Value[0].StartTime);
        Assert.Equal(new TimeOnly(15, 0), mondaySlots.Value[^1].StartTime);

        // Sunday is closed -> 0 slots
        var sundaySlots = await sut.GetAvailableTimeSlotsAsync(_tenantId, nextSunday, service.Id, VehicleSizeConstants.HatchSedan);
        Assert.True(sundaySlots.IsSuccess);
        Assert.Empty(sundaySlots.Value!);

        // Bot rejected at lunch break (12:00) and closing time (15:30) and Sunday
        var botAtNoon = await sut.CreateBookingFromChatbotAsync(_tenantId, new CreateBookingFromChatbotRequest(
            "11999998888", "João", "ABC-1234", null, VehicleSizeConstants.HatchSedan, service.Id, nextMonday, new TimeOnly(12, 0)));
        Assert.False(botAtNoon.IsSuccess);
        Assert.Equal("booking.outside_operating_hours", botAtNoon.Error!.Code);

        var botAtClose = await sut.CreateBookingFromChatbotAsync(_tenantId, new CreateBookingFromChatbotRequest(
            "11999998888", "João", "ABC-1234", null, VehicleSizeConstants.HatchSedan, service.Id, nextMonday, new TimeOnly(15, 30)));
        Assert.False(botAtClose.IsSuccess);
        Assert.Equal("booking.outside_operating_hours", botAtClose.Error!.Code);

        var botOnSunday = await sut.CreateBookingFromChatbotAsync(_tenantId, new CreateBookingFromChatbotRequest(
            "11999998888", "João", "ABC-1234", null, VehicleSizeConstants.HatchSedan, service.Id, nextSunday, new TimeOnly(10, 0)));
        Assert.False(botOnSunday.IsSuccess);
        Assert.Equal("booking.outside_operating_hours", botOnSunday.Error!.Code);

        // Bot accepted at 15:00 even though 60-min service finishes at 16:00 (> 15:30)
        var botAt1500 = await sut.CreateBookingFromChatbotAsync(_tenantId, new CreateBookingFromChatbotRequest(
            "11999998888", "João", "ABC-1234", null, VehicleSizeConstants.HatchSedan, service.Id, nextMonday, new TimeOnly(15, 0)));
        Assert.True(botAt1500.IsSuccess);

        // Manual booking blocked without override, allowed with override
        var manualBlocked = await sut.CreateManualBookingAsync(_tenantId, new CreateManualBookingRequest(
            "Maria", "11988887777", "XYZ-9999", null, VehicleSizeConstants.HatchSedan, service.Id, nextMonday, new TimeOnly(13, 0), null, AllowOutsideOperatingHours: false));
        Assert.False(manualBlocked.IsSuccess);
        Assert.Equal("booking.outside_operating_hours", manualBlocked.Error!.Code);

        var manualOverride = await sut.CreateManualBookingAsync(_tenantId, new CreateManualBookingRequest(
            "Maria", "11988887777", "XYZ-9999", null, VehicleSizeConstants.HatchSedan, service.Id, nextMonday, new TimeOnly(13, 0), null, AllowOutsideOperatingHours: true));
        Assert.True(manualOverride.IsSuccess);

        // Reschedule blocked without override, allowed with override
        var rescheduleBlocked = await sut.RescheduleBookingAsync(_tenantId, manualOverride.Value!.BookingId, nextSunday, new TimeOnly(10, 0));
        Assert.False(rescheduleBlocked.IsSuccess);
        Assert.Equal("booking.outside_operating_hours", rescheduleBlocked.Error!.Code);

        var rescheduleOverride = await sut.RescheduleBookingAsync(_tenantId, manualOverride.Value!.BookingId, nextSunday, new TimeOnly(10, 0), allowOutsideOperatingHours: true);
        Assert.True(rescheduleOverride.IsSuccess);
    }

    [Fact]
    public async Task ChatbotConversationEngine_WhenCustomerEntersClosedDay_ShouldInformAndSuggestNextOpenDay()
    {
        var sessionRepo = new TestChatbotSessionRepository();
        var bookingLookup = new TestChatbotSchedulingLookup();
        var profileLookup = new TestStoreProfileLookup();
        var dispatcher = new TestWhatsAppDispatcher();
        var hoursLookup = new FakeOperatingHoursLookup(BuildCustomSchedule());

        var sut = new ChatbotConversationEngine(
            sessionRepo,
            bookingLookup,
            profileLookup,
            dispatcher,
            operatingHoursLookup: hoursLookup);

        var phone = "11999998888";
        await sut.ProcessIncomingMessageAsync(_tenantId, phone, "Carlos", "Oi");
        await sut.ProcessIncomingMessageAsync(_tenantId, phone, "Carlos", "1");
        await sut.ProcessIncomingMessageAsync(_tenantId, phone, "Carlos", "1");
        await sut.ProcessIncomingMessageAsync(_tenantId, phone, "Carlos", "1");

        // Now in SelectingDate step — check quick options skip Sunday
        var datePrompt = dispatcher.Messages[^1];
        Assert.DoesNotContain("Domingo", datePrompt);

        dispatcher.Messages.Clear();

        // Customer types next Sunday (closed)
        var nextSunday = GetNextDayOfWeek(DayOfWeek.Sunday);
        await sut.ProcessIncomingMessageAsync(_tenantId, phone, "Carlos", nextSunday.ToString("dd/MM"));

        Assert.Single(dispatcher.Messages);
        Assert.Contains("Não funcionamos em *Domingo", dispatcher.Messages[0]);
        Assert.Contains("Próximo dia disponível", dispatcher.Messages[0]);
        Assert.Contains("09:00 - 12:00, 14:00 - 15:30", dispatcher.Messages[0]);
    }

    private static OperatingHoursScheduleDto BuildCustomSchedule()
    {
        var days = OperatingHoursRules.WeekDisplayOrder.Select(d => d == DayOfWeek.Sunday
            ? new OperatingDayDto(d, false, null, null, null, null)
            : new OperatingDayDto(d, true, new TimeOnly(9, 0), new TimeOnly(12, 0), new TimeOnly(14, 0), new TimeOnly(15, 30))
        ).ToArray();
        return new OperatingHoursScheduleDto(days);
    }

    private static DateOnly GetNextDayOfWeek(DayOfWeek target)
    {
        var date = BrazilTime.Today.AddDays(1);
        while (date.DayOfWeek != target)
        {
            date = date.AddDays(1);
        }
        return date;
    }

    private sealed class InMemoryOperatingHoursRepository : IStoreOperatingHoursRepository
    {
        private readonly List<StoreOperatingDay> _days = [];
        public Task<IReadOnlyList<StoreOperatingDay>> GetByTenantIdAsync(Guid tenantId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<StoreOperatingDay>>(_days.Where(d => d.TenantId == tenantId).ToList());
        public Task ReplaceForTenantAsync(Guid tenantId, IReadOnlyList<StoreOperatingDay> days, CancellationToken ct = default)
        {
            _days.RemoveAll(d => d.TenantId == tenantId);
            _days.AddRange(days);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeOperatingHoursLookup(OperatingHoursScheduleDto schedule) : ITenantOperatingHoursLookup
    {
        public Task<Result<OperatingHoursScheduleDto>> GetOperatingHoursAsync(Guid tenantId, CancellationToken ct = default) =>
            Task.FromResult(Result<OperatingHoursScheduleDto>.Success(schedule));
    }

    private sealed class TestBookingRepository : IBookingRepository
    {
        public List<Booking> Bookings { get; } = [];
        public Task AddAsync(Booking booking, CancellationToken ct = default) { Bookings.Add(booking); return Task.CompletedTask; }
        public Task<Booking?> GetByIdAsync(Guid id, CancellationToken ct = default) => Task.FromResult(Bookings.FirstOrDefault(b => b.Id == id));
        public Task<Booking?> GetByProtocolAsync(string protocol, CancellationToken ct = default) => Task.FromResult(Bookings.FirstOrDefault(b => b.Protocol == protocol));
        public Task<IReadOnlyList<Booking>> GetByDateAsync(Guid tenantId, DateOnly date, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Booking>>(Bookings.Where(b => b.TenantId == tenantId && b.ScheduledDate == date).ToList());
        public Task<IReadOnlyList<Booking>> GetActiveBookingsByPhoneAsync(Guid tenantId, string phone, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Booking>>([]);
        public Task<int> CountActiveBookingsInSlotAsync(Guid tenantId, DateOnly date, TimeOnly startTime, TimeOnly endTime, CancellationToken ct = default) =>
            Task.FromResult(Bookings.Count(b => b.TenantId == tenantId && b.ScheduledDate == date && b.Status is BookingStatus.Scheduled or BookingStatus.Confirmed or BookingStatus.Arrived && b.ScheduledTime >= startTime && b.ScheduledTime < endTime));
        public Task<IReadOnlyList<Booking>> GetBookingsPending24hReminderAsync(Guid tenantId, DateTimeOffset nowUtc, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Booking>>([]);
        public Task<IReadOnlyList<Booking>> GetBookingsPending2hReminderAsync(Guid tenantId, DateTimeOffset nowUtc, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Booking>>([]);
        public Task<Booking?> GetUpcomingActiveBookingByPhoneAsync(Guid tenantId, string phone, CancellationToken ct = default) => Task.FromResult<Booking?>(null);
        public void Update(Booking booking) { }
    }

    private sealed class TestServiceRepository : IServiceRepository
    {
        public List<Service> Services { get; } = [];
        public Task<Service?> GetByIdAsync(Guid tenantId, Guid serviceId, CancellationToken ct = default) => Task.FromResult(Services.FirstOrDefault(s => s.TenantId == tenantId && s.Id == serviceId));
        public Task<IReadOnlyCollection<Service>> ListByTenantAsync(Guid tenantId, CancellationToken ct = default) => Task.FromResult<IReadOnlyCollection<Service>>(Services.Where(s => s.TenantId == tenantId).ToList());
        public Task<bool> ExistsWithNameAsync(Guid tenantId, string name, Guid? excludedServiceId = null, CancellationToken ct = default) => Task.FromResult(false);
        public Task AddAsync(Service service, CancellationToken ct = default) { Services.Add(service); return Task.CompletedTask; }
        public Task UpdateAsync(Service service, CancellationToken ct = default) => Task.CompletedTask;
        public Task RemoveAsync(Service service, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class TestCapacityRepository : IYardCapacityRepository
    {
        public Task<YardCapacity?> GetByTenantAsync(Guid tenantId, CancellationToken ct = default) => Task.FromResult<YardCapacity?>(null);
        public Task AddAsync(YardCapacity capacity, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdateAsync(YardCapacity capacity, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class TestCustomerSearchRepository : ICustomerVehicleSearchRepository
    {
        public Task<IReadOnlyCollection<CustomerVehicleMatchDto>> SearchAsync(Guid tenantId, string? plate, string? phone, int maxResults, CancellationToken ct = default) => Task.FromResult<IReadOnlyCollection<CustomerVehicleMatchDto>>([]);
        public Task<CustomerVehicleMatchDto?> GetByCustomerIdAsync(Guid tenantId, Guid customerId, CancellationToken ct = default) => Task.FromResult<CustomerVehicleMatchDto?>(null);
    }

    private sealed class TestUnitOfWork : IUnitOfWork
    {
        public Task<Result<int>> SaveChangesAsync(CancellationToken ct = default) => Task.FromResult(Result<int>.Success(1));
    }

    private sealed class TestChatbotSessionRepository : IChatbotSessionRepository
    {
        private readonly List<ChatbotConversationSession> _sessions = [];
        public Task<ChatbotConversationSession?> GetActiveByPhoneAsync(Guid tenantId, string phone, CancellationToken ct = default) =>
            Task.FromResult(_sessions.FirstOrDefault(s => s.TenantId == tenantId && s.CustomerPhone == phone && s.IsActive));
        public Task AddAsync(ChatbotConversationSession session, CancellationToken ct = default) { _sessions.Add(session); return Task.CompletedTask; }
        public Task UpdateAsync(ChatbotConversationSession session, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class TestStoreProfileLookup : ITenantStoreProfileLookup
    {
        public Task<Result<StoreProfileDto>> GetProfileAsync(Guid tenantId, CancellationToken ct = default) =>
            Task.FromResult(Result<StoreProfileDto>.Success(new StoreProfileDto(
                Guid.NewGuid(), tenantId, "Lava Aê Ltda", "Lava Aê", "12345678000195", "11999999999", "Rua A", "SP", "SP", "01001000", null, null, null)));
    }

    private sealed class TestWhatsAppDispatcher : IOutboundWhatsAppDispatcher
    {
        public List<string> Messages { get; } = [];
        public Task<Result<WhatsAppMessageDto>> DispatchTextMessageAsync(Guid tenantId, string recipientPhone, string text, string? idempotencyKey = null, CancellationToken ct = default)
        {
            Messages.Add(text);
            return Task.FromResult(Result<WhatsAppMessageDto>.Success(new WhatsAppMessageDto(
                Guid.NewGuid(), recipientPhone, text, WhatsAppMessageStatusConstants.Sent, null, 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null)));
        }

        public Task<Result<WhatsAppMessageDto>> DispatchMediaMessageAsync(Guid tenantId, string recipientPhone, string mediaBase64, string mimeType, string fileName, string mediaType, string caption, string? idempotencyKey = null, CancellationToken ct = default) =>
            throw new NotImplementedException();

        public Task<Result<IReadOnlyList<WhatsAppMessageDto>>> GetRecentMessagesAsync(Guid tenantId, int limit = 50, CancellationToken ct = default) =>
            Task.FromResult(Result<IReadOnlyList<WhatsAppMessageDto>>.Success(Array.Empty<WhatsAppMessageDto>()));
    }

    private sealed class TestChatbotSchedulingLookup : ISchedulingBookingLookup
    {
        public Task<Result<IReadOnlyList<ServiceDto>>> GetAvailableServicesCatalogAsync(Guid tenantId, CancellationToken ct = default) =>
            Task.FromResult(Result<IReadOnlyList<ServiceDto>>.Success(new[]
            {
                new ServiceDto(Guid.NewGuid(), "Lavagem Completa", "Lavagens", [new ServicePriceDto(VehicleSizeConstants.HatchSedan, 80m, 60)])
            }));

        public Task<Result<IReadOnlyList<AvailableTimeSlotDto>>> GetAvailableTimeSlotsAsync(Guid tenantId, DateOnly date, Guid serviceId, string vehicleSize, CancellationToken ct = default)
        {
            if (date.DayOfWeek == DayOfWeek.Sunday)
            {
                return Task.FromResult(Result<IReadOnlyList<AvailableTimeSlotDto>>.Success(Array.Empty<AvailableTimeSlotDto>()));
            }

            return Task.FromResult(Result<IReadOnlyList<AvailableTimeSlotDto>>.Success(new[]
            {
                new AvailableTimeSlotDto(new TimeOnly(9, 0), new TimeOnly(10, 0), 2, 2),
                new AvailableTimeSlotDto(new TimeOnly(9, 30), new TimeOnly(10, 30), 2, 2)
            }));
        }

        public Task<Result<BookingConfirmationDto>> CreateBookingFromChatbotAsync(Guid tenantId, CreateBookingFromChatbotRequest request, CancellationToken ct = default) =>
            Task.FromResult(Result<BookingConfirmationDto>.Success(new BookingConfirmationDto(Guid.NewGuid(), "BK-TEST", "Carlos", "Lavagem", request.ScheduledDate, request.ScheduledTime, 80m)));

        public Task<Result<IReadOnlyList<BookingSummaryDto>>> GetCustomerActiveBookingsAsync(Guid tenantId, string customerPhone, CancellationToken ct = default) =>
            Task.FromResult(Result<IReadOnlyList<BookingSummaryDto>>.Success(Array.Empty<BookingSummaryDto>()));

        public Task<Result<BookingSummaryDto>> ConfirmBookingAsync(Guid tenantId, Guid bookingId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<Result<BookingSummaryDto>> CancelBookingAsync(Guid tenantId, Guid bookingId, string? reason, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<Result<BookingSummaryDto>> RescheduleBookingAsync(Guid tenantId, Guid bookingId, DateOnly newDate, TimeOnly newTime, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<Result<BookingSummaryDto?>> GetUpcomingBookingForCustomerAsync(Guid tenantId, string customerPhone, CancellationToken ct = default) => Task.FromResult(Result<BookingSummaryDto?>.Success(null));
    }
}
