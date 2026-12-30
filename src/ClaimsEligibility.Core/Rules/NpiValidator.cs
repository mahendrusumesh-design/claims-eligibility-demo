namespace ClaimsEligibility.Core.Rules;

/// <summary>
/// Validates a US National Provider Identifier: 10 digits whose last digit is a Luhn check digit,
/// calculated with the "80840" health-industry prefix (as defined by CMS).
/// </summary>
public static class NpiValidator
{
    public static bool IsValid(string? npi)
    {
        if (npi is null || npi.Length != 10 || !npi.All(char.IsAsciiDigit)) return false;

        // Luhn over the first 9 digits, doubling every other digit starting from the rightmost.
        var sum = 24; // Constant for the 80840 prefix.
        for (var i = 8; i >= 0; i--)
        {
            var d = npi[i] - '0';
            if ((8 - i) % 2 == 0)
            {
                d *= 2;
                if (d > 9) d -= 9;
            }
            sum += d;
        }
        var check = (10 - sum % 10) % 10;
        return check == npi[9] - '0';
    }
}
