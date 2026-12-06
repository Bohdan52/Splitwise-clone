using FluentValidation.TestHelper;
using task2.Domain.Enums;
using task2.Dtos;
using task2.Validators;
using Xunit;

namespace task2.Tests;

public class CurrencyValidatorTests
{
    private static CreateExpenseRequest Expense(string? currency, DateOnly? date = null) =>
        new(
            GroupId: Guid.NewGuid(),
            Description: "Hotel",
            Amount: 100m,
            Currency: currency,
            Category: null,
            Date: date ?? new DateOnly(2026, 11, 27),
            PaidById: Guid.NewGuid(),
            SplitType: SplitType.Equal,
            Participants: new List<SplitInputDto> { new(Guid.NewGuid()) });

    [Theory]
    [InlineData("UAH")]
    [InlineData("uah")]
    [InlineData("Eur")]
    public void CreateGroup_ValidCurrency_HasNoError(string currency)
    {
        var result = new CreateGroupRequestValidator().TestValidate(
            new CreateGroupRequest("Trip", GroupType.Trip, currency));
        result.ShouldNotHaveValidationErrorFor(x => x.Currency);
    }

    [Theory]
    [InlineData("")]
    [InlineData("UA")]
    [InlineData("UAHH")]
    [InlineData("U4H")]
    [InlineData("гривня")]
    [InlineData("грн")]
    [InlineData(" UA")]
    public void CreateGroup_InvalidCurrency_HasError(string currency)
    {
        var result = new CreateGroupRequestValidator().TestValidate(
            new CreateGroupRequest("Trip", GroupType.Trip, currency));
        result.ShouldHaveValidationErrorFor(x => x.Currency);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("EUR")]
    [InlineData("eur")]
    public void CreateExpense_CurrencyIsOptional_AndValidCodesPass(string? currency)
    {
        var result = new CreateExpenseRequestValidator().TestValidate(Expense(currency));
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Theory]
    [InlineData("")]
    [InlineData("EU")]
    [InlineData("EURO")]
    [InlineData("12A")]
    [InlineData("євро")]
    public void CreateExpense_InvalidCurrency_HasError(string currency)
    {
        var result = new CreateExpenseRequestValidator().TestValidate(Expense(currency));
        result.ShouldHaveValidationErrorFor(x => x.Currency);
    }

    [Fact]
    public void CreateExpense_DefaultDate_HasError()
    {
        var result = new CreateExpenseRequestValidator().TestValidate(Expense("EUR", default(DateOnly)));
        result.ShouldHaveValidationErrorFor(x => x.Date);
    }
}