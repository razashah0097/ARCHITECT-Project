using ArchitectPortal.Domain.Common;

namespace ArchitectPortal.Domain.Entities;

/// <summary>What a customer tells us about themselves. A sign-up and an open account hold the same details.</summary>
public abstract class CustomerDetails
{
    public required string PlotNo { get; set; }
    public required string Block { get; set; }
    public required string Cnic { get; set; }
    public required string CustomerName { get; set; }

    /// <summary>The mobile number that sign-in codes go to.</summary>
    public string? ContactNo { get; set; }
    public string? RegistrationNo { get; set; }

    /// <summary>Son of, wife of or father of.</summary>
    public string? GuardianName { get; set; }
    public string? PhoneNo { get; set; }
    public string? Email { get; set; }
    public Gender? Gender { get; set; }
    public string? Country { get; set; }
    public string? City { get; set; }
    public string? TemporaryAddress { get; set; }
    public string? PermanentAddress { get; set; }

    /// <summary>Empty for a customer who signs in only with plot, block, CNIC and a code.</summary>
    public string? UserName { get; set; }
    public string? PasswordHash { get; set; }
}

public class PortalAccount : CustomerDetails
{
    public int Id { get; set; }
    public AccountSource Source { get; set; } = AccountSource.Payment;
    public bool Blocked { get; set; }

    /// <summary>Signs out existing customer sessions when it changes.</summary>
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
    public bool MustChangePassword { get; set; }
    public int FailedLogins { get; set; }
    public DateTime? LockedUntilUtc { get; set; }
    public DateTime EligibleUtc { get; set; }

    /// <summary>First successful sign-in.</summary>
    public DateTime? ActivatedUtc { get; set; }
    public DateTime? LastLoginUtc { get; set; }
}

/// <summary>A form a visitor filled in. It gives no access: an account opens only when staff approve it.</summary>
public class SignUp : CustomerDetails
{
    public int Id { get; set; }
    public SignUpStatus Status { get; set; } = SignUpStatus.Waiting;
    public DateTime SubmittedUtc { get; set; }
    public string? Remarks { get; set; }
    public string? ReviewedBy { get; set; }
    public DateTime? ReviewedUtc { get; set; }
    public int? PortalAccountId { get; set; }
    public PortalAccount? PortalAccount { get; set; }
    public List<CustomerFile> Files { get; set; } = [];
    public byte[] RowVersion { get; set; } = [];
}

/// <summary>Photo, CNIC and NOC of a person. Request documents are kept in <see cref="StoredFile"/>.</summary>
public class CustomerFile
{
    public int Id { get; set; }
    public CustomerFileKind Kind { get; set; }
    public int? SignUpId { get; set; }
    public int? PortalAccountId { get; set; }
    public PortalAccount? PortalAccount { get; set; }
    public required string OriginalName { get; set; }
    public required string StorageKey { get; set; }
    public required string ContentType { get; set; }
    public long SizeBytes { get; set; }
    public DateTime UploadedUtc { get; set; }
}
