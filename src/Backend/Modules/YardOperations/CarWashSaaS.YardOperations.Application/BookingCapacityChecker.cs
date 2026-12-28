using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.YardOperations.Application;

public sealed class BookingCapacityChecker(
    IYardCapacityRepository capacityRepository,
    IBookingRepository bookingRepository,
    ITenantOperatingHoursLookup? operatingHoursLookup = null)
{
    private const int DefaultTotalBoxes = 2;

    public async Task<int> GetTotalBoxesAsync(Guid tenantId, CancellationToken ct = default)
    {
        var capacity = await capacityRepository.GetByTenantAsync(tenantId, ct);
        return capacity is not null && capacity.TotalBoxes > 0 ? capacity.TotalBoxes : DefaultTotalBoxes;
    }

    public async Task<OperatingHoursScheduleDto> GetOperatingHoursAsync(Guid tenantId, CancellationToken ct = default)
    {
        if (operatingHoursLookup is not null)
        {
            var result = await operatingHoursLookup.GetOperatingHoursAsync(tenantId, ct);
            if (result.IsSuccess && result.Value is not null)
            {
                return result.Value;
            }
        }

        return OperatingHoursRules.CreateDefaultSchedule();
    }

    public async Task<Result> ValidateOperatingHoursAsync(
        Guid tenantId,
        DateOnly date,
        TimeOnly startTime,
        CancellationToken ct = default)
    {
        var schedule = await GetOperatingHoursAsync(tenantId, ct);
        var day = OperatingHoursRules.GetDay(schedule, date.DayOfWeek);

        if (OperatingHoursRules.IsWithinOperatingHours(day, startTime))
        {
            return Result.Success();
        }

        var dayName = OperatingHoursRules.GetDayDisplayName(date.DayOfWeek);
        var description = !day.IsOpen
            ? $"O estabelecimento não funciona em {dayName} ({date:dd/MM})."
            : $"O horário {startTime:HH\\:mm} está fora do período de atendimento em {dayName} ({OperatingHoursRules.FormatDayPeriods(day)}).";

        return Result.Failure(new Error(
            "booking.outside_operating_hours",
            description,
            ErrorType.Validation));
    }

    public async Task<IReadOnlyList<AvailableTimeSlotDto>> GetAvailableSlotsAsync(
        Guid tenantId,
        DateOnly date,
        int durationMinutes,
        CancellationToken ct = default)
    {
        var schedule = await GetOperatingHoursAsync(tenantId, ct);
        var day = OperatingHoursRules.GetDay(schedule, date.DayOfWeek);
        var candidateStarts = OperatingHoursRules.GenerateSlotStartTimes(day, OperatingHoursRules.DefaultSlotStepMinutes);

        if (candidateStarts.Count == 0)
        {
            return [];
        }

        var totalBoxes = await GetTotalBoxesAsync(tenantId, ct);
        var slots = new List<AvailableTimeSlotDto>();
        var today = BrazilTime.Today;
        var currentTime = BrazilTime.CurrentTime;

        foreach (var start in candidateStarts)
        {
            if (date == today && start <= currentTime.AddMinutes(15))
            {
                continue;
            }

            var end = start.AddMinutes(durationMinutes <= 0 ? 60 : durationMinutes);
            var activeCount = await bookingRepository.CountActiveBookingsInSlotAsync(tenantId, date, start, end, ct);
            var available = Math.Max(0, totalBoxes - activeCount);

            if (available > 0)
            {
                slots.Add(new AvailableTimeSlotDto(start, end, available, totalBoxes));
            }
        }

        return slots;
    }

    public async Task<bool> HasCapacityAsync(
        Guid tenantId,
        DateOnly date,
        TimeOnly startTime,
        int durationMinutes,
        CancellationToken ct = default)
    {
        var totalBoxes = await GetTotalBoxesAsync(tenantId, ct);
        var endTime = startTime.AddMinutes(durationMinutes <= 0 ? 60 : durationMinutes);
        var activeCount = await bookingRepository.CountActiveBookingsInSlotAsync(tenantId, date, startTime, endTime, ct);
        return activeCount < totalBoxes;
    }
}
