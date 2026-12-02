using LoanDesk.Domain.Loans;
using static LoanDesk.UnitTests.TestData;

namespace LoanDesk.UnitTests.Domain;

public class LoanStatementTests
{
    private static readonly DateOnly LoanStart = new(2025, 1, 1);

    private static readonly InstalmentPosition[] Instalments =
    [
        Position(1, new DateOnly(2025, 2, 1), 495m, 10m, 495m, 10m),
        Position(2, new DateOnly(2025, 3, 1), 505m, 5m, 95m, 5m),
    ];

    private static readonly StatementPayment[] Payments =
    [
        new(1, new DateOnly(2025, 2, 1), 505m, 10m, 495m, 0m, false, "REF-1"),
        new(2, new DateOnly(2025, 3, 10), 100m, 5m, 95m, 0m, false, null),
    ];

    private static LoanStatement Build(DateOnly? from = null, DateOnly? to = null) =>
        LoanStatementBuilder.Build(1_000m, LoanStart, Instalments, Payments, from ?? LoanStart, to ?? new DateOnly(2025, 3, 31));

    [Fact]
    public void Statement_lists_payout_interest_and_payments_with_the_balance_owed()
    {
        var statement = Build();

        Assert.Equal(
            [
                (StatementLineKind.Disbursement, 1_000m, 0m, 1_000m),
                (StatementLineKind.Interest, 10m, 0m, 1_010m),
                (StatementLineKind.Payment, 0m, 505m, 505m),
                (StatementLineKind.Interest, 5m, 0m, 510m),
                (StatementLineKind.Payment, 0m, 100m, 410m),
            ],
            statement.Lines.Select(l => (l.Kind, l.Debit, l.Credit, l.Balance)));
        Assert.Equal((0m, 410m), (statement.OpeningBalance, statement.ClosingBalance));
        Assert.Equal(new StatementTotals(1_000m, 15m, 605m), statement.Totals);
    }

    [Fact]
    public void Interest_is_charged_before_a_payment_on_the_same_day()
    {
        var statement = Build();

        var sameDay = statement.Lines.Where(l => l.Date == new DateOnly(2025, 2, 1)).Select(l => l.Kind);

        Assert.Equal([StatementLineKind.Interest, StatementLineKind.Payment], sameDay);
    }

    [Fact]
    public void Lines_before_the_start_of_the_range_make_up_the_opening_balance()
    {
        var statement = Build(from: new DateOnly(2025, 2, 15));

        Assert.Equal(505m, statement.OpeningBalance);
        Assert.Equal([StatementLineKind.Interest, StatementLineKind.Payment], statement.Lines.Select(l => l.Kind));
        Assert.Equal(new StatementTotals(0m, 5m, 100m), statement.Totals);
        Assert.Equal(410m, statement.ClosingBalance);
    }

    [Fact]
    public void Nothing_after_the_end_of_the_range_is_included()
    {
        var statement = Build(to: new DateOnly(2025, 2, 20));

        Assert.Equal(3, statement.Lines.Count);
        Assert.Equal(505m, statement.ClosingBalance);
    }

    [Fact]
    public void Instalments_without_interest_add_no_line()
    {
        var statement = LoanStatementBuilder.Build(
            600m,
            LoanStart,
            [Position(1, new DateOnly(2025, 2, 1), 600m, 0m)],
            [],
            LoanStart,
            new DateOnly(2025, 3, 1));

        Assert.Equal(StatementLineKind.Disbursement, Assert.Single(statement.Lines).Kind);
    }

    [Fact]
    public void Lines_refer_to_their_instalment_or_payment()
    {
        var statement = Build();

        Assert.Equal([null, 1, null, 2, null], statement.Lines.Select(l => l.InstalmentNumber));
        Assert.Equal([null, null, 1, null, 2], statement.Lines.Select(l => l.PaymentId));
    }

    [Fact]
    public void Payment_description_shows_the_split()
    {
        Assert.Equal("Payment REF-1 (interest 10.00, capital 495.00)", Build().Lines[2].Description);
        Assert.Equal("Interest on instalment 2", Build().Lines[3].Description);
    }

    [Fact]
    public void Settlement_and_overpayment_are_described()
    {
        var settlement = new StatementPayment(3, LoanStart, 300m, 3m, 297m, 0m, true, "S-1");
        var overpayment = new StatementPayment(4, LoanStart, 700m, 10m, 90m, 600m, false, null);

        Assert.Equal("Early settlement S-1 (interest 3.00, capital 297.00)", LoanStatementBuilder.Describe(settlement));
        Assert.Equal("Payment (interest 10.00, capital 90.00, overpayment 600.00)", LoanStatementBuilder.Describe(overpayment));
    }

    [Fact]
    public void Range_must_not_end_before_it_starts()
    {
        Assert.Throws<ArgumentException>(() => Build(from: new DateOnly(2025, 3, 1), to: new DateOnly(2025, 2, 1)));
    }
}
