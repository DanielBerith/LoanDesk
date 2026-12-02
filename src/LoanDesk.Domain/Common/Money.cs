using System.Globalization;

namespace LoanDesk.Domain.Common;

/// <summary>Amounts are in one currency with two decimals; every calculated amount is rounded half away from zero.</summary>
public static class Money
{
    public const int Decimals = 2;

    public static decimal Round(decimal amount) => decimal.Round(amount, Decimals, MidpointRounding.AwayFromZero);

    public static bool HasValidScale(decimal amount) => decimal.Round(amount, Decimals) == amount;

    public static string Format(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}
