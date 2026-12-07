namespace task2.Dtos;

public record BalanceResponse(
    Guid UserId,
    decimal Balance,
    string? Currency = null
);

public record SettlementSuggestionResponse(
    Guid FromUserId,
    Guid ToUserId,
    decimal Amount
);
