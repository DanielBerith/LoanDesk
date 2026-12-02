using LoanDesk.Application.Common;
using LoanDesk.Domain.Common;
using LoanDesk.Domain.Loans;

namespace LoanDesk.Application.Payments;

public static class PaymentValidator
{
    public const decimal MaxAmount = 100_000_000m;

    /// <summary>How far ahead a settlement can be quoted.</summary>
    public const int MaxQuoteDaysAhead = 90;

    public static ValidationResult Validate(RecordPaymentRequest request) => new ValidationBuilder()
        .Required(request.Amount, "amount")
        .Decimal(request.Amount, "amount", 0m, MaxAmount, Money.Decimals)
        .Date(request.PaymentDate, "paymentDate")
        .Optional(request.Reference, "reference", Payment.ReferenceMaxLength)
        .Defined(request.OverpaymentOption, "overpaymentOption")
        .Build();

    public static ValidationResult Validate(PaymentQuery query) => new ValidationBuilder()
        .DateRange(query.From, query.To, "to", "from")
        .Paging(query)
        .Build();

    public static ValidationResult Validate(SettlementQuoteQuery query, DateOnly today)
    {
        var latest = today.AddDays(MaxQuoteDaysAhead);
        return new ValidationBuilder()
            .Must(query.AsOf is null || (query.AsOf >= today && query.AsOf <= latest), "asOf", $"Must be between {today:yyyy-MM-dd} and {latest:yyyy-MM-dd}.")
            .Build();
    }

    public static ValidationResult Validate(StatementQuery query, DateOnly today) => new ValidationBuilder()
        .Date(query.From, "from")
        .Must(query.To is null || query.To <= today, "to", $"Must be on or before {today:yyyy-MM-dd}.")
        .DateRange(query.From, query.To, "to", "from")
        .Build();
}
