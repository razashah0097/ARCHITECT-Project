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
public class CustomerAccountService
{
    private static readonly PasswordHasher<CustomerDetails> Hasher = new();
    private static readonly string DummyHash = Hasher.HashPassword(null!, "not-a-real-password");

    private readonly IPortalDb _db;
    private readonly IPlotDirectory _plots;
    private readonly FileService _files;
    private readonly PortalAccessService _access;
    private readonly NotificationService _notify;
    private readonly ISmsSender _sms;
    private readonly PortalClock _clock;
    private readonly ICurrentUser _user;
    private readonly IOptions<PortalOptions> _options;
    private readonly ILogger<CustomerAccountService> _log;

    public CustomerAccountService(
        IPortalDb db,
        IPlotDirectory plots,
        FileService files,
        PortalAccessService access,
        NotificationService notify,
        ISmsSender sms,
        PortalClock clock,
        ICurrentUser user,
        IOptions<PortalOptions> options,
        ILogger<CustomerAccountService> log
    )
    {
        _db = db;
        _plots = plots;
        _files = files;
        _access = access;
        _notify = notify;
        _sms = sms;
        _clock = clock;
        _user = user;
        _options = options;
        _log = log;
    }

    // ---- Customers sign up themselves ----

    /// <summary>
    /// Keeps the form for staff to check. It never says whether the plot details are right, so the form cannot be
    /// used to find out who owns a plot.
    /// </summary>
    public async Task<SignUp> SignUpAsync(
        CustomerForm form,
        UploadedFile? photo,
        UploadedFile? cnicCopy,
        UploadedFile? noc,
        CancellationToken ct = default
    )
    {
        var errors = new List<string>();
        void Need(string? value, string what)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add($"Enter {what}.");
            }
        }
        Need(form.PlotNo, "your plot number");
        Need(form.Block, "your block");
        if (PlotIdentity.Cnic(form.Cnic).Length != 13)
        {
            errors.Add("A CNIC has 13 digits, for example 00000-0000000-0.");
        }

        Need(form.RegistrationNo, "your registration number");
        Need(form.FullName, "your full name");
        Need(form.GuardianName, "your S/o, W/o or F/o name");
        if (PlotIdentity.Phone(form.MobileNo) == null)
        {
            errors.Add("Enter a valid mobile number.");
        }

        Need(form.City, "your city");
        Need(form.PermanentAddress, "your permanent address");
        if (cnicCopy == null)
        {
            errors.Add("Attach a copy of your CNIC.");
        }

        if (noc == null)
        {
            errors.Add("Attach your NOC.");
        }

        CheckOptional(form, errors);
        await CheckUserNameAsync(form.UserName, null, errors, ct);
        CheckNewPassword(form.Password, form.ConfirmPassword, errors);
        if (errors.Count > 0)
        {
            throw new DomainRuleException(string.Join(" ", errors));
        }

        // Check every file before storing any, so that a form with one bad file leaves nothing behind.
        var files = new Dictionary<CustomerFileKind, UploadedFile>
        {
            [CustomerFileKind.Cnic] = cnicCopy!,
            [CustomerFileKind.Noc] = noc!,
        };
        if (photo != null)
        {
            files[CustomerFileKind.Photo] = photo;
        }

        foreach (var file in files)
        {
            await _files.CheckCustomerFileAsync(file.Value, file.Key, ct);
        }

        var signUp = new SignUp
        {
            PlotNo = PlotIdentity.Code(form.PlotNo),
            Block = PlotIdentity.Block(form.Block),
            Cnic = PlotIdentity.Cnic(form.Cnic),
            CustomerName = form.FullName!.Trim(),
            SubmittedUtc = _clock.UtcNow,
            UserName = Name(form.UserName),
        };
        Apply(signUp, form);
        signUp.ContactNo = PlotIdentity.Phone(form.MobileNo);
        signUp.RegistrationNo = Trimmed(form.RegistrationNo);
        signUp.PasswordHash = Hasher.HashPassword(signUp, form.Password!);
        foreach (var file in files)
        {
            signUp.Files.Add(await _files.StoreCustomerFileAsync(file.Value, file.Key, ct));
        }

        _db.SignUps.Add(signUp);
        await _notify.StaffAsync(
            null,
            "/customers",
            "New customer sign-up",
            $"{signUp.CustomerName}, plot {signUp.PlotNo} block {signUp.Block}",
            ct,
            StaffRole.ArchitectDepartment,
            StaffRole.DocumentVerificationOfficer
        );
        await _notify.SaveAndPublishAsync(ct);
        return signUp;
    }

    /// <summary>Opens the account, or adds the details to the account the plot already has.</summary>
    public async Task ApproveAsync(int signUpId, CancellationToken ct = default)
    {
        var signUp = await WaitingAsync(signUpId, ct);
        var plot = (await _plots.SearchAsync(signUp.PlotNo, signUp.Block, signUp.Cnic, ct)).FirstOrDefault();
        if (plot == null)
        {
            throw new DomainRuleException(
                "The plot number, block and CNIC do not match the plot records, so this account cannot be opened. Reject it, or correct the plot record first."
            );
        }

        var account = await _db.PortalAccounts.FirstOrDefaultAsync(
            a => a.PlotNo == signUp.PlotNo && a.Block == signUp.Block && a.Cnic == signUp.Cnic,
            ct
        );
        if (account != null && account.Blocked)
        {
            throw new DomainRuleException("This plot's account is blocked. Unblock it first.");
        }

        var taken = await _db.PortalAccounts.AnyAsync(
            a => a.UserName == signUp.UserName && (account == null || a.Id != account.Id),
            ct
        );
        if (taken)
        {
            throw new DomainRuleException(
                "That user name now belongs to another account. Reject this sign-up and ask for a different one."
            );
        }

        if (account == null)
        {
            account = new PortalAccount
            {
                PlotNo = signUp.PlotNo,
                Block = signUp.Block,
                Cnic = signUp.Cnic,
                CustomerName = plot.CustomerName,
                Source = AccountSource.SignUp,
                EligibleUtc = _clock.UtcNow,
            };
            _db.PortalAccounts.Add(account);
        }

        account.ContactNo = signUp.ContactNo;
        account.RegistrationNo = signUp.RegistrationNo;
        account.GuardianName = signUp.GuardianName;
        account.PhoneNo = signUp.PhoneNo;
        account.Email = signUp.Email;
        account.Gender = signUp.Gender;
        account.Country = signUp.Country;
        account.City = signUp.City;
        account.TemporaryAddress = signUp.TemporaryAddress;
        account.PermanentAddress = signUp.PermanentAddress;
        account.UserName = signUp.UserName;
        account.PasswordHash = signUp.PasswordHash;
        account.MustChangePassword = false;
        account.SecurityStamp = Guid.NewGuid().ToString("N");
        foreach (var file in signUp.Files)
        {
            file.PortalAccount = account;
        }

        signUp.PortalAccount = account;
        Reviewed(signUp, SignUpStatus.Approved, null);
        await LinkRequestsAsync(account, ct);
        await _notify.SaveAndPublishAsync(ct);
        await TellAsync(
            signUp.ContactNo,
            $"Your {_options.Value.DepartmentName} account is open. Sign in with your user name.",
            ct
        );
    }

    public async Task RejectAsync(int signUpId, string? remarks, CancellationToken ct = default)
    {
        var signUp = await WaitingAsync(signUpId, ct);
        remarks = Trimmed(remarks);
        if (remarks == null)
        {
            throw new DomainRuleException("Write a remark so the customer knows what to correct.");
        }

        Reviewed(signUp, SignUpStatus.Rejected, remarks);
        await _notify.SaveAndPublishAsync(ct);
        await TellAsync(
            signUp.ContactNo,
            $"Your {_options.Value.DepartmentName} sign-up was not accepted: {remarks}",
            ct
        );
    }

    private async Task<SignUp> WaitingAsync(int id, CancellationToken ct)
    {
        var signUp = await _db.SignUps.Include(x => x.Files).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (signUp == null)
        {
            throw new NotFoundException();
        }

        if (signUp.Status != SignUpStatus.Waiting)
        {
            throw new DomainRuleException($"This sign-up is already {signUp.Status.Label().ToLowerInvariant()}.");
        }

        return signUp;
    }

    private void Reviewed(SignUp signUp, SignUpStatus status, string? remarks)
    {
        signUp.Status = status;
        signUp.Remarks = remarks;
        signUp.ReviewedBy = _user.Name;
        signUp.ReviewedUtc = _clock.UtcNow;
    }

    // ---- Staff create an account ----

    /// <summary>Name, CNIC, plot and block come from the plot record. The password is temporary.</summary>
    public async Task<PortalAccount> CreateAsync(string plotRef, CustomerForm form, CancellationToken ct = default)
    {
        var plot = await _plots.FindAsync(plotRef, ct);
        if (plot == null)
        {
            throw new DomainRuleException("That plot was not found in the plot records.");
        }

        var plotNo = PlotIdentity.Code(plot.PlotNo);
        var block = PlotIdentity.Block(plot.Block);
        var cnic = PlotIdentity.Cnic(plot.Cnic);
        if (cnic.Length == 0)
        {
            throw new DomainRuleException("The plot record has no CNIC. Correct the plot record first.");
        }

        if (await _db.PortalAccounts.AnyAsync(a => a.PlotNo == plotNo && a.Block == block && a.Cnic == cnic, ct))
        {
            throw new DomainRuleException("This customer already has an account for this plot.");
        }

        var errors = new List<string>();
        var mobile = PlotIdentity.Phone(form.MobileNo);
        if (mobile == null)
        {
            errors.Add("Enter a valid mobile number.");
        }

        CheckOptional(form, errors);
        await CheckUserNameAsync(form.UserName, null, errors, ct);
        if (!PasswordRules.Accepts(form.Password))
        {
            errors.Add(PasswordRules.Message);
        }

        if (errors.Count > 0)
        {
            throw new DomainRuleException(string.Join(" ", errors));
        }

        var account = new PortalAccount
        {
            PlotNo = plotNo,
            Block = block,
            Cnic = cnic,
            CustomerName = plot.CustomerName,
            ContactNo = mobile,
            Source = AccountSource.Staff,
            EligibleUtc = _clock.UtcNow,
            UserName = Name(form.UserName),
            MustChangePassword = true,
        };
        Apply(account, form);
        account.RegistrationNo = Trimmed(form.RegistrationNo);
        account.PasswordHash = Hasher.HashPassword(account, form.Password!);
        _db.PortalAccounts.Add(account);
        await LinkRequestsAsync(account, ct);
        await _db.SaveChangesAsync(ct);
        return account;
    }

    /// <summary>For a customer who forgot the password, or never had one. They choose their own at the next sign-in.</summary>
    public async Task SetTemporaryPasswordAsync(
        int accountId,
        string? userName,
        string? password,
        CancellationToken ct = default
    )
    {
        var account = await _db.PortalAccounts.FindAsync([accountId], ct);
        if (account == null)
        {
            throw new NotFoundException();
        }

        var errors = new List<string>();
        await CheckUserNameAsync(userName, account.Id, errors, ct);
        if (!PasswordRules.Accepts(password))
        {
            errors.Add(PasswordRules.Message);
        }

        if (errors.Count > 0)
        {
            throw new DomainRuleException(string.Join(" ", errors));
        }

        account.UserName = Name(userName);
        SetPassword(account, password!, mustChange: true);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>A request made before the account existed appears in the portal as soon as the account opens.</summary>
    private async Task LinkRequestsAsync(PortalAccount account, CancellationToken ct)
    {
        var requests = await _db
            .Requests.Where(r =>
                r.PortalAccountId == null
                && r.PlotNo == account.PlotNo
                && r.Block == account.Block
                && r.Cnic == account.Cnic
            )
            .ToListAsync(ct);
        foreach (var request in requests)
        {
            request.PortalAccount = account;
        }
    }

    // ---- Signing in with a user name ----

    public async Task<PasswordSignIn> SignInAsync(string? userName, string? password, CancellationToken ct = default)
    {
        var name = Name(userName);
        password ??= "";
        PortalAccount? account = null;
        if (name != null)
        {
            account = await _db.PortalAccounts.FirstOrDefaultAsync(x => x.UserName == name, ct);
        }

        if (account == null)
        {
            return await SignUpStateAsync(name, password, ct);
        }

        var ok =
            Hasher.VerifyHashedPassword(account, account.PasswordHash ?? DummyHash, password)
            != PasswordVerificationResult.Failed;
        if (account.Blocked || account.LockedUntilUtc > _clock.UtcNow)
        {
            return new PasswordSignIn(null, null);
        }

        if (!ok)
        {
            account.FailedLogins++;
            if (account.FailedLogins >= PasswordRules.MaxFailures)
            {
                account.FailedLogins = 0;
                account.LockedUntilUtc = _clock.UtcNow + PasswordRules.LockTime;
            }

            await _db.SaveChangesAsync(ct);
            return new PasswordSignIn(null, null);
        }

        if (!await _access.StillOwnerAsync(account, ct))
        {
            _log.LogWarning("Portal account {Id} no longer matches the plot records", account.Id);
            return new PasswordSignIn(
                null,
                "Your account no longer matches the plot records. Please contact the department."
            );
        }

        account.FailedLogins = 0;
        account.LockedUntilUtc = null;
        account.ActivatedUtc ??= _clock.UtcNow;
        account.LastLoginUtc = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);
        return new PasswordSignIn(account, null);
    }

    /// <summary>Tells someone with the right password how their sign-up is going.</summary>
    private async Task<PasswordSignIn> SignUpStateAsync(string? name, string password, CancellationToken ct)
    {
        SignUp? signUp = null;
        if (name != null)
        {
            signUp = await _db
                .SignUps.AsNoTracking()
                .Where(x => x.UserName == name && x.Status != SignUpStatus.Approved)
                .OrderByDescending(x => x.Id)
                .FirstOrDefaultAsync(ct);
        }

        // Hash even for an unknown name, so the response time does not reveal which names exist.
        var ok =
            Hasher.VerifyHashedPassword(signUp!, signUp?.PasswordHash ?? DummyHash, password)
            != PasswordVerificationResult.Failed;
        if (signUp == null || !ok)
        {
            return new PasswordSignIn(null, null);
        }

        if (signUp.Status == SignUpStatus.Waiting)
        {
            return new PasswordSignIn(
                null,
                "The department is still checking your sign-up. You can sign in once it is approved."
            );
        }

        return new PasswordSignIn(null, $"Your sign-up was not accepted: {signUp.Remarks} You can sign up again.");
    }

    // ---- The customer's own profile ----

    /// <summary>The mobile number is changed only by staff, because sign-in codes go to it.</summary>
    public async Task UpdateProfileAsync(
        int accountId,
        CustomerForm form,
        UploadedFile? photo,
        CancellationToken ct = default
    )
    {
        var account = await _db.PortalAccounts.FindAsync([accountId], ct);
        if (account == null)
        {
            throw new NotFoundException();
        }

        var errors = new List<string>();
        CheckOptional(form, errors);
        if (errors.Count > 0)
        {
            throw new DomainRuleException(string.Join(" ", errors));
        }

        Apply(account, form);
        if (photo != null)
        {
            var file = await _files.StoreCustomerFileAsync(photo, CustomerFileKind.Photo, ct);
            file.PortalAccountId = account.Id;
            _db.CustomerFiles.Add(file);
        }

        await _db.SaveChangesAsync(ct);
    }

    /// <summary>The current password is needed, unless the customer has just proved who they are with a one-time code.</summary>
    public async Task<PortalAccount> ChangePasswordAsync(
        int accountId,
        string? userName,
        string? current,
        string? next,
        string? confirm,
        bool signedInWithCode,
        CancellationToken ct = default
    )
    {
        var account = await _db.PortalAccounts.FindAsync([accountId], ct);
        if (account == null)
        {
            throw new NotFoundException();
        }

        if (!signedInWithCode && !IsCurrentPassword(account, current))
        {
            throw new DomainRuleException("The current password is wrong.");
        }

        var errors = new List<string>();
        if (account.UserName == null)
        {
            await CheckUserNameAsync(userName, account.Id, errors, ct);
        }

        CheckNewPassword(next, confirm, errors);
        if (!signedInWithCode && next == current)
        {
            errors.Add("Choose a password you have not just used.");
        }

        if (errors.Count > 0)
        {
            throw new DomainRuleException(string.Join(" ", errors));
        }

        account.UserName ??= Name(userName);
        SetPassword(account, next!, mustChange: false);
        await _db.SaveChangesAsync(ct);
        return account;
    }

    private static bool IsCurrentPassword(PortalAccount account, string? password)
    {
        if (account.PasswordHash == null)
        {
            return false;
        }

        var result = Hasher.VerifyHashedPassword(account, account.PasswordHash, password ?? "");
        return result != PasswordVerificationResult.Failed;
    }

    private static void SetPassword(PortalAccount account, string password, bool mustChange)
    {
        account.PasswordHash = Hasher.HashPassword(account, password);
        account.MustChangePassword = mustChange;
        account.FailedLogins = 0;
        account.LockedUntilUtc = null;
        account.SecurityStamp = Guid.NewGuid().ToString("N");
    }

    // ---- Shared ----

    private static void Apply(CustomerDetails details, CustomerForm form)
    {
        details.GuardianName = Trimmed(form.GuardianName);
        details.PhoneNo = PlotIdentity.Phone(form.PhoneNo);
        details.Email = Trimmed(form.Email);
        details.Gender = form.Gender;
        details.Country = Trimmed(form.Country);
        details.City = Trimmed(form.City);
        details.TemporaryAddress = Trimmed(form.TemporaryAddress);
        details.PermanentAddress = Trimmed(form.PermanentAddress);
    }

    private static void CheckOptional(CustomerForm form, List<string> errors)
    {
        if (Trimmed(form.PhoneNo) != null && PlotIdentity.Phone(form.PhoneNo) == null)
        {
            errors.Add("Enter a valid phone number, or leave it empty.");
        }

        var email = Trimmed(form.Email);
        if (email != null && !IsEmail(email))
        {
            errors.Add("Enter a valid email address.");
        }

        if (form.Gender != null && !Enum.IsDefined(form.Gender.Value))
        {
            errors.Add("Choose a gender from the list.");
        }

        var tooLong =
            IsLongerThan(200, form.FullName, form.GuardianName, form.Email, form.Country, form.City)
            || IsLongerThan(50, form.PlotNo, form.Block, form.RegistrationNo);
        if (tooLong)
        {
            errors.Add("One of the entries is too long.");
        }

        if (IsLongerThan(500, form.TemporaryAddress, form.PermanentAddress))
        {
            errors.Add("An address can have up to 500 characters.");
        }
    }

    private static bool IsEmail(string value)
    {
        return MailAddress.TryCreate(value, out var address) && address.Address == value;
    }

    private static bool IsLongerThan(int length, params string?[] values)
    {
        return values.Any(value => value != null && value.Trim().Length > length);
    }

    private async Task CheckUserNameAsync(string? raw, int? ownAccount, List<string> errors, CancellationToken ct)
    {
        var name = Name(raw);
        if (name == null || name.Length < 3 || name.Length > 50 || !name.All(IsUserNameLetter))
        {
            errors.Add("Choose a user name of 3 to 50 letters, numbers, dots, dashes or underscores.");
        }
        else if (
            await _db.PortalAccounts.AnyAsync(a => a.UserName == name && a.Id != (ownAccount ?? 0), ct)
            || await _db.SignUps.AnyAsync(s => s.UserName == name && s.Status == SignUpStatus.Waiting, ct)
        )
        {
            errors.Add("That user name is taken.");
        }
    }

    private static bool IsUserNameLetter(char letter)
    {
        return char.IsAsciiLetterOrDigit(letter) || letter == '.' || letter == '_' || letter == '-';
    }

    private static void CheckNewPassword(string? password, string? confirm, List<string> errors)
    {
        if (!PasswordRules.Accepts(password))
        {
            errors.Add(PasswordRules.Message);
        }
        else if (password != confirm)
        {
            errors.Add("The two passwords are not the same.");
        }
    }

    private async Task TellAsync(string? phone, string text, CancellationToken ct)
    {
        if (phone == null)
        {
            return;
        }

        try
        {
            await _sms.SendAsync(phone, text, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(ex, "Could not send an account message");
        }
    }

    private static string? Name(string? value) => Trimmed(value)?.ToLowerInvariant();

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
