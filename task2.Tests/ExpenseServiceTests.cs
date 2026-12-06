using Microsoft.EntityFrameworkCore;
using task2.Data;
using task2.Domain.Entities;
using task2.Domain.Enums;
using task2.Dtos;
using task2.Services.Implementations;
using Xunit;
using task2.Exceptions;
using Microsoft.Extensions.Options;
using Moq;
using task2.Configuration;
using task2.Services.Interfaces;

namespace task2.Tests;

public class ExpenseServiceTests
{
    private SplitwiseDbContext GetInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<SplitwiseDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        return new SplitwiseDbContext(options);
    }

    // Сервіс бере валюту з групи, тож сама група має існувати (валюта "USD").
    private static void SeedMembers(SplitwiseDbContext context, Guid groupId, params Guid[] userIds)
    {
        context.Groups.Add(new Group { Id = groupId, Name = "Test group", Currency = "USD", CreatedById = Guid.NewGuid() });
        foreach (var id in userIds)
            context.GroupMembers.Add(new GroupMember
            { Id = Guid.NewGuid(), GroupId = groupId, UserId = id, Role = MemberRole.Member });
        context.SaveChanges();
    }

    // Усі ці тести працюють у валюті "USD" і створюють витрати в тій самій валюті,
    // тож провайдер курсів (Strict-мок без налаштувань) не має викликатись.
    private static ExpenseService CreateService(SplitwiseDbContext context)
    {
        var rates = new Mock<ICurrencyRateProvider>(MockBehavior.Strict);
        return new ExpenseService(context, rates.Object, Options.Create(new CurrencyOptions { Default = "USD" }));
    }

    [Fact]
    public async Task CreateAsync_EqualSplit_ShouldDivideAmountEqually()
    {
        var context = GetInMemoryDbContext();
        var service = CreateService(context);
        var groupId = Guid.NewGuid();
        var payer = Guid.NewGuid();
        var user2Id = Guid.NewGuid();
        SeedMembers(context, groupId, payer, user2Id);

        var request = new CreateExpenseRequest(
            GroupId: groupId,
            Description: "Pizza",
            Amount: 100, Currency: "USD", Category: "Food",
            Date: DateOnly.FromDateTime(DateTime.UtcNow),
            PaidById: payer, SplitType: SplitType.Equal,
            Participants: new List<SplitInputDto> { new SplitInputDto(payer), new SplitInputDto(user2Id) }
        );

        var result = await service.CreateAsync(request, payer);

        Assert.NotNull(result);
        Assert.Equal(2, result.Splits.Count);
        Assert.Equal(50, result.Splits[0].AmountOwed);
    }

    [Fact]
    public async Task CreateAsync_PercentageSplit_ShouldCalculateCorrectly()
    {
        var context = GetInMemoryDbContext();
        var service = CreateService(context);
        var currentUserId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var user2Id = Guid.NewGuid();
        var payer = Guid.NewGuid();
        SeedMembers(context, groupId, payer, user2Id);

        var request = new CreateExpenseRequest(
            GroupId: groupId, Description: "Party", Amount: 200, Currency: "USD", Category: "Fun",
            Date: DateOnly.FromDateTime(DateTime.UtcNow), PaidById: payer, SplitType: SplitType.Percentage,
            Participants: new List<SplitInputDto>
            {
                new SplitInputDto(payer, Percent: 20),
                new SplitInputDto(user2Id, Percent: 80)
            }
        );

        var result = await service.CreateAsync(request, payer);

        Assert.Equal(40, result.Splits[0].AmountOwed);
        Assert.Equal(160, result.Splits[1].AmountOwed);
    }

    [Fact]
    public async Task GetByIdAsync_ShouldThrow_WhenExpenseNotFound()
    {
        var context = GetInMemoryDbContext();
        var service = CreateService(context);

        await Assert.ThrowsAsync<NotFoundException>(() => service.GetByIdAsync(Guid.NewGuid(), Guid.NewGuid()));
    }

    [Fact]
    public async Task DeleteAsync_ShouldDelete_WhenUserIsCreator()
    {
        var context = GetInMemoryDbContext();
        var service = CreateService(context);
        var userId = Guid.NewGuid();
        var expenseId = Guid.NewGuid();

        context.Expenses.Add(new Expense
        {
            Id = expenseId,
            CreatedById = userId,
            PaidById = userId,
            Amount = 10,
            Description = "Test",
            Currency = "USD",
            Date = DateOnly.FromDateTime(DateTime.Now),
            CreatedAt = DateTime.Now,
            SplitType = SplitType.Equal
        });
        await context.SaveChangesAsync();

        await service.DeleteAsync(expenseId, userId);

        var deleted = await context.Expenses.FindAsync(expenseId);
        Assert.Null(deleted);
    }

    [Fact]
    public async Task DeleteAsync_ShouldThrow_WhenUserIsNotCreator()
    {
        var context = GetInMemoryDbContext();
        var service = CreateService(context);

        context.Expenses.Add(new Expense
        {
            Id = Guid.NewGuid(),
            CreatedById = Guid.NewGuid(),
            PaidById = Guid.NewGuid(),
            Amount = 10,
            Description = "Test",
            Currency = "USD",
            Date = DateOnly.FromDateTime(DateTime.Now),
            CreatedAt = DateTime.Now,
            SplitType = SplitType.Equal
        });
        await context.SaveChangesAsync();

        var randomUserId = Guid.NewGuid();
        var expenseId = context.Expenses.First().Id;

        await Assert.ThrowsAsync<ForbiddenException>(() => service.DeleteAsync(expenseId, randomUserId));
    }
    [Fact]
    public async Task GetByGroupIdAsync_ShouldThrow_WhenUserIsNotMember()
    {
        var service = CreateService(GetInMemoryDbContext());

        await Assert.ThrowsAsync<ForbiddenException>(
            () => service.GetByGroupIdAsync(Guid.NewGuid(), Guid.NewGuid()));
    }

    [Fact]
    public async Task CreateAsync_ShouldThrow_WhenParticipantIsNotInGroup()
    {
        var context = GetInMemoryDbContext();
        var service = CreateService(context);
        var groupId = Guid.NewGuid();
        var payer = Guid.NewGuid();
        SeedMembers(context, groupId, payer);

        var request = new CreateExpenseRequest(
            groupId, "Pizza", 100, "USD", null, DateOnly.FromDateTime(DateTime.UtcNow),
            payer, SplitType.Equal,
            new List<SplitInputDto> { new(payer), new(Guid.NewGuid()) });

        await Assert.ThrowsAsync<BadRequestException>(() => service.CreateAsync(request, payer));
    }
    [Fact]
    public async Task CreateAsync_EqualSplit_ShouldNotLoseCents()
    {
        var context = GetInMemoryDbContext();
        var service = CreateService(context);

        var groupId = Guid.NewGuid();
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        var u3 = Guid.NewGuid();
        SeedMembers(context, groupId, u1, u2, u3);

        var request = new CreateExpenseRequest(
            GroupId: groupId, Description: "Taxi", Amount: 100, Currency: "USD", Category: null,
            Date: DateOnly.FromDateTime(DateTime.UtcNow), PaidById: u1, SplitType: SplitType.Equal,
            Participants: new List<SplitInputDto> { new(u1), new(u2), new(u3) });

        var result = await service.CreateAsync(request, u1);

        Assert.Equal(100m, result.Splits.Sum(s => s.AmountOwed));
    }

    [Fact]
    public async Task CreateAsync_ExactSplit_ShouldThrow_WhenAmountsDoNotMatchTotal()
    {
        var context = GetInMemoryDbContext();
        var service = CreateService(context);

        var groupId = Guid.NewGuid();
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        SeedMembers(context, groupId, u1, u2);

        var request = new CreateExpenseRequest(
            GroupId: groupId, Description: "Dinner", Amount: 100, Currency: "USD", Category: null,
            Date: DateOnly.FromDateTime(DateTime.UtcNow), PaidById: u1, SplitType: SplitType.Exact,
            Participants: new List<SplitInputDto> { new(u1, Amount: 40), new(u2, Amount: 40) });

        await Assert.ThrowsAsync<BadRequestException>(() => service.CreateAsync(request, u1));
    }

    [Fact]
    public async Task CreateAsync_PercentageSplit_ShouldThrow_WhenPercentsDoNotSumTo100()
    {
        var context = GetInMemoryDbContext();
        var service = CreateService(context);

        var groupId = Guid.NewGuid();
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        SeedMembers(context, groupId, u1, u2);

        var request = new CreateExpenseRequest(
            GroupId: groupId, Description: "Party", Amount: 200, Currency: "USD", Category: null,
            Date: DateOnly.FromDateTime(DateTime.UtcNow), PaidById: u1, SplitType: SplitType.Percentage,
            Participants: new List<SplitInputDto> { new(u1, Percent: 30), new(u2, Percent: 30) });

        await Assert.ThrowsAsync<BadRequestException>(() => service.CreateAsync(request, u1));
    }
    private static CreateExpenseRequest MakeRequest(
    Guid? groupId, Guid payer, SplitType type, decimal amount, params SplitInputDto[] participants) =>
    new(groupId, "Test", amount, "USD", null, DateOnly.FromDateTime(DateTime.UtcNow),
        payer, type, participants.ToList());

    [Fact]
    public async Task CreateAsync_ExactSplit_ShouldSaveGivenAmounts()
    {
        var context = GetInMemoryDbContext();
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        SeedMembers(context, groupId, u1, u2);

        var result = await CreateService(context).CreateAsync(
            MakeRequest(groupId, u1, SplitType.Exact, 100, new SplitInputDto(u1, Amount: 60), new SplitInputDto(u2, Amount: 40)), u1);

        Assert.Equal(60m, result.Splits[0].AmountOwed);
        Assert.Equal(40m, result.Splits[1].AmountOwed);
    }

    [Fact]
    public async Task CreateAsync_SharesSplit_ShouldDivideByShares()
    {
        var context = GetInMemoryDbContext();
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        SeedMembers(context, groupId, u1, u2);

        var result = await CreateService(context).CreateAsync(
            MakeRequest(groupId, u1, SplitType.Shares, 100, new SplitInputDto(u1, Shares: 1), new SplitInputDto(u2, Shares: 3)), u1);

        Assert.Equal(25m, result.Splits[0].AmountOwed);
        Assert.Equal(75m, result.Splits[1].AmountOwed);
    }

    [Fact]
    public async Task CreateAsync_SharesSplit_ShouldThrow_WhenSharesAreNotPositive()
    {
        var context = GetInMemoryDbContext();
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        SeedMembers(context, groupId, u1, u2);

        await Assert.ThrowsAsync<BadRequestException>(() => CreateService(context).CreateAsync(
            MakeRequest(groupId, u1, SplitType.Shares, 100, new SplitInputDto(u1, Shares: 0), new SplitInputDto(u2, Shares: 1)), u1));
    }

    [Fact]
    public async Task CreateAsync_PercentageSplit_ShouldThrow_WhenPercentIsZero()
    {
        var context = GetInMemoryDbContext();
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        SeedMembers(context, groupId, u1, u2);

        await Assert.ThrowsAsync<BadRequestException>(() => CreateService(context).CreateAsync(
            MakeRequest(groupId, u1, SplitType.Percentage, 100, new SplitInputDto(u1, Percent: 0), new SplitInputDto(u2, Percent: 100)), u1));
    }

    [Fact]
    public async Task CreateAsync_ExactSplit_ShouldThrow_WhenAmountIsNegative()
    {
        var context = GetInMemoryDbContext();
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        SeedMembers(context, groupId, u1, u2);

        await Assert.ThrowsAsync<BadRequestException>(() => CreateService(context).CreateAsync(
            MakeRequest(groupId, u1, SplitType.Exact, 100, new SplitInputDto(u1, Amount: 120), new SplitInputDto(u2, Amount: -20)), u1));
    }

    [Fact]
    public async Task CreateAsync_ShouldThrow_WhenSplitTypeIsUnknown()
    {
        var context = GetInMemoryDbContext();
        var u1 = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        SeedMembers(context, groupId, u1);

        await Assert.ThrowsAsync<BadRequestException>(() => CreateService(context).CreateAsync(
            MakeRequest(groupId, u1, (SplitType)99, 100, new SplitInputDto(u1)), u1));
    }

    [Fact]
    public async Task CreateAsync_ShouldThrowForbidden_WhenUserIsNotInvolvedInPersonalExpense()
    {
        var context = GetInMemoryDbContext();
        var payer = Guid.NewGuid();
        var currentUser = Guid.NewGuid();

        await Assert.ThrowsAsync<ForbiddenException>(() => CreateService(context).CreateAsync(
            MakeRequest(null, payer, SplitType.Equal, 100, new SplitInputDto(payer)), currentUser));
    }

    [Fact]
    public async Task CreateAsync_ShouldCreatePersonalExpense_WhenUserIsPayer()
    {
        var context = GetInMemoryDbContext();
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();

        var result = await CreateService(context).CreateAsync(
            MakeRequest(null, u1, SplitType.Equal, 100, new SplitInputDto(u1), new SplitInputDto(u2)), u1);

        Assert.Null(result.GroupId);
        Assert.Equal(2, result.Splits.Count);
    }

    [Fact]
    public async Task GetByIdAsync_ShouldReturnExpense_WhenUserIsGroupMember()
    {
        var context = GetInMemoryDbContext();
        var u1 = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        SeedMembers(context, groupId, u1);
        var service = CreateService(context);
        var created = await service.CreateAsync(MakeRequest(groupId, u1, SplitType.Equal, 50, new SplitInputDto(u1)), u1);

        var result = await service.GetByIdAsync(created.Id, u1);

        Assert.Equal(created.Id, result.Id);
    }

    [Fact]
    public async Task GetByIdAsync_ShouldThrowForbidden_WhenUserIsNotGroupMember()
    {
        var context = GetInMemoryDbContext();
        var u1 = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        SeedMembers(context, groupId, u1);
        var service = CreateService(context);
        var created = await service.CreateAsync(MakeRequest(groupId, u1, SplitType.Equal, 50, new SplitInputDto(u1)), u1);

        await Assert.ThrowsAsync<ForbiddenException>(() => service.GetByIdAsync(created.Id, Guid.NewGuid()));
    }

    [Fact]
    public async Task GetByIdAsync_ShouldThrowForbidden_WhenPersonalExpenseIsNotYours()
    {
        var context = GetInMemoryDbContext();
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        var service = CreateService(context);
        var created = await service.CreateAsync(MakeRequest(null, u1, SplitType.Equal, 50, new SplitInputDto(u1), new SplitInputDto(u2)), u1);

        await Assert.ThrowsAsync<ForbiddenException>(() => service.GetByIdAsync(created.Id, Guid.NewGuid()));
    }

    [Fact]
    public async Task GetByIdAsync_ShouldReturnPersonalExpense_ForParticipant()
    {
        var context = GetInMemoryDbContext();
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        var service = CreateService(context);
        var created = await service.CreateAsync(MakeRequest(null, u1, SplitType.Equal, 50, new SplitInputDto(u1), new SplitInputDto(u2)), u1);

        var result = await service.GetByIdAsync(created.Id, u2);

        Assert.Equal(created.Id, result.Id);
    }

    [Fact]
    public async Task GetByGroupIdAsync_ShouldReturnGroupExpenses_ForMember()
    {
        var context = GetInMemoryDbContext();
        var u1 = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        SeedMembers(context, groupId, u1);
        var service = CreateService(context);
        await service.CreateAsync(MakeRequest(groupId, u1, SplitType.Equal, 50, new SplitInputDto(u1)), u1);

        var result = (await service.GetByGroupIdAsync(groupId, u1)).ToList();

        Assert.Single(result);
    }

    [Fact]
    public async Task GetAllAsync_ShouldReturnOnlyUsersExpenses()
    {
        var context = GetInMemoryDbContext();
        var u1 = Guid.NewGuid();
        var service = CreateService(context);
        await service.CreateAsync(MakeRequest(null, u1, SplitType.Equal, 50, new SplitInputDto(u1)), u1);

        Assert.Single(await service.GetAllAsync(u1));
        Assert.Empty(await service.GetAllAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task DeleteAsync_ShouldThrowNotFound_WhenExpenseDoesNotExist()
    {
        await Assert.ThrowsAsync<NotFoundException>(() =>
            CreateService(GetInMemoryDbContext()).DeleteAsync(Guid.NewGuid(), Guid.NewGuid()));
    }

}