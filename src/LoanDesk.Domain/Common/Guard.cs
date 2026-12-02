namespace LoanDesk.Domain.Common;

public static class Guard
{
    public static string Text(string? value, string field, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new BusinessRuleException("required", $"{field} is required.");
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new BusinessRuleException("too_long", $"{field} must be at most {maxLength} characters.");
        }

        return trimmed;
    }

    public static string? OptionalText(string? value, string field, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : Text(value, field, maxLength);

    public static decimal PositiveAmount(decimal value, string field)
    {
        if (value <= 0m)
        {
            throw new BusinessRuleException("invalid_amount", $"{field} must be greater than zero.");
        }

        if (!Money.HasValidScale(value))
        {
            throw new BusinessRuleException("invalid_amount", $"{field} can have at most {Money.Decimals} decimals.");
        }

        return value;
    }
}
