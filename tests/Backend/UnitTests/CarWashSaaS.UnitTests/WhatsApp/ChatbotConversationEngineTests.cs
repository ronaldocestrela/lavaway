using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.WhatsApp.Application;
using CarWashSaaS.WhatsApp.Domain;
using CarWashSaaS.YardOperations.Domain;

namespace CarWashSaaS.UnitTests.WhatsApp;

public sealed class ChatbotConversationEngineTests
{
    private readonly InMemoryChatbotSessionRepository _sessionRepo = new();
    private readonly FakeSchedulingBookingLookup _schedulingLookup = new();
    private readonly FakeTenantStoreProfileLookup _storeProfileLookup = new();
    private readonly FakeOutboundWhatsAppDispatcher _dispatcher = new();
    private readonly FakeCustomerCommunicationPreferenceRepository _preferenceRepo = new();
    private readonly FakeAfterSalesLookup _afterSalesLookup = new();
    private readonly FakeLoyaltyLookup _loyaltyLookup = new();
    private readonly ChatbotConversationEngine _sut;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly string _customerPhone = "11999998888";

    public ChatbotConversationEngineTests()
    {
        _sut = new ChatbotConversationEngine(
            _sessionRepo,
            _schedulingLookup,
            _storeProfileLookup,
            _dispatcher,
            _preferenceRepo,
            _afterSalesLookup,
            loyaltyLookup: _loyaltyLookup);
    }

    [Fact]
    public async Task ProcessIncomingMessage_FirstMessage_ShouldSendMainMenu()
    {
        var result = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "Oi");

        Assert.True(result.IsSuccess);
        Assert.Single(_dispatcher.SentMessages);
        Assert.Contains("Como podemos te ajudar hoje?", _dispatcher.SentMessages[0].Text);
        Assert.Contains("1️⃣ - 📅 Agendar um serviço", _dispatcher.SentMessages[0].Text);
    }

    [Fact]
    public async Task ProcessIncomingMessage_Option2_ShouldSendCatalog()
    {
        // 1ª mensagem: saudar
        await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "Oi");
        _dispatcher.SentMessages.Clear();

        // 2ª mensagem: escolher opção 2 (Catálogo)
        var result = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "2");

        Assert.True(result.IsSuccess);
        Assert.Single(_dispatcher.SentMessages);
        Assert.Contains("Catálogo de Serviços Disponíveis", _dispatcher.SentMessages[0].Text);
        Assert.Contains("Lavagem Completa", _dispatcher.SentMessages[0].Text);
    }

    [Fact]
    public async Task ProcessIncomingMessage_FullBookingFlow_ShouldCreateBooking()
    {
        // 1: Menu
        await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "Oi");

        // 2: Escolhe 1 (Agendar)
        await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "1");

        // 3: Escolhe o primeiro serviço (1: Lavagem Completa)
        await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "1");

        // 4: Escolhe o porte do veículo (1: Hatch / Sedan)
        await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "1");

        // 5: Escolhe a data (1: Hoje)
        await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "1");

        // 6: Escolhe o primeiro horário vago (1: 10:00)
        await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "1");

        // 7: Digita a placa
        await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "ABC-1234");

        _dispatcher.SentMessages.Clear();

        // 8: Confirma o agendamento (1)
        var result = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "1");

        Assert.True(result.IsSuccess);
        Assert.Single(_dispatcher.SentMessages);
        Assert.Contains("Agendamento Confirmado com Sucesso", _dispatcher.SentMessages[0].Text);
        Assert.Contains("BK-2610-TEST", _dispatcher.SentMessages[0].Text);
        Assert.NotNull(_schedulingLookup.LastCreatedRequest);
        Assert.Equal("ABC1234", _schedulingLookup.LastCreatedRequest.VehiclePlate);
    }

    [Fact]
    public async Task ProcessIncomingMessage_WhenResetCommandTyped_ShouldResetAndSendMenu()
    {
        // Começa conversa
        await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "Oi");
        await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "1");

        _dispatcher.SentMessages.Clear();

        // Digita "menu"
        var result = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "menu");

        Assert.True(result.IsSuccess);
        Assert.Contains("Como podemos te ajudar hoje?", _dispatcher.SentMessages[0].Text);
    }

    [Fact]
    public async Task ProcessIncomingMessage_WhenCustomerConfirmsUpcomingBooking_ShouldConfirmAndSendSuccess()
    {
        var bookingId = Guid.NewGuid();
        _schedulingLookup.UpcomingBookingToReturn = new BookingSummaryDto(
            bookingId,
            _tenantId,
            "BK-CONF-7777",
            null,
            "João",
            _customerPhone,
            "BRA2E19",
            "Civic",
            VehicleSizeConstants.HatchSedan,
            Guid.NewGuid(),
            "Lavagem Completa",
            70m,
            DateOnly.FromDateTime(DateTime.Today.AddDays(1)),
            new TimeOnly(14, 0),
            60,
            BookingStatusConstants.Scheduled,
            BookingOriginConstants.WhatsAppBot,
            null,
            null,
            DateTimeOffset.UtcNow);

        _dispatcher.SentMessages.Clear();

        // Cliente responde "1" ou "confirmar"
        var result = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "confirmar");

        Assert.True(result.IsSuccess);
        Assert.True(_schedulingLookup.ConfirmBookingCalled);
        Assert.Single(_dispatcher.SentMessages);
        Assert.Contains("Presença Confirmada com Sucesso", _dispatcher.SentMessages[0].Text);
        Assert.Contains("BRA2E19", _dispatcher.SentMessages[0].Text);
    }

    [Fact]
    public async Task ProcessIncomingMessage_WhenCustomerCancelsUpcomingBooking_ShouldCancelAndSendSuccess()
    {
        var bookingId = Guid.NewGuid();
        _schedulingLookup.UpcomingBookingToReturn = new BookingSummaryDto(
            bookingId,
            _tenantId,
            "BK-CANC-8888",
            null,
            "João",
            _customerPhone,
            "XYZ-9999",
            "Corolla",
            VehicleSizeConstants.HatchSedan,
            Guid.NewGuid(),
            "Lavagem Completa",
            70m,
            DateOnly.FromDateTime(DateTime.Today.AddDays(1)),
            new TimeOnly(10, 0),
            60,
            BookingStatusConstants.Scheduled,
            BookingOriginConstants.WhatsAppBot,
            null,
            null,
            DateTimeOffset.UtcNow);

        _dispatcher.SentMessages.Clear();

        // Cliente responde "cancelar"
        var result = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "cancelar");

        Assert.True(result.IsSuccess);
        Assert.True(_schedulingLookup.CancelBookingCalled);
        Assert.Single(_dispatcher.SentMessages);
        Assert.Contains("Agendamento Cancelado com Sucesso", _dispatcher.SentMessages[0].Text);
    }

    [Fact]
    public async Task ProcessIncomingMessage_WhenCustomerReschedules_ShouldGuideAndReschedule()
    {
        var bookingId = Guid.NewGuid();
        _schedulingLookup.UpcomingBookingToReturn = new BookingSummaryDto(
            bookingId,
            _tenantId,
            "BK-RESCH-9999",
            null,
            "João",
            _customerPhone,
            "ABC-1234",
            "Onix",
            VehicleSizeConstants.HatchSedan,
            Guid.NewGuid(),
            "Lavagem Completa",
            70m,
            DateOnly.FromDateTime(DateTime.Today.AddDays(1)),
            new TimeOnly(10, 0),
            60,
            BookingStatusConstants.Scheduled,
            BookingOriginConstants.WhatsAppBot,
            null,
            null,
            DateTimeOffset.UtcNow);

        // 1: Cliente diz "remarcar"
        var r1 = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "remarcar");
        Assert.True(r1.IsSuccess);
        Assert.Contains("Remarcação de Agendamento", _dispatcher.SentMessages.Last().Text);

        // 2: Escolhe data (1: Hoje)
        var r2 = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "1");
        Assert.True(r2.IsSuccess);
        Assert.Contains("Horários disponíveis", _dispatcher.SentMessages.Last().Text);

        // 3: Escolhe horário (1: 10:00)
        var r3 = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "1");
        Assert.True(r3.IsSuccess);
        Assert.True(_schedulingLookup.RescheduleBookingCalled);
        Assert.Contains("Agendamento Remarcado com Sucesso", _dispatcher.SentMessages.Last().Text);
    }

    private sealed class InMemoryChatbotSessionRepository : IChatbotSessionRepository
    {
        private readonly List<ChatbotConversationSession> _sessions = [];

        public Task<ChatbotConversationSession?> GetActiveByPhoneAsync(Guid tenantId, string customerPhone, CancellationToken ct = default)
        {
            var normalized = new string(customerPhone.Where(char.IsDigit).ToArray());
            return Task.FromResult(_sessions.FirstOrDefault(s => s.TenantId == tenantId && s.CustomerPhone == normalized && s.IsActive));
        }

        public Task AddAsync(ChatbotConversationSession session, CancellationToken ct = default)
        {
            _sessions.Add(session);
            return Task.CompletedTask;
        }

        public Task UpdateAsync(ChatbotConversationSession session, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeSchedulingBookingLookup : ISchedulingBookingLookup
    {
        public CreateBookingFromChatbotRequest? LastCreatedRequest { get; private set; }

        public Task<Result<IReadOnlyList<ServiceDto>>> GetAvailableServicesCatalogAsync(Guid tenantId, CancellationToken ct = default)
        {
            var prices = new[]
            {
                new ServicePriceDto(VehicleSizeConstants.HatchSedan, 60m, 45),
                new ServicePriceDto(VehicleSizeConstants.Suv, 80m, 60)
            };
            var services = new[]
            {
                new ServiceDto(Guid.NewGuid(), "Lavagem Completa", "Lavagens", prices)
            };
            return Task.FromResult(Result<IReadOnlyList<ServiceDto>>.Success(services));
        }

        public Task<Result<IReadOnlyList<AvailableTimeSlotDto>>> GetAvailableTimeSlotsAsync(Guid tenantId, DateOnly date, Guid serviceId, string vehicleSize, CancellationToken ct = default)
        {
            var slots = new[]
            {
                new AvailableTimeSlotDto(new TimeOnly(10, 0), new TimeOnly(11, 0), 2, 2),
                new AvailableTimeSlotDto(new TimeOnly(14, 0), new TimeOnly(15, 0), 1, 2)
            };
            return Task.FromResult(Result<IReadOnlyList<AvailableTimeSlotDto>>.Success(slots));
        }

        public Task<Result<BookingConfirmationDto>> CreateBookingFromChatbotAsync(Guid tenantId, CreateBookingFromChatbotRequest request, CancellationToken ct = default)
        {
            LastCreatedRequest = request;
            var confirmation = new BookingConfirmationDto(
                Guid.NewGuid(),
                "BK-2610-TEST",
                request.CustomerName ?? "Cliente",
                "Lavagem Completa",
                request.ScheduledDate,
                request.ScheduledTime,
                60m);
            return Task.FromResult(Result<BookingConfirmationDto>.Success(confirmation));
        }

        public List<BookingSummaryDto> ActiveBookingsToReturn { get; } = [];

        public Task<Result<IReadOnlyList<BookingSummaryDto>>> GetCustomerActiveBookingsAsync(Guid tenantId, string customerPhone, CancellationToken ct = default)
        {
            if (ActiveBookingsToReturn.Count > 0)
            {
                return Task.FromResult<Result<IReadOnlyList<BookingSummaryDto>>>(Result<IReadOnlyList<BookingSummaryDto>>.Success(ActiveBookingsToReturn));
            }

            if (UpcomingBookingToReturn is not null)
            {
                return Task.FromResult<Result<IReadOnlyList<BookingSummaryDto>>>(Result<IReadOnlyList<BookingSummaryDto>>.Success([UpcomingBookingToReturn]));
            }

            return Task.FromResult<Result<IReadOnlyList<BookingSummaryDto>>>(Result<IReadOnlyList<BookingSummaryDto>>.Success([]));
        }

        public BookingSummaryDto? UpcomingBookingToReturn { get; set; }
        public bool ConfirmBookingCalled { get; private set; }
        public bool CancelBookingCalled { get; private set; }
        public Guid? LastCancelledBookingId { get; private set; }
        public bool RescheduleBookingCalled { get; private set; }

        public Task<Result<BookingSummaryDto>> ConfirmBookingAsync(Guid tenantId, Guid bookingId, CancellationToken ct = default)
        {
            ConfirmBookingCalled = true;
            var summary = UpcomingBookingToReturn ?? new BookingSummaryDto(
                bookingId,
                tenantId,
                "BK-CONF-1234",
                null,
                "Cliente Teste",
                "11999998888",
                "ABC1234",
                "Civic",
                VehicleSizeConstants.HatchSedan,
                Guid.NewGuid(),
                "Lavagem",
                60m,
                DateOnly.FromDateTime(DateTime.Today.AddDays(1)),
                new TimeOnly(10, 0),
                60,
                BookingStatusConstants.Confirmed,
                BookingOriginConstants.WhatsAppBot,
                null,
                null,
                DateTimeOffset.UtcNow,
                null,
                null,
                DateTimeOffset.UtcNow);

            return Task.FromResult(Result<BookingSummaryDto>.Success(summary));
        }

        public Task<Result<BookingSummaryDto>> CancelBookingAsync(Guid tenantId, Guid bookingId, string? reason, CancellationToken ct = default)
        {
            CancelBookingCalled = true;
            LastCancelledBookingId = bookingId;
            var matched = ActiveBookingsToReturn.FirstOrDefault(b => b.Id == bookingId) ?? UpcomingBookingToReturn;
            var summary = matched is not null
                ? matched with { Status = BookingStatusConstants.Cancelled, ConfirmedAtUtc = null }
                : new BookingSummaryDto(
                    bookingId,
                    tenantId,
                    "BK-CANC-1234",
                    null,
                    "Cliente Teste",
                    "11999998888",
                    "ABC1234",
                    "Civic",
                    VehicleSizeConstants.HatchSedan,
                    Guid.NewGuid(),
                    "Lavagem",
                    60m,
                    DateOnly.FromDateTime(DateTime.Today.AddDays(1)),
                    new TimeOnly(10, 0),
                    60,
                    BookingStatusConstants.Cancelled,
                    BookingOriginConstants.WhatsAppBot,
                    null,
                    reason,
                    DateTimeOffset.UtcNow);

            return Task.FromResult(Result<BookingSummaryDto>.Success(summary));
        }

        public Task<Result<BookingSummaryDto>> RescheduleBookingAsync(Guid tenantId, Guid bookingId, DateOnly newDate, TimeOnly newTime, CancellationToken ct = default)
        {
            RescheduleBookingCalled = true;
            var summary = UpcomingBookingToReturn ?? new BookingSummaryDto(
                bookingId,
                tenantId,
                "BK-RESCH-1234",
                null,
                "Cliente Teste",
                "11999998888",
                "ABC1234",
                "Civic",
                VehicleSizeConstants.HatchSedan,
                Guid.NewGuid(),
                "Lavagem",
                60m,
                newDate,
                newTime,
                60,
                BookingStatusConstants.Confirmed,
                BookingOriginConstants.WhatsAppBot,
                null,
                null,
                DateTimeOffset.UtcNow);

            return Task.FromResult(Result<BookingSummaryDto>.Success(summary));
        }

        public Task<Result<BookingSummaryDto?>> GetUpcomingBookingForCustomerAsync(Guid tenantId, string customerPhone, CancellationToken ct = default)
        {
            return Task.FromResult<Result<BookingSummaryDto?>>(Result<BookingSummaryDto?>.Success(UpcomingBookingToReturn));
        }
    }

    private sealed class FakeTenantStoreProfileLookup : ITenantStoreProfileLookup
    {
        public Task<Result<StoreProfileDto>> GetProfileAsync(Guid tenantId, CancellationToken ct = default)
        {
            var profile = new StoreProfileDto(
                Guid.NewGuid(),
                tenantId,
                "Razao Social",
                "Estética Lava Show",
                "12345678000199",
                "11988887777",
                "Rua das Flores, 100",
                "São Paulo",
                "SP",
                "01001-000",
                null,
                null,
                null);
            return Task.FromResult(Result<StoreProfileDto>.Success(profile));
        }
    }

    private sealed class FakeOutboundWhatsAppDispatcher : IOutboundWhatsAppDispatcher
    {
        public readonly List<(string Phone, string Text)> SentMessages = [];

        public Task<Result<WhatsAppMessageDto>> DispatchTextMessageAsync(Guid tenantId, string recipientPhone, string messageText, string? idempotencyKey = null, CancellationToken ct = default)
        {
            SentMessages.Add((recipientPhone, messageText));
            var dto = new WhatsAppMessageDto(Guid.NewGuid(), recipientPhone, messageText, WhatsAppMessageStatusConstants.Sent, null, 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null);
            return Task.FromResult(Result<WhatsAppMessageDto>.Success(dto));
        }

        public Task<Result<WhatsAppMessageDto>> DispatchMediaMessageAsync(Guid tenantId, string recipientPhone, string caption, string mediaType, string mediaUrlOrBase64, string mediaMimeType, string mediaFileName, string? idempotencyKey = null, CancellationToken ct = default)
        {
            return Task.FromResult(Result<WhatsAppMessageDto>.Failure(new Error("not_implemented", "Not used in test", ErrorType.Validation)));
        }

        public Task<Result<IReadOnlyList<WhatsAppMessageDto>>> GetRecentMessagesAsync(Guid tenantId, int count = 20, CancellationToken ct = default)
        {
            return Task.FromResult(Result<IReadOnlyList<WhatsAppMessageDto>>.Success([]));
        }
    }

    private sealed class FakeCustomerCommunicationPreferenceRepository : ICustomerCommunicationPreferenceRepository
    {
        public readonly Dictionary<string, CustomerCommunicationPreference> Preferences = new();

        public Task<CustomerCommunicationPreference?> GetByPhoneAsync(Guid tenantId, string normalizedPhone, CancellationToken ct = default)
        {
            Preferences.TryGetValue(normalizedPhone, out var pref);
            return Task.FromResult(pref);
        }

        public Task<IReadOnlyList<CustomerCommunicationPreference>> ListPreferencesAsync(Guid tenantId, CancellationToken ct = default)
        {
            return Task.FromResult<IReadOnlyList<CustomerCommunicationPreference>>(Preferences.Values.ToList());
        }

        public Task AddAsync(CustomerCommunicationPreference preference, CancellationToken ct = default)
        {
            Preferences[preference.NormalizedPhone] = preference;
            return Task.CompletedTask;
        }

        public Task SaveChangesAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeAfterSalesLookup : IAfterSalesLookup
    {
        public SatisfactionSurveyDto? PendingSurvey { get; set; }
        public Error? SubmitError { get; set; }
        public (int Rating, string? Comment)? LastSubmittedRating { get; private set; }

        public Task<Result<WorkOrderDto>> RegisterPickupAsync(Guid tenantId, Guid workOrderId, DateTimeOffset? pickedUpAtUtc = null, string? notes = null, CancellationToken ct = default)
        {
            return Task.FromResult(Result<WorkOrderDto>.Failure(new Error("not_impl", "Not implemented", ErrorType.Validation)));
        }

        public Task<Result> SubmitSurveyRatingAsync(Guid tenantId, string customerPhone, int rating, string? feedbackComment = null, CancellationToken ct = default)
        {
            if (SubmitError is not null)
            {
                return Task.FromResult(Result.Failure(SubmitError));
            }

            LastSubmittedRating = (rating, feedbackComment);
            return Task.FromResult(Result.Success());
        }

        public Task<Result<SatisfactionSurveyDto?>> GetPendingSurveyForCustomerAsync(Guid tenantId, string customerPhone, CancellationToken ct = default)
        {
            return Task.FromResult(Result<SatisfactionSurveyDto?>.Success(PendingSurvey));
        }
    }

    [Theory]
    [InlineData("PARAR")]
    [InlineData("sair")]
    [InlineData("STOP")]
    [InlineData("descadastrar")]
    [InlineData("não quero")]
    public async Task ProcessIncomingMessage_When_OptOut_Keyword_Received_Should_Register_OptOut_And_Send_Confirmation(string keyword)
    {
        var result = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", keyword);

        Assert.True(result.IsSuccess);
        var normalized = OutboundWhatsAppMessage.CleanPhoneNumber(_customerPhone);
        Assert.True(_preferenceRepo.Preferences.TryGetValue(normalized, out var pref));
        Assert.False(pref.IsOptedIn);
        Assert.NotNull(pref.OptedOutAtUtc);

        Assert.Single(_dispatcher.SentMessages);
        Assert.Contains("descadastrado", _dispatcher.SentMessages[0].Text);
        Assert.Contains("QUERO", _dispatcher.SentMessages[0].Text);
    }

    [Fact]
    public async Task ProcessIncomingMessage_When_OptIn_Keyword_Received_Should_Register_OptIn_And_Send_Confirmation()
    {
        // Pré-cadastra como opted out
        var normalized = OutboundWhatsAppMessage.CleanPhoneNumber(_customerPhone);
        var initialPref = CustomerCommunicationPreference.Create(_tenantId, normalized, isOptedIn: false).Value!;
        await _preferenceRepo.AddAsync(initialPref);

        var result = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "QUERO");

        Assert.True(result.IsSuccess);
        Assert.True(initialPref.IsOptedIn);
        Assert.Null(initialPref.OptedOutAtUtc);

        Assert.Single(_dispatcher.SentMessages);
        Assert.Contains("reativadas com sucesso", _dispatcher.SentMessages[0].Text);
    }

    [Theory]
    [InlineData("5", 5)]
    [InlineData("5️⃣", 5)]
    [InlineData("5 - Excelente, adorei!", 5)]
    [InlineData("Nota 5", 5)]
    [InlineData("⭐⭐⭐⭐⭐", 5)]
    [InlineData("Excelente", 5)]
    [InlineData("4", 4)]
    [InlineData("4! Muito bom", 4)]
    [InlineData("Muito bom", 4)]
    public async Task ProcessIncomingMessage_When_Survey_Pending_And_High_Rating_Received_Should_Submit_And_Thank(string input, int expectedRating)
    {
        _afterSalesLookup.PendingSurvey = new SatisfactionSurveyDto(
            Guid.NewGuid(), Guid.NewGuid(), "João", _customerPhone, "ABC1D23", "Corolla", DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddMinutes(-30), null, null, null, "Pendente");

        var result = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", input);

        Assert.True(result.IsSuccess);
        Assert.NotNull(_afterSalesLookup.LastSubmittedRating);
        Assert.Equal(expectedRating, _afterSalesLookup.LastSubmittedRating.Value.Rating);

        Assert.Single(_dispatcher.SentMessages);
        Assert.Contains("Muito obrigado pela sua avaliação", _dispatcher.SentMessages[0].Text);
        Assert.Contains("estrelas", _dispatcher.SentMessages[0].Text);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("1️⃣", 1)]
    [InlineData("Muito insatisfeito", 1)]
    [InlineData("2", 2)]
    [InlineData("Insatisfeito", 2)]
    [InlineData("3", 3)]
    [InlineData("Nota 3, regular", 3)]
    public async Task ProcessIncomingMessage_When_Survey_Pending_And_Low_Rating_Received_Should_Submit_And_Empathize(string input, int expectedRating)
    {
        _afterSalesLookup.PendingSurvey = new SatisfactionSurveyDto(
            Guid.NewGuid(), Guid.NewGuid(), "João", _customerPhone, "ABC1D23", "Corolla", DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddMinutes(-30), null, null, null, "Pendente");

        var result = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", input);

        Assert.True(result.IsSuccess);
        Assert.NotNull(_afterSalesLookup.LastSubmittedRating);
        Assert.Equal(expectedRating, _afterSalesLookup.LastSubmittedRating.Value.Rating);

        Assert.Single(_dispatcher.SentMessages);
        Assert.Contains("retorno sincero", _dispatcher.SentMessages[0].Text);
        Assert.Contains("Lamentamos que sua experiência não tenha sido impecável", _dispatcher.SentMessages[0].Text);
    }

    [Fact]
    public async Task ProcessIncomingMessage_When_Survey_Pending_And_Date_Received_Should_Not_Treat_As_Rating()
    {
        _afterSalesLookup.PendingSurvey = new SatisfactionSurveyDto(
            Guid.NewGuid(), Guid.NewGuid(), "João", _customerPhone, "ABC1D23", "Corolla", DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddMinutes(-30), null, null, null, "Pendente");

        var result = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "5/10");

        Assert.True(result.IsSuccess);
        Assert.Null(_afterSalesLookup.LastSubmittedRating);
    }

    [Fact]
    public async Task ProcessIncomingMessage_When_Survey_Submit_Fails_Should_Return_Failure_And_Not_Send_ThankYou()
    {
        _afterSalesLookup.PendingSurvey = new SatisfactionSurveyDto(
            Guid.NewGuid(), Guid.NewGuid(), "João", _customerPhone, "ABC1D23", "Corolla", DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddMinutes(-30), null, null, null, "Pendente");
        _afterSalesLookup.SubmitError = new Error("after_sales.save_failed", "Erro ao salvar", ErrorType.Conflict);

        var result = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "5");

        Assert.False(result.IsSuccess);
        Assert.Equal("after_sales.save_failed", result.Error?.Code);
        Assert.Empty(_dispatcher.SentMessages);
    }

    [Theory]
    [InlineData("FIDELIDADE")]
    [InlineData("pontos")]
    [InlineData("selos")]
    [InlineData("meus pontos")]
    [InlineData("quantos selos eu tenho?")]
    public async Task ProcessIncomingMessage_When_Loyalty_Keyword_Received_Should_Return_Progress(string keyword)
    {
        _loyaltyLookup.Summary = new CustomerLoyaltySummaryDto(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Carlos Eduardo",
            _customerPhone,
            Balance: 9,
            TargetStamps: 10,
            RemainingStamps: 1,
            RewardTitle: "Lavagem Completa Grátis",
            IsReadyForRedemption: false,
            IsNearRedemption: true,
            LastAccrualAtUtc: DateTimeOffset.UtcNow);

        var result = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", keyword);

        Assert.True(result.IsSuccess);
        Assert.Single(_dispatcher.SentMessages);
        var reply = _dispatcher.SentMessages[0].Text;
        Assert.Contains("Cartão Fidelidade", reply);
        Assert.Contains("9/10 selos", reply);
        Assert.Contains("Falta apenas 1 serviço", reply);
        Assert.Contains("Lavagem Completa Grátis", reply);
    }

    [Fact]
    public async Task ProcessIncomingMessage_When_Loyalty_Target_Reached_Should_Inform_Reward_Ready()
    {
        _loyaltyLookup.Summary = new CustomerLoyaltySummaryDto(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Carlos Eduardo",
            _customerPhone,
            Balance: 10,
            TargetStamps: 10,
            RemainingStamps: 0,
            RewardTitle: "Lavagem Completa Grátis",
            IsReadyForRedemption: true,
            IsNearRedemption: false,
            LastAccrualAtUtc: DateTimeOffset.UtcNow);

        var result = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "fidelidade");

        Assert.True(result.IsSuccess);
        Assert.Single(_dispatcher.SentMessages);
        var reply = _dispatcher.SentMessages[0].Text;
        Assert.Contains("Parabéns!", reply);
        Assert.Contains("Recompensa Disponível", reply);
        Assert.Contains("10/10 selos", reply);
    }

    [Fact]
    public async Task ProcessIncomingMessage_When_Loyalty_Feature_Not_Allowed_Should_Send_Polite_Disclaimer()
    {
        _loyaltyLookup.ErrorToReturn = new Error("tenant.plan.loyalty_not_allowed", "Feature loyalty is not included in current plan", ErrorType.Unauthorized);

        var result = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "fidelidade");

        Assert.True(result.IsSuccess);
        Assert.Single(_dispatcher.SentMessages);
        var reply = _dispatcher.SentMessages[0].Text;
        Assert.Contains("não possui um programa de fidelidade ou selos ativo", reply);
    }

    [Fact]
    public async Task ProcessIncomingMessage_WhenCustomerNotRegistered_WithPushName_ShouldAskForNameConfirmation()
    {
        var customerLookup = new FakeCustomerLookup();
        var sut = CreateSutWithCustomerLookup(customerLookup);

        // Msg 1: Oi -> Menu
        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "Oi");
        _dispatcher.SentMessages.Clear();

        // Msg 2: 1 (Agendar) -> Detecta PushName e pergunta se confirma
        var result = await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "1");

        Assert.True(result.IsSuccess);
        Assert.Single(_dispatcher.SentMessages);
        var reply = _dispatcher.SentMessages[0].Text;
        Assert.Contains("Notamos que seu nome no WhatsApp é *João*", reply);
        Assert.Contains("1️⃣ - Sim, está correto", reply);
        Assert.Contains("2️⃣ - Não, quero informar outro nome", reply);
    }

    [Fact]
    public async Task ProcessIncomingMessage_WhenCustomerConfirmsPushName_ShouldRegisterAndShowCatalog()
    {
        var customerLookup = new FakeCustomerLookup();
        var sut = CreateSutWithCustomerLookup(customerLookup);

        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "Oi");
        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "1");
        _dispatcher.SentMessages.Clear();

        // Confirma nome com 1
        var result = await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "1");

        Assert.True(result.IsSuccess);
        Assert.Equal(2, _dispatcher.SentMessages.Count);
        Assert.Contains("Cadastro realizado com sucesso, *João*", _dispatcher.SentMessages[0].Text);
        Assert.Contains("Escolha o serviço para agendamento", _dispatcher.SentMessages[1].Text);
        Assert.Single(customerLookup.Customers);
        Assert.Equal("João", customerLookup.Customers[0].CustomerName);
    }

    [Fact]
    public async Task ProcessIncomingMessage_WhenCustomerRejectsPushName_ShouldAskFullNameAndRegister()
    {
        var customerLookup = new FakeCustomerLookup();
        var sut = CreateSutWithCustomerLookup(customerLookup);

        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "Oi");
        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "1");
        _dispatcher.SentMessages.Clear();

        // Rejeita nome com 2
        var rejResult = await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "2");
        Assert.True(rejResult.IsSuccess);
        Assert.Single(_dispatcher.SentMessages);
        Assert.Contains("Por favor, digite seu *nome completo*", _dispatcher.SentMessages[0].Text);

        _dispatcher.SentMessages.Clear();

        // Envia nome completo
        var regResult = await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "João", "João da Silva");
        Assert.True(regResult.IsSuccess);
        Assert.Equal(2, _dispatcher.SentMessages.Count);
        Assert.Contains("Prazer em te conhecer, *João da Silva*", _dispatcher.SentMessages[0].Text);
        Assert.Contains("Escolha o serviço para agendamento", _dispatcher.SentMessages[1].Text);
        Assert.Single(customerLookup.Customers);
        Assert.Equal("João da Silva", customerLookup.Customers[0].CustomerName);
    }

    [Fact]
    public async Task ProcessIncomingMessage_WhenCustomerNotRegistered_WithoutPushName_ShouldAskFullNameDirectly()
    {
        var customerLookup = new FakeCustomerLookup();
        var sut = CreateSutWithCustomerLookup(customerLookup);

        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, null, "Oi");
        _dispatcher.SentMessages.Clear();

        var result = await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, null, "1");
        Assert.True(result.IsSuccess);
        Assert.Single(_dispatcher.SentMessages);
        Assert.Contains("por favor informe seu *nome completo*", _dispatcher.SentMessages[0].Text);
    }

    [Fact]
    public async Task ProcessIncomingMessage_WhenCustomerAlreadyRegistered_ShouldGreetByNameAndShowCatalog()
    {
        var customerLookup = new FakeCustomerLookup();
        customerLookup.Customers.Add(new CustomerVehicleMatchDto(Guid.NewGuid(), "Carlos Andrade", _customerPhone, []));
        var sut = CreateSutWithCustomerLookup(customerLookup);

        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "Oi");
        _dispatcher.SentMessages.Clear();

        var result = await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "1");
        Assert.True(result.IsSuccess);
        Assert.Equal(2, _dispatcher.SentMessages.Count);
        Assert.Contains("Que bom ter você de volta, *Carlos Andrade*", _dispatcher.SentMessages[0].Text);
        Assert.Contains("Escolha o serviço para agendamento", _dispatcher.SentMessages[1].Text);
    }

    [Fact]
    public async Task ProcessIncomingMessage_WhenCustomerHasSavedVehicles_ShouldOfferVehiclesListImmediatelyAfterServiceSelection()
    {
        var customerLookup = new FakeCustomerLookup();
        var vehicles = new List<VehicleSummaryDto>
        {
            new(Guid.NewGuid(), "ABC1D23", "HatchSedan"),
            new(Guid.NewGuid(), "XYZ9876", "Suv")
        };
        customerLookup.Customers.Add(new CustomerVehicleMatchDto(Guid.NewGuid(), "Carlos Andrade", _customerPhone, vehicles));
        var sut = CreateSutWithCustomerLookup(customerLookup);

        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "Oi");
        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "1"); // Agendar
        _dispatcher.SentMessages.Clear();

        // Escolhe Serviço (1) -> Sistema deve listar imediatamente os veículos salvos sem perguntar o porte antes
        var result = await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "1");

        Assert.True(result.IsSuccess);
        Assert.Single(_dispatcher.SentMessages);
        var reply = _dispatcher.SentMessages[0].Text;
        Assert.Contains("Você selecionou: *Lavagem Completa*", reply);
        Assert.Contains("Encontramos o(s) seguinte(s) veículo(s) no seu cadastro", reply);
        Assert.Contains("1 - *ABC1D23*", reply);
        Assert.Contains("2 - *XYZ9876*", reply);
        Assert.Contains("3 - *Outro veículo*", reply);
    }

    [Fact]
    public async Task ProcessIncomingMessage_WhenCustomerSelectsSavedVehicle_ShouldUseVehicleSizeAndProceedThroughDateAndTimeToConfirmation()
    {
        var customerLookup = new FakeCustomerLookup();
        var vehicles = new List<VehicleSummaryDto>
        {
            new(Guid.NewGuid(), "ABC1D23", "HatchSedan"),
            new(Guid.NewGuid(), "XYZ9876", "Suv")
        };
        customerLookup.Customers.Add(new CustomerVehicleMatchDto(Guid.NewGuid(), "Carlos Andrade", _customerPhone, vehicles));
        var sut = CreateSutWithCustomerLookup(customerLookup);

        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "Oi");
        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "1"); // Agendar
        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "1"); // Serviço -> Lista veículos
        _dispatcher.SentMessages.Clear();

        // Escolhe veículo 2 (XYZ9876 - Suv, R$ 80,00) -> Deve pular pergunta de porte e pedir a Data
        var selectVehicleResult = await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "2");
        Assert.True(selectVehicleResult.IsSuccess);
        Assert.Single(_dispatcher.SentMessages);
        Assert.Contains($"Veículo: *XYZ9876* (SUV - Valor: *R$ {80m:N2}*)", _dispatcher.SentMessages[0].Text);
        Assert.Contains("Para qual data deseja agendar?", _dispatcher.SentMessages[0].Text);

        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "1"); // Data
        _dispatcher.SentMessages.Clear();

        // Escolhe Horário (1) -> Como placa já foi definida pelo veículo salvo, vai direto para confirmação
        var result = await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "1");

        Assert.True(result.IsSuccess);
        Assert.Single(_dispatcher.SentMessages);
        var reply = _dispatcher.SentMessages[0].Text;
        Assert.Contains("confira os dados do seu agendamento", reply);
        Assert.Contains("XYZ9876", reply);
    }

    [Fact]
    public async Task ProcessIncomingMessage_WhenCustomerSelectsOtherVehicle_ShouldAskForNewPlateAndThenVehicleSize()
    {
        var customerLookup = new FakeCustomerLookup();
        var vehicles = new List<VehicleSummaryDto>
        {
            new(Guid.NewGuid(), "ABC1D23", "HatchSedan")
        };
        customerLookup.Customers.Add(new CustomerVehicleMatchDto(Guid.NewGuid(), "Carlos Andrade", _customerPhone, vehicles));
        var sut = CreateSutWithCustomerLookup(customerLookup);

        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "Oi");
        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "1"); // Agendar
        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "1"); // Serviço -> Lista veículos
        _dispatcher.SentMessages.Clear();

        // Opção 2 = Outro veículo -> Pede a placa do novo veículo
        var result = await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "2");

        Assert.True(result.IsSuccess);
        Assert.Single(_dispatcher.SentMessages);
        Assert.Contains("Digite a *placa do veículo*", _dispatcher.SentMessages[0].Text);

        _dispatcher.SentMessages.Clear();

        // Informa a placa do novo veículo -> Pede o porte do novo veículo
        var plateResult = await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "NEW-9999");
        Assert.True(plateResult.IsSuccess);
        Assert.Single(_dispatcher.SentMessages);
        Assert.Contains("Placa *NEW9999* informada!", _dispatcher.SentMessages[0].Text);
        Assert.Contains("Qual é o porte do seu veículo?", _dispatcher.SentMessages[0].Text);

        // Escolhe porte (2 = SUV), Data (1), Horário (1) -> Vai direto para confirmação com NEW9999
        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "2"); // Porte SUV
        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "1"); // Data
        _dispatcher.SentMessages.Clear();

        var slotResult = await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "1"); // Horário
        Assert.True(slotResult.IsSuccess);
        Assert.Single(_dispatcher.SentMessages);
        Assert.Contains("confira os dados do seu agendamento", _dispatcher.SentMessages[0].Text);
        Assert.Contains("NEW9999", _dispatcher.SentMessages[0].Text);
    }

    [Fact]
    public async Task ProcessIncomingMessage_WhenCustomerRegisteredWith8Digits_AndWhatsAppSends9Digits_ShouldRecognizeCustomerAndNotAskToRegister()
    {
        var customerLookup = new FakeCustomerLookup();
        var existingCustomerId = Guid.NewGuid();
        // Cliente cadastrado no banco com 8 dígitos ("1188887777")
        customerLookup.Customers.Add(new CustomerVehicleMatchDto(existingCustomerId, "Renato Carioca", "1188887777", []));
        var sut = CreateSutWithCustomerLookup(customerLookup);

        // WhatsApp envia com 55 e 9 dígitos ("5511988887777")
        var whatsappPhone = "5511988887777";
        await sut.ProcessIncomingMessageAsync(_tenantId, whatsappPhone, "Renato", "Oi");
        _dispatcher.SentMessages.Clear();

        // 1: Agendar serviço
        var bookResult = await sut.ProcessIncomingMessageAsync(_tenantId, whatsappPhone, "Renato", "1");
        Assert.True(bookResult.IsSuccess);
        Assert.Equal(2, _dispatcher.SentMessages.Count);
        // Não deve pedir confirmação/cadastro de nome, mas sim dar boas-vindas reconhecendo o cliente
        Assert.Contains("Que bom ter você de volta, *Renato Carioca*", _dispatcher.SentMessages[0].Text);
        Assert.Contains("Escolha o serviço para agendamento", _dispatcher.SentMessages[1].Text);
        Assert.Single(customerLookup.Customers); // Nenhum cliente novo criado

        // Segue o fluxo de agendamento até a confirmação
        await sut.ProcessIncomingMessageAsync(_tenantId, whatsappPhone, "Renato", "1"); // Serviço
        await sut.ProcessIncomingMessageAsync(_tenantId, whatsappPhone, "Renato", "1"); // Porte
        await sut.ProcessIncomingMessageAsync(_tenantId, whatsappPhone, "Renato", "1"); // Data
        await sut.ProcessIncomingMessageAsync(_tenantId, whatsappPhone, "Renato", "1"); // Horário
        await sut.ProcessIncomingMessageAsync(_tenantId, whatsappPhone, "Renato", "ABC-1234"); // Placa
        var confirmResult = await sut.ProcessIncomingMessageAsync(_tenantId, whatsappPhone, "Renato", "1"); // Confirma

        Assert.True(confirmResult.IsSuccess);
        Assert.NotNull(_schedulingLookup.LastCreatedRequest);
        Assert.Equal(existingCustomerId, _schedulingLookup.LastCreatedRequest.CustomerId);
    }

    [Fact]
    public async Task ProcessIncomingMessage_WhenCustomerBrowsesCatalogOption2_AndCustomerAlreadyRegistered_ShouldRecognizeCustomerAndLinkBooking()
    {
        var customerLookup = new FakeCustomerLookup();
        var existingCustomerId = Guid.NewGuid();
        customerLookup.Customers.Add(new CustomerVehicleMatchDto(existingCustomerId, "Marina Lima", _customerPhone, []));
        var sut = CreateSutWithCustomerLookup(customerLookup);

        // 1: Menu
        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Marina", "Oi");

        // 2: Ver catálogo
        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Marina", "2");

        // 3: Escolhe serviço 1
        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Marina", "1");

        // 4: Escolhe porte
        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Marina", "1");

        // 5: Escolhe data
        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Marina", "1");

        // 6: Escolhe horário
        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Marina", "1");

        // 7: Placa
        await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Marina", "BRA2E19");

        // 8: Confirma
        var result = await sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Marina", "1");

        Assert.True(result.IsSuccess);
        Assert.NotNull(_schedulingLookup.LastCreatedRequest);
        Assert.Equal(existingCustomerId, _schedulingLookup.LastCreatedRequest.CustomerId);
    }

    [Fact]
    public async Task ProcessIncomingMessage_WhenCustomerHasMultipleActiveBookings_ShouldAskWhichBookingToManageAndCancelSelected()
    {
        var booking1 = new BookingSummaryDto(
            Guid.NewGuid(),
            _tenantId,
            "BK-HOJE-1111",
            null,
            "Carlos",
            _customerPhone,
            "ABC1D23",
            "Civic",
            VehicleSizeConstants.HatchSedan,
            Guid.NewGuid(),
            "Lavagem Completa",
            60m,
            DateOnly.FromDateTime(DateTime.Today),
            new TimeOnly(10, 0),
            60,
            BookingStatusConstants.Confirmed,
            BookingOriginConstants.WhatsAppBot,
            null,
            null,
            DateTimeOffset.UtcNow);

        var booking2 = new BookingSummaryDto(
            Guid.NewGuid(),
            _tenantId,
            "BK-AMANHA-2222",
            null,
            "Carlos",
            _customerPhone,
            "XYZ9876",
            "Compass",
            VehicleSizeConstants.Suv,
            Guid.NewGuid(),
            "Polimento",
            150m,
            DateOnly.FromDateTime(DateTime.Today.AddDays(1)),
            new TimeOnly(14, 0),
            90,
            BookingStatusConstants.Confirmed,
            BookingOriginConstants.WhatsAppBot,
            null,
            null,
            DateTimeOffset.UtcNow);

        _schedulingLookup.ActiveBookingsToReturn.Add(booking1);
        _schedulingLookup.ActiveBookingsToReturn.Add(booking2);

        // 1: Menu
        await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "Oi");
        _dispatcher.SentMessages.Clear();

        // 2: Escolhe 3 (Meus agendamentos) -> Deve listar numerado e pedir escolha de 1 a 2
        var listResult = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "3");
        Assert.True(listResult.IsSuccess);
        Assert.Single(_dispatcher.SentMessages);
        Assert.Contains("1 - *BK-HOJE-1111*", _dispatcher.SentMessages[0].Text);
        Assert.Contains("2 - *BK-AMANHA-2222*", _dispatcher.SentMessages[0].Text);
        Assert.Contains("Qual agendamento você deseja gerenciar?", _dispatcher.SentMessages[0].Text);

        _dispatcher.SentMessages.Clear();

        // 3: Escolhe o agendamento 2 (BK-AMANHA-2222)
        var selectResult = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "2");
        Assert.True(selectResult.IsSuccess);
        Assert.Single(_dispatcher.SentMessages);
        Assert.Contains("Agendamento selecionado", _dispatcher.SentMessages[0].Text);
        Assert.Contains("BK-AMANHA-2222", _dispatcher.SentMessages[0].Text);

        _dispatcher.SentMessages.Clear();

        // 4: Escolhe 3 (Cancelar agendamento)
        var cancelResult = await _sut.ProcessIncomingMessageAsync(_tenantId, _customerPhone, "Carlos", "3");
        Assert.True(cancelResult.IsSuccess);
        Assert.True(_schedulingLookup.CancelBookingCalled);
        Assert.Equal(booking2.Id, _schedulingLookup.LastCancelledBookingId);
        Assert.Single(_dispatcher.SentMessages);
        Assert.Contains("Agendamento Cancelado com Sucesso", _dispatcher.SentMessages[0].Text);
        Assert.Contains("BK-AMANHA-2222", _dispatcher.SentMessages[0].Text);
    }

    private ChatbotConversationEngine CreateSutWithCustomerLookup(ICustomerLookup customerLookup) =>
        new(
            _sessionRepo,
            _schedulingLookup,
            _storeProfileLookup,
            _dispatcher,
            _preferenceRepo,
            _afterSalesLookup,
            loyaltyLookup: _loyaltyLookup,
            customerLookup: customerLookup);

    private sealed class FakeLoyaltyLookup : ILoyaltyLookup
    {
        public CustomerLoyaltySummaryDto? Summary { get; set; }
        public Error? ErrorToReturn { get; set; }

        public Task<Result<CustomerLoyaltySummaryDto?>> GetLoyaltySummaryByPhoneAsync(Guid tenantId, string phone, CancellationToken ct = default) =>
            ErrorToReturn != null
                ? Task.FromResult(Result<CustomerLoyaltySummaryDto?>.Failure(ErrorToReturn))
                : Task.FromResult(Result<CustomerLoyaltySummaryDto?>.Success(Summary));

        public Task<Result<CustomerLoyaltySummaryDto?>> GetLoyaltySummaryByCustomerIdAsync(Guid tenantId, Guid customerId, CancellationToken ct = default) =>
            ErrorToReturn != null
                ? Task.FromResult(Result<CustomerLoyaltySummaryDto?>.Failure(ErrorToReturn))
                : Task.FromResult(Result<CustomerLoyaltySummaryDto?>.Success(Summary));
    }

    private sealed class FakeCustomerLookup : ICustomerLookup
    {
        public List<CustomerVehicleMatchDto> Customers { get; } = [];
        public List<VehicleSummaryDto> AddedVehicles { get; } = [];

        public Task<Result<CustomerVehicleMatchDto?>> GetByPhoneAsync(Guid tenantId, string phone, CancellationToken ct = default)
        {
            var candidates = Customer.GetCandidateNormalizedPhones(phone);
            var match = Customers.FirstOrDefault(c =>
            {
                var storedCandidates = Customer.GetCandidateNormalizedPhones(c.Phone);
                return candidates.Any(cand => storedCandidates.Contains(cand)) || c.Phone.Contains(phone) || phone.Contains(c.Phone);
            });
            return Task.FromResult(Result<CustomerVehicleMatchDto?>.Success(match));
        }

        public Task<Result<CustomerVehicleMatchDto>> RegisterCustomerAsync(Guid tenantId, string name, string phone, CancellationToken ct = default)
        {
            var candidates = Customer.GetCandidateNormalizedPhones(phone);
            var existing = Customers.FirstOrDefault(c =>
            {
                var storedCandidates = Customer.GetCandidateNormalizedPhones(c.Phone);
                return candidates.Any(cand => storedCandidates.Contains(cand)) || c.Phone.Contains(phone) || phone.Contains(c.Phone);
            });
            if (existing is not null) return Task.FromResult(Result<CustomerVehicleMatchDto>.Success(existing));

            var newCustomer = new CustomerVehicleMatchDto(Guid.NewGuid(), name, phone, []);
            Customers.Add(newCustomer);
            return Task.FromResult(Result<CustomerVehicleMatchDto>.Success(newCustomer));
        }

        public Task<Result<VehicleSummaryDto>> RegisterVehicleForCustomerAsync(Guid tenantId, Guid customerId, string plate, string size, CancellationToken ct = default)
        {
            var vehicle = new VehicleSummaryDto(Guid.NewGuid(), plate, size);
            AddedVehicles.Add(vehicle);
            return Task.FromResult(Result<VehicleSummaryDto>.Success(vehicle));
        }
    }
}
