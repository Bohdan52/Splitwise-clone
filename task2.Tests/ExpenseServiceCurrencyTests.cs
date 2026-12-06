using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
using task2.Configuration;
using task2.Data;
using task2.Domain.Entities;
using task2.Domain.Enums;
using task2.Dtos;
using task2.Exceptions;
using task2.Services.Implementations;
using task2.Services.Interfaces;
using Xunit;

namespace task2.Tests;

public class ExpenseServiceCurrencyTests
{
    private static readonly DateOnly Date = new(2026, 11, 27);

    private static SplitwiseDbContext GetInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<SplitwiseDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        return new SplitwiseDbContext(options);
    }

    private static ExpenseService CreateService(
        SplitwiseDbContext context, Mock<ICurrencyRateProvider> rates, string defaultCurrency = "UAH") =>
        new ExpenseService(context, rates.Object, Options.Create(new CurrencyOptions { Default = defaultCurrency }));

    private static Guid SeedGroup(SplitwiseDbContext context, string currency, params Guid[] userIds)
    {
        var groupId = Guid.NewGuid();
        context.Groups.Add(new Group { Id = groupId, Name = "Trip", Currency = currency, CreatedById = userIds[0] });
        foreach (var id in userIds)
            context.GroupMembers.Add(new GroupMember
            { Id = Guid.NewGuid(), GroupId = groupId, UserId = id, Role = MemberRole.Member });
        context.SaveChanges();
        return groupId;
    }

    private static Mock<ICurrencyRateProvider> RatesReturning(decimal rate)
    {
        var rates = new Mock<ICurrencyRateProvider>();
        rates.Setup(r => r.GetRateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(rate);
        return rates;
    }

    private static CreateExpenseRequest Request(
        Guid? groupId, decimal amount, string? currency, Guid payer, SplitType type, List<SplitInputDto> participants) =>
        new CreateExpenseRequest(groupId, "Hotel", amount, currency, null, Date, payer, type, participants);

    private static List<SplitInputDto> Only(Guid user) => new List<SplitInputDto> { new SplitInputDto(user) };

    [Fact]
    public async Task CreateAsync_ConvertsToGroupCurrency_AndStoresOriginalAmountAndRate()
    {
        var context = GetInMemoryDbContext();
        var payer = Guid.NewGuid();
        var groupId = SeedGroup(context, "UAH", payer);
        var rates = RatesReturning(49.4942m);
        var service = CreateService(context, rates);

        var result = await service.CreateAsync(
            Request(groupId, 100m, "EUR", payer, SplitType.Equal, Only(payer)), payer);

        Assert.Equal(4949.42m, result.Amount);
        Assert.Equal("UAH", result.Currency);
        Assert.Equal("UAH", result.GroupCurrency);
        Assert.Equal(100m, result.OriginalAmount);
        Assert.Equal("EUR", result.OriginalCurrency);
        Assert.Equal(49.4942m, result.ExchangeRate);
        Assert.Equal(4949.42m, result.Splits.Sum(s => s.AmountOwed));
        rates.Verify(r => r.GetRateAsync("EUR", "UAH", Date, It.IsAny<CancellationToken>()), Times.Once);

        var saved = await context.Expenses.SingleAsync();
        Assert.Equal(4949.42m, saved.Amount);
        Assert.Equal(100m, saved.OriginalAmount);
        Assert.Equal(49.4942m, saved.ExchangeRate);
    }

    [Fact]
    public async Task CreateAsync_LowercaseCurrency_IsNormalizedToUpperCase()
    {
        var context = GetInMemoryDbContext();
        var payer = Guid.NewGuid();
        var groupId = SeedGroup(context, "UAH", payer);
        var rates = RatesReturning(2m);
        var service = CreateService(context, rates);

        var result = await service.CreateAsync(
            Request(groupId, 10m, "usd", payer, SplitType.Equal, Only(payer)), payer);

        Assert.Equal("USD", result.OriginalCurrency);
        rates.Verify(r => r.GetRateAsync("USD", "UAH", Date, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateAsync_RoundsHalfAwayFromZero_NotToEven()
    {
        var context = GetInMemoryDbContext();
        var payer = Guid.NewGuid();
        var groupId = SeedGroup(context, "UAH", payer);
        var service = CreateService(context, RatesReturning(12.5m));

        var result = await service.CreateAsync(
            Request(groupId, 0.01m, "EUR", payer, SplitType.Equal, Only(payer)), payer);

        Assert.Equal(0.13m, result.Amount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("UAH")]
    [InlineData("uah")]
    public async Task CreateAsync_SameCurrencyAsGroup_DoesNotCallProvider(string? currency)
    {
        var context = GetInMemoryDbContext();
        var payer = Guid.NewGuid();
        var groupId = SeedGroup(context, "UAH", payer);
        var rates = new Mock<ICurrencyRateProvider>(MockBehavior.Strict);
        var service = CreateService(context, rates);

        var result = await service.CreateAsync(
            Request(groupId, 100m, currency, payer, SplitType.Equal, Only(payer)), payer);

        Assert.Equal(100m, result.Amount);
        Assert.Equal(100m, result.OriginalAmount);
        Assert.Equal("UAH", result.OriginalCurrency);
        Assert.Equal(1m, result.ExchangeRate);
        rates.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateAsync_ProviderUnavailable_ThrowsAndSavesNothing()
    {
        var context = GetInMemoryDbContext();
        var payer = Guid.NewGuid();
        var groupId = SeedGroup(context, "UAH", payer);
        var rates = new Mock<ICurrencyRateProvider>();
        rates.Setup(r => r.GetRateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ExternalServiceUnavailableException("NBU is down"));
        var service = CreateService(context, rates);

        var ex = await Assert.ThrowsAsync<ExternalServiceUnavailableException>(() =>
            service.CreateAsync(Request(groupId, 100m, "EUR", payer, SplitType.Equal, Only(payer)), payer));

        Assert.Equal(503, ex.StatusCode);
        Assert.Empty(context.Expenses);
        Assert.Empty(context.ExpenseSplits);
    }

    [Fact]
    public async Task CreateAsync_UnknownCurrency_PropagatesBadRequestAndSavesNothing()
    {
        var context = GetInMemoryDbContext();
        var payer = Guid.NewGuid();
        var groupId = SeedGroup(context, "UAH", payer);
        var rates = new Mock<ICurrencyRateProvider>();
        rates.Setup(r => r.GetRateAsync("XXX", "UAH", Date, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new BadRequestException("Не знайдено курс НБУ для валюти XXX на 2026-11-27."));
        var service = CreateService(context, rates);

        await Assert.ThrowsAsync<BadRequestException>(() =>
            service.CreateAsync(Request(groupId, 100m, "XXX", payer, SplitType.Equal, Only(payer)), payer));

        Assert.Empty(context.Expenses);
    }

    [Fact]
    public async Task CreateAsync_WithoutGroup_UsesDefaultCurrencyFromConfig()
    {
        var context = GetInMemoryDbContext();
        var payer = Guid.NewGuid();
        var rates = RatesReturning(41.5m);
        var service = CreateService(context, rates, defaultCurrency: "UAH");

        var result = await service.CreateAsync(
            Request(null, 10m, "USD", payer, SplitType.Equal, Only(payer)), payer);

        Assert.Equal("UAH", result.Currency);
        Assert.Equal(415m, result.Amount);
        rates.Verify(r => r.GetRateAsync("USD", "UAH", Date, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateAsync_EqualSplit_AfterConversion_SumsToConvertedTotal()
    {
        var context = GetInMemoryDbContext();
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        var u3 = Guid.NewGuid();
        var groupId = SeedGroup(context, "UAH", u1, u2, u3);
        var service = CreateService(context, RatesReturning(40.1234m));

        var result = await service.CreateAsync(
            Request(groupId, 100m, "EUR", u1, SplitType.Equal,
                new List<SplitInputDto> { new SplitInputDto(u1), new SplitInputDto(u2), new SplitInputDto(u3) }), u1);

        Assert.Equal(4012.34m, result.Amount);
        Assert.Equal(result.Amount, result.Splits.Sum(s => s.AmountOwed));
    }

    [Fact]
    public async Task CreateAsync_ExactSplit_RoundingDifferenceGoesToFirstLargestShare()
    {
        var context = GetInMemoryDbContext();
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        var u3 = Guid.NewGuid();
        var groupId = SeedGroup(context, "UAH", u1, u2, u3);
        var service = CreateService(context, RatesReturning(1.5m));

        var result = await service.CreateAsync(
            Request(groupId, 0.15m, "EUR", u1, SplitType.Exact,
                new List<SplitInputDto>
                {
                    new SplitInputDto(u1, Amount: 0.05m),
                    new SplitInputDto(u2, Amount: 0.05m),
                    new SplitInputDto(u3, Amount: 0.05m)
                }), u1);

        Assert.Equal(0.23m, result.Amount);
        Assert.Equal(new[] { 0.07m, 0.08m, 0.08m }, result.Splits.Select(s => s.AmountOwed).ToArray());
        Assert.Equal(result.Amount, result.Splits.Sum(s => s.AmountOwed));
    }

    [Fact]
    public async Task CreateAsync_ExactSplit_DifferenceGoesToLargestShare_NotFirst()
    {
        var context = GetInMemoryDbContext();
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        var u3 = Guid.NewGuid();
        var groupId = SeedGroup(context, "UAH", u1, u2, u3);
        var service = CreateService(context, RatesReturning(1.5m));

        var result = await service.CreateAsync(
            Request(groupId, 0.15m, "EUR", u1, SplitType.Exact,
                new List<SplitInputDto>
                {
                    new SplitInputDto(u1, Amount: 0.01m),
                    new SplitInputDto(u2, Amount: 0.01m),
                    new SplitInputDto(u3, Amount: 0.13m)
                }), u1);

        Assert.Equal(0.23m, result.Amount);
        Assert.Equal(new[] { 0.02m, 0.02m, 0.19m }, result.Splits.Select(s => s.AmountOwed).ToArray());
    }

    [Fact]
    public async Task CreateAsync_ExactSplit_SumMismatchInOriginalCurrency_ThrowsBeforeCallingProvider()
    {
        var context = GetInMemoryDbContext();
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        var groupId = SeedGroup(context, "UAH", u1, u2);
        var rates = new Mock<ICurrencyRateProvider>(MockBehavior.Strict);
        var service = CreateService(context, rates);

        await Assert.ThrowsAsync<BadRequestException>(() =>
            service.CreateAsync(
                Request(groupId, 100m, "EUR", u1, SplitType.Exact,
                    new List<SplitInputDto> { new SplitInputDto(u1, Amount: 40m), new SplitInputDto(u2, Amount: 40m) }), u1));

        rates.VerifyNoOtherCalls();
        Assert.Empty(context.Expenses);
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsOriginalAmountCurrencyAndRate()
    {
        var context = GetInMemoryDbContext();
        var payer = Guid.NewGuid();
        var groupId = SeedGroup(context, "UAH", payer);
        var service = CreateService(context, RatesReturning(49.4942m));
        var created = await service.CreateAsync(
            Request(groupId, 100m, "EUR", payer, SplitType.Equal, Only(payer)), payer);

        var loaded = await service.GetByIdAsync(created.Id, payer);

        Assert.Equal(100m, loaded.OriginalAmount);
        Assert.Equal("EUR", loaded.OriginalCurrency);
        Assert.Equal(49.4942m, loaded.ExchangeRate);
        Assert.Equal("UAH", loaded.GroupCurrency);
    }
}