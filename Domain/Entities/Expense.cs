using System.Xml.Linq;
using task2.Domain.Enums;

namespace task2.Domain.Entities;

public class Expense
{
    public Guid Id { get; set; }
    public Guid? GroupId { get; set; }
    public Group? Group { get; set; }
    public string Description { get; set; } = null!;
    /// Сума у валюті групи; саме її сумує BalanceService.
    public decimal Amount { get; set; }
    /// Валюта групи, у якій виражено Amount.
    public string Currency { get; set; } = "USD";
    /// Сума так, як її ввів користувач.
    public decimal OriginalAmount { get; set; }
    public string OriginalCurrency { get; set; } = "USD";
    /// Скільки одиниць валюти групи за 1 одиницю початкової. Фіксується при створенні.
    public decimal ExchangeRate { get; set; } = 1m;
    public string? Category { get; set; }
    public DateOnly Date { get; set; }
    public Guid PaidById { get; set; }
    public User PaidBy { get; set; } = null!;
    public Guid CreatedById { get; set; }
    public User CreatedBy { get; set; } = null!;
    public string? ReceiptKey { get; set; }
    public string? ReceiptContentType { get; set; }
    public string? ReceiptFileName { get; set; }
    public SplitType SplitType { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }

    public ICollection<ExpenseSplit> Splits { get; set; } = new List<ExpenseSplit>();
    public ICollection<Comment> Comments { get; set; } = new List<Comment>();
}