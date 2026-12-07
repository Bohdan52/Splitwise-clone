using Microsoft.EntityFrameworkCore;
using task2.Data;
using task2.Domain.Entities;
using task2.Domain.Enums;
using task2.Exceptions;
using task2.Services.Implementations;
using Xunit;
using Moq;
using task2.Services.Interfaces;

namespace task2.Tests;

public class BalanceServiceTests
{
    private SplitwiseDbContext GetInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<SplitwiseDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        return new SplitwiseDbContext(options);
    }
    private static BalanceService CreateService(SplitwiseDbContext context) =>
    new BalanceService(context, new Mock<ICurrencyRateProvider>(MockBehavior.Strict).Object);
    private static (Guid groupId, Guid user1, Guid user2) SeedPizzaGroup(SplitwiseDbContext context)
    {
        var groupId = Guid.NewGuid();
        var user1 = Guid.NewGuid();
        var user2 = Guid.NewGuid();

        context.GroupMembers.AddRange(
            new GroupMember { Id = Guid.NewGuid(), GroupId = groupId, UserId = user1, Role = MemberRole.Admin },
            new GroupMember { Id = Guid.NewGuid(), GroupId = groupId, UserId = user2, Role = MemberRole.Member }
        );

        var expenseId = Guid.NewGuid();
        context.Expenses.Add(new Expense
        {
            Id = expenseId,
            GroupId = groupId,
            PaidById = user1,
            CreatedById = user1,
            Amount = 100,
            Description = "Pizza",
            Currency = "USD",
            Date = DateOnly.FromDateTime(DateTime.UtcNow),
            Splits = new List<ExpenseSplit>
            {
                new ExpenseSplit { Id = Guid.NewGuid(), ExpenseId = expenseId, UserId = user1, AmountOwed = 50 },
                new ExpenseSplit { Id = Guid.NewGuid(), ExpenseId = expenseId, UserId = user2, AmountOwed = 50 }
            }
        });
        context.Groups.Add(new Group
        {
            Id = groupId,
            Name = "Pizza",
            Currency = "USD",
            CreatedById = user1
        });

        context.SaveChanges();

        
        return (groupId, user1, user2);
    }

    [Fact]
    public async Task GetGroupSettlementsAsync_ShouldCalculateCorrectDebts()
    {
        var context = GetInMemoryDbContext();
        var service = CreateService(context);
        var (groupId, user1, user2) = SeedPizzaGroup(context);

        var settlements = await service.GetGroupSettlementsAsync(groupId, user1);

        Assert.NotNull(settlements);
        var settlementList = settlements.ToList();

        Assert.Single(settlementList);
        Assert.Equal(user2, settlementList[0].FromUserId);
        Assert.Equal(user1, settlementList[0].ToUserId);
        Assert.Equal(50, settlementList[0].Amount);
    }

    [Fact]
    public async Task GetGroupBalancesAsync_ShouldThrow_WhenUserIsNotMember()
    {
        var context = GetInMemoryDbContext();
        var service = CreateService(context);
        var (groupId, _, _) = SeedPizzaGroup(context);

        await Assert.ThrowsAsync<ForbiddenException>(
            () => service.GetGroupBalancesAsync(groupId, Guid.NewGuid()));
    }
    private static Mock<ICurrencyRateProvider> StrictRates() =>
    new(MockBehavior.Strict);

    [Fact]
    public async Task GetGroupBalancesAsync_ShouldConvertBalances_WhenCurrencyIsDifferent()
    {
        var context = GetInMemoryDbContext();
        var (groupId, user1, user2) = SeedPizzaGroup(context);

        var rates = StrictRates();
        rates.Setup(r => r.GetRateAsync("USD", "EUR", It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
             .ReturnsAsync(0.9m);
        var service = new BalanceService(context, rates.Object);

        var result = (await service.GetGroupBalancesAsync(groupId, user1, "EUR")).ToList();

        Assert.Equal(45m, result.Single(b => b.UserId == user1).Balance);
        Assert.Equal(-45m, result.Single(b => b.UserId == user2).Balance);
        Assert.All(result, b => Assert.Equal("EUR", b.Currency));
        rates.Verify(r => r.GetRateAsync("USD", "EUR", It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetGroupBalancesAsync_ShouldNotCallProvider_WhenCurrencyIsNotSpecified()
    {
        var context = GetInMemoryDbContext();
        var (groupId, user1, _) = SeedPizzaGroup(context);

        var rates = StrictRates(); // жодних Setup: будь-який виклик провайдера впаде
        var service = new BalanceService(context, rates.Object);

        var result = (await service.GetGroupBalancesAsync(groupId, user1)).ToList();

        Assert.Equal(50m, result.Single(b => b.UserId == user1).Balance);
        Assert.All(result, b => Assert.Equal("USD", b.Currency));
    }

    [Fact]
    public async Task GetGroupBalancesAsync_ShouldNotCallProvider_WhenCurrencyEqualsGroupCurrency()
    {
        var context = GetInMemoryDbContext();
        var (groupId, user1, _) = SeedPizzaGroup(context);

        var rates = StrictRates();
        var service = new BalanceService(context, rates.Object);

        var result = (await service.GetGroupBalancesAsync(groupId, user1, "usd")).ToList();

        Assert.Equal(50m, result.Single(b => b.UserId == user1).Balance);
        Assert.All(result, b => Assert.Equal("USD", b.Currency));
    }

    [Fact]
    public async Task GetGroupBalancesAsync_ShouldThrowBadRequest_WhenCurrencyIsInvalid()
    {
        var context = GetInMemoryDbContext();
        var (groupId, user1, _) = SeedPizzaGroup(context);
        var service = new BalanceService(context, StrictRates().Object);

        await Assert.ThrowsAsync<BadRequestException>(
            () => service.GetGroupBalancesAsync(groupId, user1, "12"));
    }

    [Fact]
    public async Task GetGroupBalancesAsync_ShouldKeepZeroSum_AfterRounding()
    {
        var context = GetInMemoryDbContext();
        var groupId = Guid.NewGuid();
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        var u3 = Guid.NewGuid();

        context.Groups.Add(new Group { Id = groupId, Name = "Trip", Currency = "USD", CreatedById = u1 });
        context.GroupMembers.AddRange(
            new GroupMember { Id = Guid.NewGuid(), GroupId = groupId, UserId = u1, Role = MemberRole.Admin },
            new GroupMember { Id = Guid.NewGuid(), GroupId = groupId, UserId = u2, Role = MemberRole.Member },
            new GroupMember { Id = Guid.NewGuid(), GroupId = groupId, UserId = u3, Role = MemberRole.Member });

        var expenseId = Guid.NewGuid();
        context.Expenses.Add(new Expense
        {
            Id = expenseId,
            GroupId = groupId,
            PaidById = u1,
            CreatedById = u1,
            Amount = 100m,
            Description = "Dinner",
            Currency = "USD",
            Date = DateOnly.FromDateTime(DateTime.UtcNow),
            Splits = new List<ExpenseSplit>
            {
                new() { Id = Guid.NewGuid(), ExpenseId = expenseId, UserId = u1, AmountOwed = 33.34m },
                new() { Id = Guid.NewGuid(), ExpenseId = expenseId, UserId = u2, AmountOwed = 33.33m },
                new() { Id = Guid.NewGuid(), ExpenseId = expenseId, UserId = u3, AmountOwed = 33.33m }
            }
        });
        context.SaveChanges();

        var rates = StrictRates();
        rates.Setup(r => r.GetRateAsync("USD", "EUR", It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
             .ReturnsAsync(0.333333m);
        var service = new BalanceService(context, rates.Object);

        var result = (await service.GetGroupBalancesAsync(groupId, u1, "EUR")).ToList();

        Assert.Equal(0m, result.Sum(b => b.Balance));
    }
}