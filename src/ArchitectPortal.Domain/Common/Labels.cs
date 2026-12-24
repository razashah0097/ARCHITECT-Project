using System.Text.RegularExpressions;

namespace ArchitectPortal.Domain.Common;

public static partial class Labels
{
    /// <summary>"AwaitingPayment" becomes "Awaiting payment".</summary>
    public static string Label(this Enum value)
    {
        var words = Capital().Replace(value.ToString(), " $1").TrimStart().ToLowerInvariant();
        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    [GeneratedRegex("([A-Z])")]
    private static partial Regex Capital();
}
