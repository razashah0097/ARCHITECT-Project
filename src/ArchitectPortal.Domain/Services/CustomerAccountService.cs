using System.Net.Mail;
using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArchitectPortal.Domain.Services;

/// <summary>The sign-up form as typed.</summary>
public class CustomerForm
{
    public string? PlotNo { get; set; }
    public string? Block { get; set; }
    public string? Cnic { get; set; }
    public string? RegistrationNo { get; set; }
    public string? FullName { get; set; }
    public string? GuardianName { get; set; }
    public string? MobileNo { get; set; }
    public string? PhoneNo { get; set; }
    public string? Email { get; set; }
    public Gender? Gender { get; set; }
    public string? Country { get; set; } = "Pakistan";
    public string? City { get; set; }
    public string? TemporaryAddress { get; set; }
    public string? PermanentAddress { get; set; }
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string? ConfirmPassword { get; set; }
}

/// <summary>Either an account to sign in, or a message for someone who proved who they are but may not enter yet.</summary>
public record PasswordSignIn(PortalAccount? Account, string? Message);

/// <summary>Customer accounts made by staff or by the customers themselves, and signing in with a user name.</summary>
public class CustomerAccountService(
    IPortalDb db, IPlotDirectory plots, FileService files, PortalAccessService access, NotificationService notify,
    ISmsSender sms, PortalClock clock, ICurrentUser user, IOptions<PortalOptions> options, ILogger<CustomerAccountService> log)
{
    private static readonly PasswordHasher<CustomerDetails> Hasher = new();
    private static readonly string DummyHash = Hasher.HashPassword(null!, "not-a-real-password");

    // ---- Customers sign up themselves ----

    /// <summary>
    /// Keeps the form for staff to check. It never says whether the plot details are right, so the form cannot be
    /// used to find out who owns a plot.
    /// </summary>
    public async Task<SignUp> SignUpAsync(CustomerForm f, UploadedFile? photo, UploadedFile? cnicCopy, UploadedFile? noc, CancellationToken ct = default)
    {
        var errors = new List<string>();
        void Need(string? v, string what) { if (string.IsNullOrWhiteSpace(v)) errors.Add($"Enter {what}."); }
        Need(f.PlotNo, "your plot number");
        Need(f.Block, "your block");
        if (PlotIdentity.Cnic(f.Cnic).Length != 13) errors.Add("A CNIC has 13 digits, for example 00000-0000000-0.");
        Need(f.RegistrationNo, "your registration number");
        Need(f.FullName, "your full name");
        Need(f.GuardianName, "your S/o, W/o or F/o name");
        if (PlotIdentity.Phone(f.MobileNo) == null) errors.Add("Enter a valid mobile number.");
        Need(f.City, "your city");
        Need(f.PermanentAddress, "your permanent address");
        if (cnicCopy == null) errors.Add("Attach a copy of your CNIC.");
        if (noc == null) errors.Add("Attach your NOC.");
        CheckOptional(f, errors);
        await CheckUserNameAsync(f.UserName, null, errors, ct);
        CheckNewPassword(f.Password, f.ConfirmPassword, errors);
        if (errors.Count > 0) throw new DomainRuleException(string.Join(" ", errors));

        var given = new[] { (photo, CustomerFileKind.Photo), (cnicCopy, CustomerFileKind.Cnic), (noc, CustomerFileKind.Noc) }
            .Where(x => x.Item1 != null).ToList();
        foreach (var (file, kind) in given) await files.CheckCustomerFileAsync(file!, kind, ct);

        var s = new SignUp
        {
            PlotNo = PlotIdentity.Code(f.PlotNo), Block = PlotIdentity.Code(f.Block), Cnic = PlotIdentity.Cnic(f.Cnic),
            CustomerName = f.FullName!.Trim(), SubmittedUtc = clock.UtcNow, UserName = Name(f.UserName)
        };
        Apply(s, f);
        s.ContactNo = PlotIdentity.Phone(f.MobileNo);
        s.RegistrationNo = Trimmed(f.RegistrationNo);
        s.PasswordHash = Hasher.HashPassword(s, f.Password!);
        foreach (var (file, kind) in given) s.Files.Add(await files.StoreCustomerFileAsync(file!, kind, ct));
        db.SignUps.Add(s);
        await notify.StaffAsync(null, "/customers", "New customer sign-up", $"{s.CustomerName}, plot {s.PlotNo} block {s.Block}", ct,
            StaffRole.ArchitectDepartment, StaffRole.DocumentVerificationOfficer);
        await notify.SaveAndPublishAsync(ct);
        return s;
    }

    /// <summary>Opens the account, or adds the details to the account the plot already has.</summary>
    public async Task ApproveAsync(int signUpId, CancellationToken ct = default)
    {
        var s = await WaitingAsync(signUpId, ct);
        var plot = (await plots.SearchAsync(s.PlotNo, s.Block, s.Cnic, ct)).FirstOrDefault()
            ?? throw new DomainRuleException("The plot number, block and CNIC do not match the plot records, so this account cannot be opened. Reject it, or correct the plot record first.");

        var account = await db.PortalAccounts.FirstOrDefaultAsync(a => a.PlotNo == s.PlotNo && a.Block == s.Block && a.Cnic == s.Cnic, ct);
        if (account is { Blocked: true }) throw new DomainRuleException("This plot's account is blocked. Unblock it first.");
        var taken = await db.PortalAccounts.AnyAsync(a => a.UserName == s.UserName && (account == null || a.Id != account.Id), ct);
        if (taken) throw new DomainRuleException("That user name now belongs to another account. Reject this sign-up and ask for a different one.");
        if (account == null)
        {
            account = new PortalAccount
            {
                PlotNo = s.PlotNo, Block = s.Block, Cnic = s.Cnic, CustomerName = plot.CustomerName,
                Source = AccountSource.SignUp, EligibleUtc = clock.UtcNow
            };
            db.PortalAccounts.Add(account);
        }
        (account.ContactNo, account.RegistrationNo, account.GuardianName) = (s.ContactNo, s.RegistrationNo, s.GuardianName);
        (account.PhoneNo, account.Email, account.Gender, account.Country, account.City) = (s.PhoneNo, s.Email, s.Gender, s.Country, s.City);
        (account.TemporaryAddress, account.PermanentAddress) = (s.TemporaryAddress, s.PermanentAddress);
        (account.UserName, account.PasswordHash, account.MustChangePassword) = (s.UserName, s.PasswordHash, false);
        account.SecurityStamp = Guid.NewGuid().ToString("N");
        foreach (var file in s.Files) file.PortalAccount = account;
        s.PortalAccount = account;
        Reviewed(s, SignUpStatus.Approved, null);
        await LinkRequestsAsync(account, ct);
        await notify.SaveAndPublishAsync(ct);
        await TellAsync(s.ContactNo, $"Your {options.Value.DepartmentName} account is open. Sign in with your user name.", ct);
    }

    public async Task RejectAsync(int signUpId, string? remarks, CancellationToken ct = default)
    {
        var s = await WaitingAsync(signUpId, ct);
        remarks = Trimmed(remarks) ?? throw new DomainRuleException("Write a remark so the customer knows what to correct.");
        Reviewed(s, SignUpStatus.Rejected, remarks);
        await notify.SaveAndPublishAsync(ct);
        await TellAsync(s.ContactNo, $"Your {options.Value.DepartmentName} sign-up was not accepted: {remarks}", ct);
    }

    private async Task<SignUp> WaitingAsync(int id, CancellationToken ct)
    {
        var s = await db.SignUps.Include(x => x.Files).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        return s.Status == SignUpStatus.Waiting ? s : throw new DomainRuleException($"This sign-up is already {s.Status.Label().ToLowerInvariant()}.");
    }

    private void Reviewed(SignUp s, SignUpStatus status, string? remarks) =>
        (s.Status, s.Remarks, s.ReviewedBy, s.ReviewedUtc) = (status, remarks, user.Name, clock.UtcNow);

    // ---- Staff create an account ----

    /// <summary>Name, CNIC, plot and block come from the plot record. The password is temporary.</summary>
    public async Task<PortalAccount> CreateAsync(string plotRef, CustomerForm f, CancellationToken ct = default)
    {
        var plot = await plots.FindAsync(plotRef, ct) ?? throw new DomainRuleException("That plot was not found in the plot records.");
        var (plotNo, block, cnic) = (PlotIdentity.Code(plot.PlotNo), PlotIdentity.Code(plot.Block), PlotIdentity.Cnic(plot.Cnic));
        if (cnic.Length == 0) throw new DomainRuleException("The plot record has no CNIC. Correct the plot record first.");
        if (await db.PortalAccounts.AnyAsync(a => a.PlotNo == plotNo && a.Block == block && a.Cnic == cnic, ct))
            throw new DomainRuleException("This customer already has an account for this plot.");

        var errors = new List<string>();
        var mobile = PlotIdentity.Phone(f.MobileNo);
        if (mobile == null) errors.Add("Enter a valid mobile number.");
        CheckOptional(f, errors);
        await CheckUserNameAsync(f.UserName, null, errors, ct);
        if (!PasswordRules.Accepts(f.Password)) errors.Add(PasswordRules.Message);
        if (errors.Count > 0) throw new DomainRuleException(string.Join(" ", errors));

        var a = new PortalAccount
        {
            PlotNo = plotNo, Block = block, Cnic = cnic, CustomerName = plot.CustomerName, ContactNo = mobile,
            Source = AccountSource.Staff, EligibleUtc = clock.UtcNow, UserName = Name(f.UserName), MustChangePassword = true
        };
        Apply(a, f);
        a.RegistrationNo = Trimmed(f.RegistrationNo);
        a.PasswordHash = Hasher.HashPassword(a, f.Password!);
        db.PortalAccounts.Add(a);
        await LinkRequestsAsync(a, ct);
        await db.SaveChangesAsync(ct);
        return a;
    }

    /// <summary>For a customer who forgot the password, or never had one. They choose their own at the next sign-in.</summary>
    public async Task SetTemporaryPasswordAsync(int accountId, string? userName, string? password, CancellationToken ct = default)
    {
        var a = await db.PortalAccounts.FindAsync([accountId], ct) ?? throw new NotFoundException();
        var errors = new List<string>();
        await CheckUserNameAsync(userName, a.Id, errors, ct);
        if (!PasswordRules.Accepts(password)) errors.Add(PasswordRules.Message);
        if (errors.Count > 0) throw new DomainRuleException(string.Join(" ", errors));
        a.UserName = Name(userName);
        SetPassword(a, password!, mustChange: true);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A request made before the account existed appears in the portal as soon as the account opens.</summary>
    private async Task LinkRequestsAsync(PortalAccount a, CancellationToken ct)
    {
        foreach (var r in await db.Requests.Where(r => r.PortalAccountId == null && r.PlotNo == a.PlotNo && r.Block == a.Block && r.Cnic == a.Cnic).ToListAsync(ct))
            r.PortalAccount = a;
    }

    // ---- Signing in with a user name ----

    public async Task<PasswordSignIn> SignInAsync(string? userName, string? password, CancellationToken ct = default)
    {
        var name = Name(userName);
        password ??= "";
        var a = name == null ? null : await db.PortalAccounts.FirstOrDefaultAsync(x => x.UserName == name, ct);
        if (a == null) return await SignUpStateAsync(name, password, ct);

        var ok = Hasher.VerifyHashedPassword(a, a.PasswordHash ?? DummyHash, password) != PasswordVerificationResult.Failed;
        if (a.Blocked || a.LockedUntilUtc > clock.UtcNow) return new(null, null);
        if (!ok)
        {
            if (++a.FailedLogins >= PasswordRules.MaxFailures) (a.FailedLogins, a.LockedUntilUtc) = (0, clock.UtcNow + PasswordRules.LockTime);
            await db.SaveChangesAsync(ct);
            return new(null, null);
        }
        if (!await access.StillOwnerAsync(a, ct))
        {
            log.LogWarning("Portal account {Id} no longer matches the plot records", a.Id);
            return new(null, "Your account no longer matches the plot records. Please contact the department.");
        }
        (a.FailedLogins, a.LockedUntilUtc) = (0, null);
        a.ActivatedUtc ??= clock.UtcNow;
        a.LastLoginUtc = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        return new(a, null);
    }

    /// <summary>Tells someone with the right password how their sign-up is going.</summary>
    private async Task<PasswordSignIn> SignUpStateAsync(string? name, string password, CancellationToken ct)
    {
        var s = name == null ? null : await db.SignUps.AsNoTracking().Where(x => x.UserName == name && x.Status != SignUpStatus.Approved)
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        // Hash even for an unknown name, so the response time does not reveal which names exist.
        var ok = Hasher.VerifyHashedPassword(s!, s?.PasswordHash ?? DummyHash, password) != PasswordVerificationResult.Failed;
        if (s == null || !ok) return new(null, null);
        return new(null, s.Status == SignUpStatus.Waiting
            ? "The department is still checking your sign-up. You can sign in once it is approved."
            : $"Your sign-up was not accepted: {s.Remarks} You can sign up again.");
    }

    // ---- The customer's own profile ----

    /// <summary>The mobile number is changed only by staff, because sign-in codes go to it.</summary>
    public async Task UpdateProfileAsync(int accountId, CustomerForm f, UploadedFile? photo, CancellationToken ct = default)
    {
        var a = await db.PortalAccounts.FindAsync([accountId], ct) ?? throw new NotFoundException();
        var errors = new List<string>();
        CheckOptional(f, errors);
        if (errors.Count > 0) throw new DomainRuleException(string.Join(" ", errors));
        Apply(a, f);
        if (photo != null)
        {
            var file = await files.StoreCustomerFileAsync(photo, CustomerFileKind.Photo, ct);
            file.PortalAccountId = a.Id;
            db.CustomerFiles.Add(file);
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The current password is needed, unless the customer has just proved who they are with a one-time code.</summary>
    public async Task<PortalAccount> ChangePasswordAsync(int accountId, string? userName, string? current, string? next, string? confirm, bool signedInWithCode, CancellationToken ct = default)
    {
        var a = await db.PortalAccounts.FindAsync([accountId], ct) ?? throw new NotFoundException();
        if (!signedInWithCode && (a.PasswordHash == null || Hasher.VerifyHashedPassword(a, a.PasswordHash, current ?? "") == PasswordVerificationResult.Failed))
            throw new DomainRuleException("The current password is wrong.");
        var errors = new List<string>();
        if (a.UserName == null) await CheckUserNameAsync(userName, a.Id, errors, ct);
        CheckNewPassword(next, confirm, errors);
        if (!signedInWithCode && next == current) errors.Add("Choose a password you have not just used.");
        if (errors.Count > 0) throw new DomainRuleException(string.Join(" ", errors));
        a.UserName ??= Name(userName);
        SetPassword(a, next!, mustChange: false);
        await db.SaveChangesAsync(ct);
        return a;
    }

    private static void SetPassword(PortalAccount a, string password, bool mustChange)
    {
        a.PasswordHash = Hasher.HashPassword(a, password);
        (a.MustChangePassword, a.FailedLogins, a.LockedUntilUtc) = (mustChange, 0, null);
        a.SecurityStamp = Guid.NewGuid().ToString("N");
    }

    // ---- Shared ----

    private static void Apply(CustomerDetails d, CustomerForm f)
    {
        (d.GuardianName, d.PhoneNo, d.Email, d.Gender) = (Trimmed(f.GuardianName), PlotIdentity.Phone(f.PhoneNo), Trimmed(f.Email), f.Gender);
        (d.Country, d.City, d.TemporaryAddress, d.PermanentAddress) = (Trimmed(f.Country), Trimmed(f.City), Trimmed(f.TemporaryAddress), Trimmed(f.PermanentAddress));
    }

    private static void CheckOptional(CustomerForm f, List<string> errors)
    {
        if (Trimmed(f.PhoneNo) != null && PlotIdentity.Phone(f.PhoneNo) == null) errors.Add("Enter a valid phone number, or leave it empty.");
        if (Trimmed(f.Email) is { } mail && !(MailAddress.TryCreate(mail, out var m) && m.Address == mail)) errors.Add("Enter a valid email address.");
        if (f.Gender is { } g && !Enum.IsDefined(g)) errors.Add("Choose a gender from the list.");
        if (new[] { f.FullName, f.GuardianName, f.Email, f.Country, f.City }.Any(v => v?.Trim().Length > 200)
            || new[] { f.PlotNo, f.Block, f.RegistrationNo }.Any(v => v?.Trim().Length > 50)) errors.Add("One of the entries is too long.");
        if (new[] { f.TemporaryAddress, f.PermanentAddress }.Any(v => v?.Trim().Length > 500)) errors.Add("An address can have up to 500 characters.");
    }

    private async Task CheckUserNameAsync(string? raw, int? ownAccount, List<string> errors, CancellationToken ct)
    {
        var name = Name(raw);
        if (name is not { Length: >= 3 and <= 50 } || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))
            errors.Add("Choose a user name of 3 to 50 letters, numbers, dots, dashes or underscores.");
        else if (await db.PortalAccounts.AnyAsync(a => a.UserName == name && a.Id != (ownAccount ?? 0), ct)
                 || await db.SignUps.AnyAsync(s => s.UserName == name && s.Status == SignUpStatus.Waiting, ct))
            errors.Add("That user name is taken.");
    }

    private static void CheckNewPassword(string? password, string? confirm, List<string> errors)
    {
        if (!PasswordRules.Accepts(password)) errors.Add(PasswordRules.Message);
        else if (password != confirm) errors.Add("The two passwords are not the same.");
    }

    private async Task TellAsync(string? phone, string text, CancellationToken ct)
    {
        if (phone == null) return;
        try { await sms.SendAsync(phone, text, ct); }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Could not send an account message"); }
    }

    private static string? Name(string? s) => Trimmed(s)?.ToLowerInvariant();
    private static string? Trimmed(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
