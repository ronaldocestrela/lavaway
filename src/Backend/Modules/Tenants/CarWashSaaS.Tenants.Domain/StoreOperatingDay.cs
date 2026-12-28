using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.Tenants.Domain;

public sealed class StoreOperatingDay : IMustHaveTenant
{
    private StoreOperatingDay()
    {
    }

    private StoreOperatingDay(
        Guid id,
        Guid tenantId,
        DayOfWeek dayOfWeek,
        bool isOpen,
        TimeOnly? morningStart,
        TimeOnly? morningEnd,
        TimeOnly? afternoonStart,
        TimeOnly? afternoonEnd)
    {
        Id = id;
        TenantId = tenantId;
        DayOfWeek = dayOfWeek;
        IsOpen = isOpen;
        MorningStart = morningStart;
        MorningEnd = morningEnd;
        AfternoonStart = afternoonStart;
        AfternoonEnd = afternoonEnd;
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    Guid IMustHaveTenant.TenantId
    {
        get => TenantId;
        set => TenantId = value;
    }

    public DayOfWeek DayOfWeek { get; private set; }
    public bool IsOpen { get; private set; }
    public TimeOnly? MorningStart { get; private set; }
    public TimeOnly? MorningEnd { get; private set; }
    public TimeOnly? AfternoonStart { get; private set; }
    public TimeOnly? AfternoonEnd { get; private set; }

    public static Result<StoreOperatingDay> Create(
        Guid tenantId,
        DayOfWeek dayOfWeek,
        bool isOpen,
        TimeOnly? morningStart,
        TimeOnly? morningEnd,
        TimeOnly? afternoonStart,
        TimeOnly? afternoonEnd)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<StoreOperatingDay>.Failure(new Error(
                "operating_hours.tenant.required",
                "Tenant é obrigatório.",
                ErrorType.Validation));
        }

        var validation = ValidatePeriods(dayOfWeek, isOpen, morningStart, morningEnd, afternoonStart, afternoonEnd);
        if (!validation.IsSuccess)
        {
            return Result<StoreOperatingDay>.Failure(validation.Error!);
        }

        return Result<StoreOperatingDay>.Success(new StoreOperatingDay(
            Guid.CreateVersion7(),
            tenantId,
            dayOfWeek,
            isOpen,
            isOpen ? morningStart : null,
            isOpen ? morningEnd : null,
            isOpen ? afternoonStart : null,
            isOpen ? afternoonEnd : null));
    }

    public static IReadOnlyList<StoreOperatingDay> CreateDefaultWeek(Guid tenantId)
    {
        var defaults = OperatingHoursRules.CreateDefaultSchedule();
        return defaults.Days
            .Select(d => Create(
                tenantId,
                d.DayOfWeek,
                d.IsOpen,
                d.MorningStart,
                d.MorningEnd,
                d.AfternoonStart,
                d.AfternoonEnd).Value!)
            .ToArray();
    }

    public OperatingDayDto ToDto() => new(
        DayOfWeek,
        IsOpen,
        MorningStart,
        MorningEnd,
        AfternoonStart,
        AfternoonEnd);

    private static Result ValidatePeriods(
        DayOfWeek dayOfWeek,
        bool isOpen,
        TimeOnly? morningStart,
        TimeOnly? morningEnd,
        TimeOnly? afternoonStart,
        TimeOnly? afternoonEnd)
    {
        if (!Enum.IsDefined(dayOfWeek))
        {
            return Result.Failure(new Error(
                "operating_hours.day.invalid",
                "Dia da semana inválido.",
                ErrorType.Validation));
        }

        if (!isOpen)
        {
            return Result.Success();
        }

        var dayName = OperatingHoursRules.GetDayDisplayName(dayOfWeek);

        var hasMorningStart = morningStart.HasValue;
        var hasMorningEnd = morningEnd.HasValue;
        if (hasMorningStart != hasMorningEnd)
        {
            return Result.Failure(new Error(
                "operating_hours.morning.incomplete",
                $"{dayName}: informe o horário de início e fim do período da manhã.",
                ErrorType.Validation));
        }

        var hasAfternoonStart = afternoonStart.HasValue;
        var hasAfternoonEnd = afternoonEnd.HasValue;
        if (hasAfternoonStart != hasAfternoonEnd)
        {
            return Result.Failure(new Error(
                "operating_hours.afternoon.incomplete",
                $"{dayName}: informe o horário de início e fim do período da tarde.",
                ErrorType.Validation));
        }

        if (!hasMorningStart && !hasAfternoonStart)
        {
            return Result.Failure(new Error(
                "operating_hours.periods.required",
                $"{dayName}: informe ao menos um período (manhã ou tarde) para dias abertos.",
                ErrorType.Validation));
        }

        if (hasMorningStart && morningStart!.Value >= morningEnd!.Value)
        {
            return Result.Failure(new Error(
                "operating_hours.morning.invalid_range",
                $"{dayName}: o horário de início da manhã deve ser menor que o de término.",
                ErrorType.Validation));
        }

        if (hasAfternoonStart && afternoonStart!.Value >= afternoonEnd!.Value)
        {
            return Result.Failure(new Error(
                "operating_hours.afternoon.invalid_range",
                $"{dayName}: o horário de início da tarde deve ser menor que o de término.",
                ErrorType.Validation));
        }

        if (hasMorningEnd && hasAfternoonStart && morningEnd!.Value > afternoonStart!.Value)
        {
            return Result.Failure(new Error(
                "operating_hours.periods.overlap",
                $"{dayName}: o período da tarde não pode começar antes do término da manhã.",
                ErrorType.Validation));
        }

        return Result.Success();
    }
}
