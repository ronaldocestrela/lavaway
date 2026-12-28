using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.YardOperations.Domain;

namespace CarWashSaaS.YardOperations.Application;

public sealed class CommissionSummaryLookupService(
    IWorkOrderRepository workOrderRepository,
    ITeamMemberRepository teamMemberRepository,
    ICommissionRuleRepository commissionRuleRepository) : ICommissionSummaryLookup
{
    public async Task<Result<CommissionPeriodSummaryDto>> GetPeriodSummaryAsync(
        Guid tenantId,
        DateOnly startDate,
        DateOnly endDate,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<CommissionPeriodSummaryDto>.Failure(new Error(
                "commission.tenant.required",
                "Tenant é obrigatório.",
                ErrorType.Validation));
        }

        var validatedRange = ReportDateRangeValidator.ValidateAndResolve(startDate, endDate, ReportPeriodPreset.Custom);
        if (!validatedRange.IsSuccess)
        {
            return Result<CommissionPeriodSummaryDto>.Failure(validatedRange.Error!);
        }

        var range = validatedRange.Value!;
        var workOrders = await workOrderRepository.ListForCommissionReportAsync(
            tenantId,
            range.StartUtc,
            range.EndUtc,
            operatorId: null,
            ct);

        if (workOrders.Count == 0)
        {
            return Result<CommissionPeriodSummaryDto>.Success(
                new CommissionPeriodSummaryDto(range.StartDate, range.EndDate, 0m, 0));
        }

        var teamMembers = await teamMemberRepository.ListByTenantAsync(tenantId, ct);
        var teamMembersMap = teamMembers.ToDictionary(m => m.Id);
        var commissionRules = await commissionRuleRepository.ListByTenantAsync(tenantId, ct);

        decimal totalCommission = 0m;
        int servicesCount = 0;

        foreach (var order in workOrders)
        {
            if (order.TenantId != tenantId)
            {
                continue;
            }

            if (order.AssignedOperatorId is Guid primaryId && teamMembersMap.TryGetValue(primaryId, out var primaryMember))
            {
                AccumulateOrderCommission(order, primaryMember.Role, commissionRules, ref totalCommission, ref servicesCount);
            }

            if (order.AssignedSecondaryOperatorId is Guid secondaryId && teamMembersMap.TryGetValue(secondaryId, out var secondaryMember))
            {
                AccumulateOrderCommission(order, secondaryMember.Role, commissionRules, ref totalCommission, ref servicesCount);
            }
        }

        return Result<CommissionPeriodSummaryDto>.Success(
            new CommissionPeriodSummaryDto(range.StartDate, range.EndDate, totalCommission, servicesCount));
    }

    private static void AccumulateOrderCommission(
        WorkOrder order,
        string? operatorRole,
        IReadOnlyCollection<CommissionRule> rules,
        ref decimal totalCommission,
        ref int servicesCount)
    {
        foreach (var item in order.Items)
        {
            var (_, commissionAmount) = CommissionCalculator.CalculateItemCommission(item, operatorRole, rules);
            totalCommission += commissionAmount;
            servicesCount++;
        }
    }
}
