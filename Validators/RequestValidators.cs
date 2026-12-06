using FluentValidation;
using task2.Dtos;
using task2.Domain;

namespace task2.Validators;

public class CreateGroupRequestValidator : AbstractValidator<CreateGroupRequest>
{
    public CreateGroupRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.Currency).NotEmpty()
    .Must(c => CurrencyCode.IsValid(c))
    .WithMessage("Currency must be a 3-letter ISO 4217 code (e.g. UAH).");
    }
}

public class AddGroupMemberRequestValidator : AbstractValidator<AddGroupMemberRequest>
{
    public AddGroupMemberRequestValidator() => RuleFor(x => x.UserId).NotEmpty();
}

public class UpdateUserRequestValidator : AbstractValidator<UpdateUserRequest>
{
    public UpdateUserRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.DefaultCurrency).NotEmpty().Length(3);
    }
}

public class CreateExpenseRequestValidator : AbstractValidator<CreateExpenseRequest>
{
    public CreateExpenseRequestValidator()
    {
        RuleFor(x => x.Description).NotEmpty().MaximumLength(255);
        RuleFor(x => x.Amount).GreaterThan(0);
        RuleFor(x => x.Currency)
            .Must(c => CurrencyCode.IsValid(c))
            .When(x => x.Currency is not null)
            .WithMessage("Currency must be a 3-letter ISO 4217 code (e.g. EUR).");
        RuleFor(x => x.Date)
            .NotEqual(default(DateOnly))
            .WithMessage("Date is required.");
        RuleFor(x => x.PaidById).NotEmpty();
        RuleFor(x => x.SplitType).IsInEnum();
        RuleFor(x => x.Participants).NotEmpty();
        RuleFor(x => x.Amount)
            .GreaterThan(0)
            .Must(a => decimal.Round(a, 2) == a).WithMessage("The amount can have no more than 2 decimal places .");
    }
}

public class CreateSettlementRequestValidator : AbstractValidator<CreateSettlementRequest>
{
    public CreateSettlementRequestValidator()
    {
        RuleFor(x => x.FromUserId).NotEmpty();
        RuleFor(x => x.ToUserId).NotEmpty();
        RuleFor(x => x.Amount).GreaterThan(0);
        RuleFor(x => x.Currency).NotEmpty().Length(3);
    }
}