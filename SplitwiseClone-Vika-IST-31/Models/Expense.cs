namespace SplitwiseClone.Models;

public class Expense
{
    public int Id { get; set; }

    public string Description { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    public decimal OriginalAmount { get; set; }

    public string OriginalCurrency { get; set; } = "UAH";

    public decimal ExchangeRate { get; set; } = 1m;

    public DateTime Date { get; set; } = DateTime.UtcNow;

    public bool IsPayment { get; set; }

    public int? GroupId { get; set; }

    public Group? Group { get; set; }

    public string? ReceiptKey { get; set; }

    public string? ReceiptContentType { get; set; }

    public string? ReceiptFileName { get; set; }

    public bool HasReceipt => !string.IsNullOrEmpty(ReceiptKey);

    public ICollection<ExpenseParticipant> Participants { get; set; } = new List<ExpenseParticipant>();
}