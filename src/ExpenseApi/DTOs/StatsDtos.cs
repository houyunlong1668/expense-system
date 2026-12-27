namespace ExpenseApi.DTOs;

public record MonthlyTrendPointDto(
    string Month,
    decimal Amount,
    decimal TaxAmount,
    int ClaimCount
);

public record DepartmentRankItemDto(
    int DepartmentId,
    string DepartmentName,
    decimal Amount,
    int ClaimCount
);

public record CategoryShareItemDto(
    int CategoryId,
    string CategoryName,
    decimal Amount,
    decimal Ratio
);

public record StatsOverviewDto(
    int Months,
    string StartMonth,
    string EndMonth,
    decimal TotalAmount,
    decimal TotalTaxAmount,
    int TotalClaimCount,
    decimal AverageAmount,
    List<MonthlyTrendPointDto> MonthlyTrend,
    List<DepartmentRankItemDto> DepartmentRanking,
    List<CategoryShareItemDto> CategoryShare
);
