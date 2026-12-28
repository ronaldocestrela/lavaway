namespace CarWashSaaS.Shared.Contracts;

public sealed record OperatingDayDto(
    DayOfWeek DayOfWeek,
    bool IsOpen,
    TimeOnly? MorningStart,
    TimeOnly? MorningEnd,
    TimeOnly? AfternoonStart,
    TimeOnly? AfternoonEnd);

public sealed record OperatingHoursScheduleDto(
    IReadOnlyList<OperatingDayDto> Days);

public sealed record UpdateOperatingHoursRequest(
    IReadOnlyList<OperatingDayDto> Days);

public interface ITenantOperatingHoursLookup
{
    Task<Result<OperatingHoursScheduleDto>> GetOperatingHoursAsync(
        Guid tenantId,
        CancellationToken ct = default);
}

public static class OperatingHoursRules
{
    public const int DefaultSlotStepMinutes = 30;

    public static readonly DayOfWeek[] WeekDisplayOrder =
    [
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday,
        DayOfWeek.Saturday,
        DayOfWeek.Sunday
    ];

    public static OperatingHoursScheduleDto CreateDefaultSchedule()
    {
        var days = WeekDisplayOrder.Select(CreateDefaultDay).ToArray();
        return new OperatingHoursScheduleDto(days);
    }

    public static OperatingDayDto CreateDefaultDay(DayOfWeek dayOfWeek) => dayOfWeek switch
    {
        DayOfWeek.Sunday => new OperatingDayDto(
            DayOfWeek.Sunday,
            false,
            null,
            null,
            null,
            null),
        DayOfWeek.Saturday => new OperatingDayDto(
            DayOfWeek.Saturday,
            true,
            new TimeOnly(8, 0),
            new TimeOnly(12, 0),
            null,
            null),
        _ => new OperatingDayDto(
            dayOfWeek,
            true,
            new TimeOnly(8, 0),
            new TimeOnly(12, 0),
            new TimeOnly(14, 0),
            new TimeOnly(18, 0))
    };

    public static OperatingDayDto GetDay(OperatingHoursScheduleDto schedule, DayOfWeek dayOfWeek)
    {
        return schedule.Days.FirstOrDefault(d => d.DayOfWeek == dayOfWeek)
               ?? new OperatingDayDto(dayOfWeek, false, null, null, null, null);
    }

    public static bool IsWithinOperatingHours(OperatingDayDto day, TimeOnly startTime)
    {
        if (!day.IsOpen)
        {
            return false;
        }

        var inMorning = day.MorningStart.HasValue &&
                        day.MorningEnd.HasValue &&
                        startTime >= day.MorningStart.Value &&
                        startTime < day.MorningEnd.Value;

        var inAfternoon = day.AfternoonStart.HasValue &&
                          day.AfternoonEnd.HasValue &&
                          startTime >= day.AfternoonStart.Value &&
                          startTime < day.AfternoonEnd.Value;

        return inMorning || inAfternoon;
    }

    public static bool IsWithinOperatingHours(OperatingHoursScheduleDto schedule, DateOnly date, TimeOnly startTime)
    {
        var day = GetDay(schedule, date.DayOfWeek);
        return IsWithinOperatingHours(day, startTime);
    }

    public static IReadOnlyList<TimeOnly> GenerateSlotStartTimes(
        OperatingDayDto day,
        int stepMinutes = DefaultSlotStepMinutes)
    {
        if (!day.IsOpen || stepMinutes <= 0)
        {
            return [];
        }

        var slots = new List<TimeOnly>();
        AddPeriodSlots(slots, day.MorningStart, day.MorningEnd, stepMinutes);
        AddPeriodSlots(slots, day.AfternoonStart, day.AfternoonEnd, stepMinutes);
        return slots;
    }

    public static string FormatDayPeriods(OperatingDayDto day)
    {
        if (!day.IsOpen)
        {
            return "Fechado";
        }

        var parts = new List<string>(2);
        if (day.MorningStart.HasValue && day.MorningEnd.HasValue)
        {
            parts.Add($"{day.MorningStart.Value:HH\\:mm} - {day.MorningEnd.Value:HH\\:mm}");
        }

        if (day.AfternoonStart.HasValue && day.AfternoonEnd.HasValue)
        {
            parts.Add($"{day.AfternoonStart.Value:HH\\:mm} - {day.AfternoonEnd.Value:HH\\:mm}");
        }

        return parts.Count > 0 ? string.Join(", ", parts) : "Fechado";
    }

    public static string GetDayDisplayName(DayOfWeek dayOfWeek) => dayOfWeek switch
    {
        DayOfWeek.Sunday => "Domingo",
        DayOfWeek.Monday => "Segunda-feira",
        DayOfWeek.Tuesday => "Terça-feira",
        DayOfWeek.Wednesday => "Quarta-feira",
        DayOfWeek.Thursday => "Quinta-feira",
        DayOfWeek.Friday => "Sexta-feira",
        DayOfWeek.Saturday => "Sábado",
        _ => dayOfWeek.ToString()
    };

    private static void AddPeriodSlots(
        List<TimeOnly> slots,
        TimeOnly? start,
        TimeOnly? end,
        int stepMinutes)
    {
        if (!start.HasValue || !end.HasValue || start.Value >= end.Value)
        {
            return;
        }

        var current = start.Value;
        while (current < end.Value)
        {
            if (slots.Count == 0 || slots[^1] != current)
            {
                slots.Add(current);
            }

            var next = current.AddMinutes(stepMinutes);
            if (next <= current)
            {
                break;
            }

            current = next;
        }
    }
}
