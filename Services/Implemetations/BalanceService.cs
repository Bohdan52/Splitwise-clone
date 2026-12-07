using Microsoft.EntityFrameworkCore;
using task2.Data;
using task2.Dtos;
using task2.Services.Implemetations;
using task2.Services.Interfaces;
using task2.Domain;
using task2.Exceptions;

namespace task2.Services.Implementations;

public class BalanceService : IBalanceService
{
    private readonly SplitwiseDbContext _context;
    private readonly ICurrencyRateProvider _rates;


    public BalanceService(SplitwiseDbContext context, ICurrencyRateProvider rates)
    {
        _context = context;
        _rates = rates;
    }

    private async Task<IEnumerable<BalanceResponse>> CalculateBalancesAsync(Guid groupId)
    {
        var balances = new Dictionary<Guid, decimal>();

        var members = await _context.GroupMembers
            .Where(gm => gm.GroupId == groupId)
            .Select(gm => gm.UserId)
            .ToListAsync();

        foreach (var memberId in members)
        {
            balances[memberId] = 0;
        }

        var expenses = await _context.Expenses
            .Include(e => e.Splits)
            .Where(e => e.GroupId == groupId)
            .ToListAsync();

        foreach (var expense in expenses)
        {
            if (balances.ContainsKey(expense.PaidById))
            {
                balances[expense.PaidById] += expense.Amount;
            }

            foreach (var split in expense.Splits)
            {
                if (balances.ContainsKey(split.UserId))
                {
                    balances[split.UserId] -= split.AmountOwed;
                }
            }
        }

        var settlements = await _context.Settlements
            .Where(s => s.GroupId == groupId)
            .ToListAsync();

        foreach (var settlement in settlements)
        {
            if (balances.ContainsKey(settlement.FromUserId))
            {
                balances[settlement.FromUserId] += settlement.Amount;
            }
            if (balances.ContainsKey(settlement.ToUserId))
            {
                balances[settlement.ToUserId] -= settlement.Amount;
            }
        }

        return balances.Select(b => new BalanceResponse(b.Key, b.Value));
    }

    public async Task<IEnumerable<BalanceResponse>> GetGroupBalancesAsync(
    Guid groupId, Guid currentUserId, string? currency = null)
    {
        await _context.EnsureMemberAsync(groupId, currentUserId);

        if (currency is not null && !CurrencyCode.IsValid(currency))
            throw new BadRequestException("Currency must be a 3-letter ISO 4217 code (e.g. EUR).");

        var balances = (await CalculateBalancesAsync(groupId)).ToList();

        var groupCurrency = await _context.Groups
            .AsNoTracking()
            .Where(g => g.Id == groupId)
            .Select(g => g.Currency)
            .FirstOrDefaultAsync();

        
        if (currency is null)
            return balances.Select(b => b with { Currency = groupCurrency }).ToList();

        if (groupCurrency is null) throw new NotFoundException("Group not found");

        var target = CurrencyCode.Normalize(currency);
        groupCurrency = CurrencyCode.Normalize(groupCurrency);
        if (target == groupCurrency)
            return balances.Select(b => b with { Currency = groupCurrency }).ToList();

        var rate = await _rates.GetRateAsync(groupCurrency, target, DateOnly.MaxValue);

        var converted = balances.Select(b => MoneyAllocator.Round2(b.Balance * rate)).ToArray();

        var diff = MoneyAllocator.Round2(balances.Sum(b => b.Balance) * rate) - converted.Sum();
        if (diff != 0 && converted.Length > 0)
        {
            var largest = converted.OrderByDescending(x => Math.Abs(x)).First();
            converted[Array.IndexOf(converted, largest)] += diff;
        }

        return balances
            .Select((b, i) => new BalanceResponse(b.UserId, converted[i], target))
            .ToList();
    }

    public async Task<IEnumerable<SettlementSuggestionResponse>> GetGroupSettlementsAsync(Guid groupId, Guid currentUserId)
    {
        await _context.EnsureMemberAsync(groupId, currentUserId);
        var balancesResult = await GetGroupBalancesAsync(groupId, currentUserId);

        var debtors = balancesResult.Where(b => b.Balance < 0)
            .Select(b => new { UserId = b.UserId, Amount = -b.Balance })
            .OrderByDescending(x => x.Amount)
            .ToList();

        var creditors = balancesResult.Where(b => b.Balance > 0)
            .Select(b => new { UserId = b.UserId, Amount = b.Balance })
            .OrderByDescending(x => x.Amount)
            .ToList();

        var suggestedSettlements = new List<SettlementSuggestionResponse>();

        int debtorIndex = 0;
        int creditorIndex = 0;

        while (debtorIndex < debtors.Count && creditorIndex < creditors.Count)
        {
            var debtor = debtors[debtorIndex];
            var creditor = creditors[creditorIndex];

            var amountToSettle = Math.Min(debtor.Amount, creditor.Amount);

            if (amountToSettle > 0)
            {
                suggestedSettlements.Add(new SettlementSuggestionResponse(
                    debtor.UserId,
                    creditor.UserId,
                    amountToSettle
                ));
            }

            debtors[debtorIndex] = debtor with { Amount = debtor.Amount - amountToSettle };
            creditors[creditorIndex] = creditor with { Amount = creditor.Amount - amountToSettle };

            if (debtors[debtorIndex].Amount == 0) debtorIndex++;
            if (creditors[creditorIndex].Amount == 0) creditorIndex++;
        }

        return suggestedSettlements;
    }
}