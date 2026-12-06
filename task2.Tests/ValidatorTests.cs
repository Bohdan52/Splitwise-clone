using FluentValidation.TestHelper;
using task2.Domain.Enums;
using task2.Dtos;
using task2.Dtos.Auth;
using task2.Validators;
using Xunit;

namespace task2.Tests;

public class AuthValidatorTests
{
    [Fact]
    public void RegisterDto_Should_Have_Error_When_Email_Is_Empty()
    {
        var validator = new RegisterDtoValidator();
        var model = new RegisterDto { Email = "", UserName = "testuser", Password = "Password123!" };

        var result = validator.TestValidate(model);
        result.ShouldHaveValidationErrorFor(x => x.Email);
    }

    [Fact]
    public void RegisterDto_Should_Have_Error_When_UserName_Is_Too_Short()
    {
        var validator = new RegisterDtoValidator();
        // Перевіряємо MinLength(3) для UserName
        var model = new RegisterDto { Email = "test@test.com", UserName = "ab", Password = "Password123!" };

        var result = validator.TestValidate(model);
        result.ShouldHaveValidationErrorFor(x => x.UserName);
    }

    [Fact]
    public void RegisterDto_Should_Have_Error_When_Password_Is_Too_Short()
    {
        var validator = new RegisterDtoValidator();
        // Перевіряємо MinLength(6) для Password
        var model = new RegisterDto { Email = "test@test.com", UserName = "testuser", Password = "123" };

        var result = validator.TestValidate(model);
        result.ShouldHaveValidationErrorFor(x => x.Password);
    }

    [Fact]
    public void RegisterDto_Should_Not_Have_Error_When_Model_Is_Valid()
    {
        var validator = new RegisterDtoValidator();
        var model = new RegisterDto
        {
            Email = "test@test.com",
            UserName = "testuser",
            Password = "ValidPassword123!",
            FullName = "John Doe"
        };

        var result = validator.TestValidate(model);
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void LoginDto_Should_Have_Error_When_UserNameOrEmail_Is_Empty()
    {
        var validator = new LoginDtoValidator();
        var model = new LoginDto { UserNameOrEmail = "", Password = "Password123!" };

        var result = validator.TestValidate(model);
        result.ShouldHaveValidationErrorFor(x => x.UserNameOrEmail);
    }

    [Fact]
    public void LoginDto_Should_Not_Have_Error_When_Model_Is_Valid()
    {
        var validator = new LoginDtoValidator();
        var model = new LoginDto { UserNameOrEmail = "testuser", Password = "Password123!" };

        var result = validator.TestValidate(model);
        result.ShouldNotHaveAnyValidationErrors();
    }
    public class CreateGroupRequestValidatorTests
    {
        private readonly CreateGroupRequestValidator _validator = new();

        [Fact]
        public void Valid_Request_Has_No_Errors()
        {
            var result = _validator.TestValidate(new CreateGroupRequest("Trip", GroupType.Trip, "UAH"));
            result.ShouldNotHaveAnyValidationErrors();
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        public void Empty_Name_Fails(string? name)
        {
            var result = _validator.TestValidate(new CreateGroupRequest(name!, GroupType.Trip, "UAH"));
            result.ShouldHaveValidationErrorFor(x => x.Name);
        }

        [Fact]
        public void Too_Long_Name_Fails()
        {
            var result = _validator.TestValidate(new CreateGroupRequest(new string('a', 101), GroupType.Trip, "UAH"));
            result.ShouldHaveValidationErrorFor(x => x.Name);
        }

        [Fact]
        public void Unknown_Type_Fails()
        {
            var result = _validator.TestValidate(new CreateGroupRequest("Trip", (GroupType)999, "UAH"));
            result.ShouldHaveValidationErrorFor(x => x.Type);
        }

        [Theory]
        [InlineData("")]
        [InlineData("US")]
        [InlineData("USDD")]
        public void Currency_Must_Have_3_Letters(string currency)
        {
            var result = _validator.TestValidate(new CreateGroupRequest("Trip", GroupType.Trip, currency));
            result.ShouldHaveValidationErrorFor(x => x.Currency);
        }
    }

    public class AddGroupMemberRequestValidatorTests
    {
        private readonly AddGroupMemberRequestValidator _validator = new();

        [Fact]
        public void Empty_UserId_Fails()
        {
            var result = _validator.TestValidate(new AddGroupMemberRequest(Guid.Empty));
            result.ShouldHaveValidationErrorFor(x => x.UserId);
        }

        [Fact]
        public void Valid_UserId_Passes()
        {
            var result = _validator.TestValidate(new AddGroupMemberRequest(Guid.NewGuid()));
            result.ShouldNotHaveAnyValidationErrors();
        }
    }

    public class UpdateUserRequestValidatorTests
    {
        private readonly UpdateUserRequestValidator _validator = new();

        [Fact]
        public void Valid_Request_Has_No_Errors()
        {
            var result = _validator.TestValidate(new UpdateUserRequest("a@b.com", "John Doe", "UAH"));
            result.ShouldNotHaveAnyValidationErrors();
        }

        [Theory]
        [InlineData("")]
        [InlineData("not-an-email")]
        public void Invalid_Email_Fails(string email)
        {
            var result = _validator.TestValidate(new UpdateUserRequest(email, "John Doe", "UAH"));
            result.ShouldHaveValidationErrorFor(x => x.Email);
        }

        [Fact]
        public void Empty_FullName_Fails()
        {
            var result = _validator.TestValidate(new UpdateUserRequest("a@b.com", "", "UAH"));
            result.ShouldHaveValidationErrorFor(x => x.FullName);
        }

        [Fact]
        public void Too_Long_FullName_Fails()
        {
            var result = _validator.TestValidate(new UpdateUserRequest("a@b.com", new string('a', 101), "UAH"));
            result.ShouldHaveValidationErrorFor(x => x.FullName);
        }

        [Theory]
        [InlineData("")]
        [InlineData("US")]
        [InlineData("USDD")]
        public void Currency_Must_Have_3_Letters(string currency)
        {
            var result = _validator.TestValidate(new UpdateUserRequest("a@b.com", "John Doe", currency));
            result.ShouldHaveValidationErrorFor(x => x.DefaultCurrency);
        }
    }

    public class CreateExpenseRequestValidatorTests
    {
        private readonly CreateExpenseRequestValidator _validator = new();

        private static CreateExpenseRequest Valid(
            string description = "Dinner",
            decimal amount = 100m,
            string currency = "UAH",
            Guid? paidById = null,
            SplitType splitType = SplitType.Equal,
            List<SplitInputDto>? participants = null) =>
            new(
                null,
                description,
                amount,
                currency,
                null,
                DateOnly.FromDateTime(DateTime.UtcNow),
                paidById ?? Guid.NewGuid(),
                splitType,
                participants ?? [new SplitInputDto(Guid.NewGuid())]);

        [Fact]
        public void Valid_Request_Has_No_Errors()
        {
            _validator.TestValidate(Valid()).ShouldNotHaveAnyValidationErrors();
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        public void Empty_Description_Fails(string? description)
        {
            var result = _validator.TestValidate(Valid(description: description!));
            result.ShouldHaveValidationErrorFor(x => x.Description);
        }

        [Fact]
        public void Too_Long_Description_Fails()
        {
            var result = _validator.TestValidate(Valid(description: new string('a', 256)));
            result.ShouldHaveValidationErrorFor(x => x.Description);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-5)]
        public void Non_Positive_Amount_Fails(int amount)
        {
            var result = _validator.TestValidate(Valid(amount: amount));
            result.ShouldHaveValidationErrorFor(x => x.Amount);
        }

        [Fact]
        public void Amount_With_More_Than_Two_Decimals_Fails()
        {
            var result = _validator.TestValidate(Valid(amount: 10.123m));
            result.ShouldHaveValidationErrorFor(x => x.Amount);
        }

        [Fact]
        public void Amount_With_Two_Decimals_Passes()
        {
            var result = _validator.TestValidate(Valid(amount: 10.12m));
            result.ShouldNotHaveValidationErrorFor(x => x.Amount);
        }

        [Theory]
        [InlineData("")]
        [InlineData("US")]
        [InlineData("USDD")]
        public void Currency_Must_Have_3_Letters(string currency)
        {
            var result = _validator.TestValidate(Valid(currency: currency));
            result.ShouldHaveValidationErrorFor(x => x.Currency);
        }

        [Fact]
        public void Empty_PaidById_Fails()
        {
            var result = _validator.TestValidate(Valid(paidById: Guid.Empty));
            result.ShouldHaveValidationErrorFor(x => x.PaidById);
        }

        [Fact]
        public void Unknown_SplitType_Fails()
        {
            var result = _validator.TestValidate(Valid(splitType: (SplitType)999));
            result.ShouldHaveValidationErrorFor(x => x.SplitType);
        }

        [Fact]
        public void Empty_Participants_Fails()
        {
            var result = _validator.TestValidate(Valid(participants: []));
            result.ShouldHaveValidationErrorFor(x => x.Participants);
        }
    }

    public class CreateSettlementRequestValidatorTests
    {
        private readonly CreateSettlementRequestValidator _validator = new();

        private static CreateSettlementRequest Valid(
            Guid? from = null,
            Guid? to = null,
            decimal amount = 50m,
            string currency = "UAH") =>
            new(
                null,
                from ?? Guid.NewGuid(),
                to ?? Guid.NewGuid(),
                amount,
                currency,
                null,
                DateOnly.FromDateTime(DateTime.UtcNow));

        [Fact]
        public void Valid_Request_Has_No_Errors()
        {
            _validator.TestValidate(Valid()).ShouldNotHaveAnyValidationErrors();
        }

        [Fact]
        public void Empty_FromUserId_Fails()
        {
            var result = _validator.TestValidate(Valid(from: Guid.Empty));
            result.ShouldHaveValidationErrorFor(x => x.FromUserId);
        }

        [Fact]
        public void Empty_ToUserId_Fails()
        {
            var result = _validator.TestValidate(Valid(to: Guid.Empty));
            result.ShouldHaveValidationErrorFor(x => x.ToUserId);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public void Non_Positive_Amount_Fails(int amount)
        {
            var result = _validator.TestValidate(Valid(amount: amount));
            result.ShouldHaveValidationErrorFor(x => x.Amount);
        }

        [Theory]
        [InlineData("")]
        [InlineData("US")]
        [InlineData("USDD")]
        public void Currency_Must_Have_3_Letters(string currency)
        {
            var result = _validator.TestValidate(Valid(currency: currency));
            result.ShouldHaveValidationErrorFor(x => x.Currency);
        }
    }
}