namespace ArchitectPortal.Domain.Common;

/// <summary>The same rules for staff and customers.</summary>
public static class PasswordRules
{
    public const int MaxFailures = 5;
    public const int MinLength = 10;
    public const int MaxLength = 200;
    public static readonly TimeSpan LockTime = TimeSpan.FromMinutes(15);

    public static bool Accepts(string? password)
    {
        if (password == null || password.Length < MinLength || password.Length > MaxLength)
        {
            return false;
        }

        return password.Any(char.IsLetter) && password.Any(char.IsDigit);
    }

    public static void Check(string? password)
    {
        if (!Accepts(password))
        {
            throw new DomainRuleException(Message);
        }
    }

    public static string Message => $"Use a password of at least {MinLength} characters, with letters and numbers.";
}
