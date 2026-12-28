using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.Tenants.Domain;

namespace CarWashSaaS.Tenants.Application;

public sealed class StoreOperatingHoursApplicationService(
    IStoreOperatingHoursRepository repository) : ITenantOperatingHoursLookup
{
    public async Task<Result<OperatingHoursScheduleDto>> GetOperatingHoursAsync(
        Guid tenantId,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<OperatingHoursScheduleDto>.Failure(new Error(
                "operating_hours.tenant.required",
                "Tenant é obrigatório.",
                ErrorType.Validation));
        }

        var existing = await repository.GetByTenantIdAsync(tenantId, ct);
        if (existing.Count == 0)
        {
            return Result<OperatingHoursScheduleDto>.Success(OperatingHoursRules.CreateDefaultSchedule());
        }

        var byDay = existing.ToDictionary(d => d.DayOfWeek, d => d.ToDto());
        var ordered = OperatingHoursRules.WeekDisplayOrder
            .Select(day => byDay.TryGetValue(day, out var dto)
                ? dto
                : new OperatingDayDto(day, false, null, null, null, null))
            .ToArray();

        return Result<OperatingHoursScheduleDto>.Success(new OperatingHoursScheduleDto(ordered));
    }

    public async Task<Result<OperatingHoursScheduleDto>> UpdateOperatingHoursAsync(
        Guid tenantId,
        UpdateOperatingHoursRequest request,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<OperatingHoursScheduleDto>.Failure(new Error(
                "operating_hours.tenant.required",
                "Tenant é obrigatório.",
                ErrorType.Validation));
        }

        if (request.Days is null || request.Days.Count != 7)
        {
            return Result<OperatingHoursScheduleDto>.Failure(new Error(
                "operating_hours.days.invalid_count",
                "É necessário informar a configuração para todos os 7 dias da semana.",
                ErrorType.Validation));
        }

        var uniqueDays = request.Days.Select(d => d.DayOfWeek).Distinct().Count();
        if (uniqueDays != 7)
        {
            return Result<OperatingHoursScheduleDto>.Failure(new Error(
                "operating_hours.days.duplicate",
                "Não é permitido duplicar dias da semana na grade de horários.",
                ErrorType.Validation));
        }

        var entities = new List<StoreOperatingDay>(7);
        foreach (var day in request.Days)
        {
            var created = StoreOperatingDay.Create(
                tenantId,
                day.DayOfWeek,
                day.IsOpen,
                day.MorningStart,
                day.MorningEnd,
                day.AfternoonStart,
                day.AfternoonEnd);

            if (!created.IsSuccess)
            {
                return Result<OperatingHoursScheduleDto>.Failure(created.Error!);
            }

            entities.Add(created.Value!);
        }

        await repository.ReplaceForTenantAsync(tenantId, entities, ct);

        var byDay = entities.ToDictionary(d => d.DayOfWeek, d => d.ToDto());
        var ordered = OperatingHoursRules.WeekDisplayOrder
            .Select(day => byDay[day])
            .ToArray();

        return Result<OperatingHoursScheduleDto>.Success(new OperatingHoursScheduleDto(ordered));
    }
}
