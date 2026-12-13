namespace SplitwiseClone.DTOs;

public record CreateGroupDto(string Name, string? Description, string? Currency = "UAH");

public record AddMemberDto(int UserId);

public record SplitDto(int UserId, decimal PaidShare, decimal OwedShare);

public record CreateExpenseDto(
    string Description,
    decimal Amount,
    List<SplitDto> Splits,
    string? Currency = null,
    DateTime? Date = null);

public record ExpenseResponseDto(
    int Id,
    string Description,
    decimal Amount,
    decimal OriginalAmount,
    string OriginalCurrency,
    decimal ExchangeRate,
    string GroupCurrency,
    DateTime Date,
    bool IsPayment,
    int? GroupId,
    List<SplitDto> Participants,
    bool HasReceipt = false);

public record CreateSettlementDto(int ToUserId, decimal Amount);

public record UserBalanceDto(int UserId, decimal NetBalance);

public record GroupBalancesDto(int GroupId, List<UserBalanceDto> Balances);