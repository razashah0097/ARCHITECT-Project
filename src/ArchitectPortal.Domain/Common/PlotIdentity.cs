namespace ArchitectPortal.Domain.Common;

/// <summary>One way of writing plot numbers, blocks and CNICs, so that "35202-1234567-1" and "3520212345671" match.</summary>
public static class PlotIdentity
{
    /// <summary>Only the digits.</summary>
    public static string Cnic(string? value)
    {
        var digits = (value ?? "").Where(char.IsAsciiDigit).ToArray();
        return new string(digits);
    }

    public static string Code(string? value) => (value ?? "").Trim().ToUpperInvariant();

    public static string FormatCnic(string? value)
    {
        var digits = Cnic(value);
        if (digits.Length != 13)
        {
            return value ?? "";
        }

        return $"{digits.Substring(0, 5)}-{digits.Substring(5, 7)}-{digits.Substring(12, 1)}";
    }

    /// <summary>Digits only, with a leading plus if there was one. Null when it cannot be a phone number.</summary>
    public static string? Phone(string? value)
    {
        var phone = new string((value ?? "").Where(c => char.IsAsciiDigit(c) || c == '+').ToArray());
        var plusInTheMiddle = phone.LastIndexOf('+') > 0;
        if (phone.Length < 10 || phone.Length > 16 || plusInTheMiddle)
        {
            return null;
        }

        return phone;
    }

    public static string MaskPhone(string? value)
    {
        var phone = (value ?? "").Trim();
        if (phone.Length < 5)
        {
            return "***";
        }

        var lastThree = phone.Substring(phone.Length - 3);
        return new string('*', phone.Length - 3) + lastThree;
    }
}
