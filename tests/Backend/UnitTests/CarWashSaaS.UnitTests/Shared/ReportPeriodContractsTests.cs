using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.UnitTests.Shared;

public sealed class ReportPeriodContractsTests
{
    [Fact]
    public void ValidateAndResolve_Should_Default_To_First_Day_Of_Current_Month_Until_Today_When_Query_Is_Null_Or_Empty()
    {
        var today = new DateOnly(2026, 12, 28);

        var fromNull = ReportDateRangeValidator.ValidateAndResolve(query: null, referenceToday: today);
        var fromEmpty = ReportDateRangeValidator.ValidateAndResolve(new DateRangeQuery(), referenceToday: today);

        Assert.True(fromNull.IsSuccess);
        Assert.NotNull(fromNull.Value);
        Assert.Equal(new DateOnly(2026, 12, 1), fromNull.Value.StartDate);
        Assert.Equal(today, fromNull.Value.EndDate);
        Assert.Equal(28, fromNull.Value.TotalDays);
        Assert.Equal(ReportPeriodPreset.CurrentMonth, fromNull.Value.Preset);
        Assert.Equal(new DateOnly(2026, 12, 1).StartOfDayUtc(), fromNull.Value.StartUtc);
        Assert.Equal(today.EndOfDayUtc(), fromNull.Value.EndUtc);

        Assert.True(fromEmpty.IsSuccess);
        Assert.Equal(fromNull.Value, fromEmpty.Value);
    }

    [Fact]
    public void ValidateAndResolve_Should_Use_BrazilTime_Today_When_ReferenceToday_Is_Omitted()
    {
        var expectedToday = BrazilTime.Today;
        var expectedStart = new DateOnly(expectedToday.Year, expectedToday.Month, 1);

        var result = ReportDateRangeValidator.ValidateAndResolve(query: null);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(expectedStart, result.Value.StartDate);
        Assert.Equal(expectedToday, result.Value.EndDate);
        Assert.Equal(ReportPeriodPreset.CurrentMonth, result.Value.Preset);
    }

    [Theory]
    [InlineData(ReportPeriodPreset.Today, "2026-12-28", "2026-12-28", 1)]
    [InlineData(ReportPeriodPreset.Last7Days, "2026-12-22", "2026-12-28", 7)]
    [InlineData(ReportPeriodPreset.Last30Days, "2026-11-29", "2026-12-28", 30)]
    [InlineData(ReportPeriodPreset.CurrentMonth, "2026-12-01", "2026-12-28", 28)]
    [InlineData(ReportPeriodPreset.PreviousMonth, "2026-11-01", "2026-11-30", 30)]
    public void ValidateAndResolve_Should_Resolve_All_Standard_Presets_Correctly(
        ReportPeriodPreset preset,
        string expectedStartIso,
        string expectedEndIso,
        int expectedTotalDays)
    {
        var today = new DateOnly(2026, 12, 28);
        var query = new DateRangeQuery(Preset: preset);

        var result = ReportDateRangeValidator.ValidateAndResolve(query, referenceToday: today);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(DateOnly.Parse(expectedStartIso), result.Value.StartDate);
        Assert.Equal(DateOnly.Parse(expectedEndIso), result.Value.EndDate);
        Assert.Equal(expectedTotalDays, result.Value.TotalDays);
        Assert.Equal(preset, result.Value.Preset);
    }

    [Fact]
    public void ValidateAndResolve_Should_Resolve_PreviousMonth_Across_Year_Boundary_In_January()
    {
        var today = new DateOnly(2026, 1, 15);
        var query = new DateRangeQuery(Preset: ReportPeriodPreset.PreviousMonth);

        var result = ReportDateRangeValidator.ValidateAndResolve(query, referenceToday: today);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(new DateOnly(2025, 12, 1), result.Value.StartDate);
        Assert.Equal(new DateOnly(2025, 12, 31), result.Value.EndDate);
        Assert.Equal(31, result.Value.TotalDays);
    }

    [Theory]
    [InlineData(2024, 3, 10, "2024-02-01", "2024-02-29", 29)] // Ano bissexto
    [InlineData(2026, 3, 10, "2026-02-01", "2026-02-28", 28)] // Ano não bissexto
    public void ValidateAndResolve_Should_Handle_February_In_Leap_And_NonLeap_Years(
        int year,
        int month,
        int day,
        string expectedStartIso,
        string expectedEndIso,
        int expectedTotalDays)
    {
        var today = new DateOnly(year, month, day);
        var query = new DateRangeQuery(Preset: ReportPeriodPreset.PreviousMonth);

        var result = ReportDateRangeValidator.ValidateAndResolve(query, referenceToday: today);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(DateOnly.Parse(expectedStartIso), result.Value.StartDate);
        Assert.Equal(DateOnly.Parse(expectedEndIso), result.Value.EndDate);
        Assert.Equal(expectedTotalDays, result.Value.TotalDays);
    }

    [Fact]
    public void ValidateAndResolve_Should_Reject_When_StartDate_Is_Greater_Than_EndDate()
    {
        var query = new DateRangeQuery(
            StartDate: new DateOnly(2026, 12, 20),
            EndDate: new DateOnly(2026, 12, 10),
            Preset: ReportPeriodPreset.Custom);

        var result = ReportDateRangeValidator.ValidateAndResolve(query, referenceToday: new DateOnly(2026, 12, 28));

        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal("Reports.InvalidDateRange", result.Error.Code);
        Assert.Contains("data inicial", result.Error.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ValidateAndResolve_Should_Accept_Exact_365_Days_Range()
    {
        // 2026 não é bissexto: 01/01/2026 a 31/12/2026 = exatamente 365 dias inclusivos
        var query = new DateRangeQuery(
            StartDate: new DateOnly(2026, 1, 1),
            EndDate: new DateOnly(2026, 12, 31));

        var result = ReportDateRangeValidator.ValidateAndResolve(query, referenceToday: new DateOnly(2026, 12, 31));

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(365, result.Value.TotalDays);
        Assert.Equal(ReportPeriodPreset.Custom, result.Value.Preset);
    }

    [Fact]
    public void ValidateAndResolve_Should_Reject_Range_Exceeding_365_Days_Including_Full_Leap_Year()
    {
        // 2024 é bissexto: 01/01/2024 a 31/12/2024 = 366 dias
        var query = new DateRangeQuery(
            StartDate: new DateOnly(2024, 1, 1),
            EndDate: new DateOnly(2024, 12, 31));

        var result = ReportDateRangeValidator.ValidateAndResolve(query, referenceToday: new DateOnly(2026, 12, 28));

        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal("Reports.DateRangeTooLong", result.Error.Code);
        Assert.Contains("365", result.Error.Description);
    }

    [Fact]
    public void ValidateAndResolve_Should_Reject_Undefined_Preset_Value()
    {
        var query = new DateRangeQuery(Preset: (ReportPeriodPreset)999);

        var result = ReportDateRangeValidator.ValidateAndResolve(query, referenceToday: new DateOnly(2026, 12, 28));

        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal("Reports.InvalidPreset", result.Error.Code);
    }

    [Fact]
    public void ValidateAndResolve_Should_Fill_Missing_Boundary_In_Partial_Custom_Query()
    {
        var today = new DateOnly(2026, 12, 28);

        var onlyStart = ReportDateRangeValidator.ValidateAndResolve(
            startDate: new DateOnly(2026, 12, 10),
            endDate: null,
            referenceToday: today);

        Assert.True(onlyStart.IsSuccess);
        Assert.Equal(new DateOnly(2026, 12, 10), onlyStart.Value!.StartDate);
        Assert.Equal(today, onlyStart.Value.EndDate);
        Assert.Equal(19, onlyStart.Value.TotalDays);
        Assert.Equal(ReportPeriodPreset.Custom, onlyStart.Value.Preset);

        var onlyEnd = ReportDateRangeValidator.ValidateAndResolve(
            startDate: null,
            endDate: new DateOnly(2026, 12, 15),
            referenceToday: today);

        Assert.True(onlyEnd.IsSuccess);
        Assert.Equal(new DateOnly(2026, 12, 1), onlyEnd.Value!.StartDate);
        Assert.Equal(new DateOnly(2026, 12, 15), onlyEnd.Value.EndDate);
        Assert.Equal(15, onlyEnd.Value.TotalDays);
        Assert.Equal(ReportPeriodPreset.Custom, onlyEnd.Value.Preset);
    }

    [Theory]
    [InlineData("2026-03-01", "2026-03-01", "2026-02-28", "2026-02-28", 1)]
    [InlineData("2024-03-01", "2024-03-01", "2024-02-29", "2024-02-29", 1)] // Ano bissexto
    [InlineData("2026-03-05", "2026-03-11", "2026-02-26", "2026-03-04", 7)]
    [InlineData("2026-12-01", "2026-12-28", "2026-11-03", "2026-11-30", 28)]
    [InlineData("2026-01-01", "2026-01-10", "2025-12-22", "2025-12-31", 10)] // Virada de ano
    [InlineData("2025-01-01", "2025-12-31", "2024-01-02", "2024-12-31", 365)] // 365 dias cruzando ano bissexto
    public void CalculatePreviousPeriod_Should_Return_Equivalent_Contiguous_Period_Immediately_Before_StartDate(
        string startIso,
        string endIso,
        string expectedPrevStartIso,
        string expectedPrevEndIso,
        int expectedTotalDays)
    {
        var start = DateOnly.Parse(startIso);
        var end = DateOnly.Parse(endIso);

        var result = ReportPeriodHelper.CalculatePreviousPeriod(start, end);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(DateOnly.Parse(expectedPrevStartIso), result.Value.StartDate);
        Assert.Equal(DateOnly.Parse(expectedPrevEndIso), result.Value.EndDate);
        Assert.Equal(expectedTotalDays, result.Value.TotalDays);
        Assert.Equal(result.Value.EndDate.AddDays(1), start);
        Assert.Equal(result.Value.StartDate.StartOfDayUtc(), result.Value.StartUtc);
        Assert.Equal(result.Value.EndDate.EndOfDayUtc(), result.Value.EndUtc);

        // Também valida via método de instância em ResolvedDateRange
        var resolved = ReportDateRangeValidator.ValidateAndResolve(start, end).Value!;
        var previousFromInstance = resolved.GetPreviousPeriod();
        Assert.Equal(result.Value, previousFromInstance);
    }

    [Fact]
    public void CalculatePreviousPeriod_Should_Return_Validation_Error_When_StartDate_Greater_Than_EndDate()
    {
        var result = ReportPeriodHelper.CalculatePreviousPeriod(
            new DateOnly(2026, 5, 10),
            new DateOnly(2026, 5, 1));

        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal("Reports.InvalidDateRange", result.Error.Code);
    }

    [Theory]
    [InlineData(150, 100, 50.00)]
    [InlineData(50, 100, -50.00)]
    [InlineData(100, 100, 0.00)]
    [InlineData(0, 0, 0.00)]
    [InlineData(100, -100, 200.00)]
    [InlineData(10, 3, 233.33)]
    public void MetricComparisonDto_Create_Should_Calculate_DeltaPercentage_Accurately(
        decimal currentValue,
        decimal previousValue,
        decimal expectedDelta)
    {
        var comparison = MetricComparisonDto.Create(currentValue, previousValue);

        Assert.Equal(currentValue, comparison.CurrentValue);
        Assert.Equal(previousValue, comparison.PreviousValue);
        Assert.Equal(expectedDelta, comparison.DeltaPercentage);
    }

    [Fact]
    public void MetricComparisonDto_Create_Should_Return_Null_DeltaPercentage_When_Previous_Is_Zero_And_Current_Is_NonZero()
    {
        var positive = MetricComparisonDto.Create(250m, 0m);
        var negative = MetricComparisonDto.Create(-50m, 0m);

        Assert.Equal(250m, positive.CurrentValue);
        Assert.Equal(0m, positive.PreviousValue);
        Assert.Null(positive.DeltaPercentage);

        Assert.Equal(-50m, negative.CurrentValue);
        Assert.Equal(0m, negative.PreviousValue);
        Assert.Null(negative.DeltaPercentage);
    }
}
