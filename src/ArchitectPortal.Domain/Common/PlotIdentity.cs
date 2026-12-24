namespace ArchitectPortal.Domain.Common;

/// <summary>One way of writing plot numbers, blocks and CNICs, so that "35202-1234567-1" and "3520212345671" match.</summary>
public static class PlotIdentity
{
    public static string Cnic(string? value) => new((value ?? "").Where(char.IsAsciiDigit).ToArray());

    public static string Code(string? value) => (value ?? "").Trim().ToUpperInvariant();

    public static string FormatCnic(string? value)
    {
        var d = Cnic(value);
        return d.Length == 13 ? $"{d[..5]}-{d[5..12]}-{d[12]}" : value ?? "";
    }

    /// <summary>Digits only, with a leading plus if there was one. Null when it cannot be a phone number.</summary>
    public static string? Phone(string? value)
    {
        var v = new string((value ?? "").Where(c => char.IsAsciiDigit(c) || c == '+').ToArray());
        return v.Length is < 10 or > 16 || v.LastIndexOf('+') > 0 ? null : v;
    }

    public static string MaskPhone(string? value)
    {
        var v = (value ?? "").Trim();
        return v.Length < 5 ? "***" : new string('*', v.Length - 3) + v[^3..];
    }
}
