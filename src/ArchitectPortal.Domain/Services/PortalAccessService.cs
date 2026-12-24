using System.Security.Cryptography;
using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArchitectPortal.Domain.Services;

/// <summary>
/// Customer sign-in. Plot number, block and CNIC say who the customer is, but other people can know them,
/// so a one-time code sent to the number on record proves it.
/// </summary>
public class PortalAccessService
{
    private const int MaxAttemptsPerCode = 5;
    private const int MaxCodesPerHour = 5;
    private static readonly PasswordHasher<PortalAccount> Hasher = new();

    private readonly IPortalDb _db;
    private readonly IPlotDirectory _plots;
    private readonly ISmsSender _sms;
    private readonly PortalClock _clock;
    private readonly ICurrentUser _user;
    private readonly IOptions<PortalOptions> _options;
    private readonly ILogger<PortalAccessService> _log;

    public PortalAccessService(
        IPortalDb db,
        IPlotDirectory plots,
        ISmsSender sms,
        PortalClock clock,
        ICurrentUser user,
        IOptions<PortalOptions> options,
        ILogger<PortalAccessService> log
    )
    {
        _db = db;
        _plots = plots;
        _sms = sms;
        _clock = clock;
        _user = user;
        _options = options;
        _log = log;
    }

    /// <summary>
    /// Sends a code when the details match. The caller shows the same page either way, so that nobody can
    /// use it to find out which details are real. Returns the code for the development screen only.
    /// </summary>
    public async Task<string?> RequestCodeAsync(
        string plotNo,
        string block,
        string cnic,
        CancellationToken ct = default
    )
    {
        var account = await FindAsync(plotNo, block, cnic, ct);
        if (account == null || account.Blocked)
        {
            return null;
        }

        if (!await StillOwnerAsync(account, ct))
        {
            _log.LogWarning("Portal account {Id} no longer matches the plot records", account.Id);
            return null;
        }

        if (string.IsNullOrWhiteSpace(account.ContactNo))
        {
            return null;
        }

        var hourAgo = _clock.UtcNow.AddHours(-1);
        var codesThisHour = await _db.AccessCodes.CountAsync(
            c => c.PortalAccountId == account.Id && c.IssuedByStaff == null && c.CreatedUtc > hourAgo,
            ct
        );
        if (codesThisHour >= MaxCodesPerHour)
        {
            return null;
        }

        var code = await NewCodeAsync(account, TimeSpan.FromMinutes(_options.Value.LoginCodeMinutes), null, ct);
        try
        {
            await _sms.SendAsync(
                account.ContactNo,
                $"{code} is your {_options.Value.DepartmentName} sign-in code. It expires in {_options.Value.LoginCodeMinutes} minutes.",
                ct
            );
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(ex, "Could not send a sign-in code to portal account {Id}", account.Id);
        }

        return code;
    }

    /// <summary>Returns the account, now activated, or null when anything is wrong.</summary>
    public async Task<PortalAccount?> VerifyCodeAsync(
        string plotNo,
        string block,
        string cnic,
        string? code,
        CancellationToken ct = default
    )
    {
        var account = await FindAsync(plotNo, block, cnic, ct);
        if (account == null || account.Blocked)
        {
            return null;
        }

        var now = _clock.UtcNow;
        var live = await _db
            .AccessCodes.Where(c =>
                c.PortalAccountId == account.Id
                && c.UsedUtc == null
                && c.ExpiresUtc > now
                && c.FailedAttempts < MaxAttemptsPerCode
            )
            .ToListAsync(ct);
        code = PlotIdentity.Cnic(code);
        var match = live.FirstOrDefault(c =>
            Hasher.VerifyHashedPassword(account, c.CodeHash, code) != PasswordVerificationResult.Failed
        );
        if (match == null)
        {
            foreach (var accessCode in live)
            {
                accessCode.FailedAttempts++;
            }

            await _db.SaveChangesAsync(ct);
            return null;
        }

        if (!await StillOwnerAsync(account, ct))
        {
            return null;
        }

        foreach (var accessCode in live)
        {
            accessCode.UsedUtc = now;
        }

        account.ActivatedUtc ??= now;
        account.LastLoginUtc = now;
        await _db.SaveChangesAsync(ct);
        return account;
    }

    /// <summary>Account recovery: staff check the customer's identity in person and hand over a code.</summary>
    public async Task<string> IssueCodeAtCounterAsync(int accountId, CancellationToken ct = default)
    {
        var account = await _db.PortalAccounts.FindAsync([accountId], ct);
        if (account == null)
        {
            throw new NotFoundException();
        }

        if (account.Blocked)
        {
            throw new DomainRuleException("This portal account is blocked. Unblock it first.");
        }

        return await NewCodeAsync(account, TimeSpan.FromHours(_options.Value.StaffIssuedCodeHours), _user.Name, ct);
    }

    public async Task UpdateContactAsync(int accountId, string? contactNo, CancellationToken ct = default)
    {
        var digits = PlotIdentity.Phone(contactNo);
        if (digits == null)
        {
            throw new DomainRuleException("Enter a valid mobile number.");
        }

        var account = await _db.PortalAccounts.FindAsync([accountId], ct);
        if (account == null)
        {
            throw new NotFoundException();
        }

        account.ContactNo = digits;
        await RetireCodesAsync(accountId, ct);
        await _db.SaveChangesAsync(ct);
    }

    public async Task SetBlockedAsync(int accountId, bool blocked, CancellationToken ct = default)
    {
        var account = await _db.PortalAccounts.FindAsync([accountId], ct);
        if (account == null)
        {
            throw new NotFoundException();
        }

        account.Blocked = blocked;
        account.SecurityStamp = Guid.NewGuid().ToString("N");
        await RetireCodesAsync(accountId, ct);
        await _db.SaveChangesAsync(ct);
    }

    private async Task<string> NewCodeAsync(PortalAccount account, TimeSpan life, string? staff, CancellationToken ct)
    {
        // An SMS code leaves a counter code alone: the customer passes the "send code" step before typing it.
        await RetireCodesAsync(account.Id, ct, keepCounterCodes: staff == null);
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        _db.AccessCodes.Add(
            new AccessCode
            {
                PortalAccountId = account.Id,
                CodeHash = Hasher.HashPassword(account, code),
                CreatedUtc = _clock.UtcNow,
                ExpiresUtc = _clock.UtcNow + life,
                IssuedByStaff = staff,
            }
        );
        await _db.SaveChangesAsync(ct);
        return code;
    }

    private async Task RetireCodesAsync(int accountId, CancellationToken ct, bool keepCounterCodes = false)
    {
        foreach (
            var accessCode in await _db
                .AccessCodes.Where(c =>
                    c.PortalAccountId == accountId
                    && c.UsedUtc == null
                    && (!keepCounterCodes || c.IssuedByStaff == null)
                )
                .ToListAsync(ct)
        )
        {
            accessCode.UsedUtc = _clock.UtcNow;
        }
    }

    private Task<PortalAccount?> FindAsync(string plotNo, string block, string cnic, CancellationToken ct)
    {
        var plotCode = PlotIdentity.Code(plotNo);
        var blockCode = PlotIdentity.Block(block);
        var cnicDigits = PlotIdentity.Cnic(cnic);
        return _db.PortalAccounts.FirstOrDefaultAsync(
            a => a.PlotNo == plotCode && a.Block == blockCode && a.Cnic == cnicDigits,
            ct
        );
    }

    /// <summary>Catches a plot that was transferred to someone else after the account was made.</summary>
    internal async Task<bool> StillOwnerAsync(PortalAccount account, CancellationToken ct)
    {
        return (await _plots.SearchAsync(account.PlotNo, account.Block, account.Cnic, ct)).Count > 0;
    }
}
