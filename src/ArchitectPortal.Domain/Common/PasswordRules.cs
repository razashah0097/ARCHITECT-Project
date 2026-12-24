namespace ArchitectPortal.Domain.Common;

/// <summary>The same rules for staff and customers.</summary>
public static class PasswordRules
{
    public const int MaxFailures = 5;
    public const int MinLength = 10;
    public static readonly TimeSpan LockTime = TimeSpan.FromMinutes(15);

    public static bool Accepts(string? p) => p is { Length: >= MinLength and <= 200 } && p.Any(char.IsLetter) && p.Any(char.IsDigit);

    public static void Check(string? p)
    {
        if (!Accepts(p)) throw new DomainRuleException(Message);
    }

    public static string Message => $"Use a password of at least {MinLength} characters, with letters and numbers.";
}
