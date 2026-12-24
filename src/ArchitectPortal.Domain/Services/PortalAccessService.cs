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
public class PortalAccessService(
    IPortalDb db, IPlotDirectory plots, ISmsSender sms, PortalClock clock, ICurrentUser user,
    IOptions<PortalOptions> options, ILogger<PortalAccessService> log)
{
    private const int MaxAttemptsPerCode = 5;
    private const int MaxCodesPerHour = 5;
    private static readonly PasswordHasher<PortalAccount> Hasher = new();

    /// <summary>
    /// Sends a code when the details match. The caller shows the same page either way, so that nobody can
    /// use it to find out which details are real. Returns the code for the development screen only.
    /// </summary>
    public async Task<string?> RequestCodeAsync(string plotNo, string block, string cnic, CancellationToken ct = default)
    {
        var account = await FindAsync(plotNo, block, cnic, ct);
        if (account == null || account.Blocked) return null;
        if (!await StillOwnerAsync(account, ct))
        {
            log.LogWarning("Portal account {Id} no longer matches the plot records", account.Id);
            return null;
        }
        if (string.IsNullOrWhiteSpace(account.ContactNo)) return null;

        var hourAgo = clock.UtcNow.AddHours(-1);
        if (await db.AccessCodes.CountAsync(c => c.PortalAccountId == account.Id && c.IssuedByStaff == null && c.CreatedUtc > hourAgo, ct) >= MaxCodesPerHour)
            return null;

        var code = await NewCodeAsync(account, TimeSpan.FromMinutes(options.Value.LoginCodeMinutes), null, ct);
        try
        {
            await sms.SendAsync(account.ContactNo, $"{code} is your {options.Value.DepartmentName} sign-in code. It expires in {options.Value.LoginCodeMinutes} minutes.", ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Could not send a sign-in code to portal account {Id}", account.Id);
        }
        return code;
    }

    /// <summary>Returns the account, now activated, or null when anything is wrong.</summary>
    public async Task<PortalAccount?> VerifyCodeAsync(string plotNo, string block, string cnic, string? code, CancellationToken ct = default)
    {
        var account = await FindAsync(plotNo, block, cnic, ct);
        if (account == null || account.Blocked) return null;
        var now = clock.UtcNow;
        var live = await db.AccessCodes.Where(c => c.PortalAccountId == account.Id && c.UsedUtc == null
                && c.ExpiresUtc > now && c.FailedAttempts < MaxAttemptsPerCode).ToListAsync(ct);
        code = PlotIdentity.Cnic(code);
        var match = live.FirstOrDefault(c => Hasher.VerifyHashedPassword(account, c.CodeHash, code) != PasswordVerificationResult.Failed);
        if (match == null)
        {
            foreach (var c in live) c.FailedAttempts++;
            await db.SaveChangesAsync(ct);
            return null;
        }
        if (!await StillOwnerAsync(account, ct)) return null;
        foreach (var c in live) c.UsedUtc = now;
        account.ActivatedUtc ??= now;
        account.LastLoginUtc = now;
        await db.SaveChangesAsync(ct);
        return account;
    }

    /// <summary>Account recovery: staff check the customer's identity in person and hand over a code.</summary>
    public async Task<string> IssueCodeAtCounterAsync(int accountId, CancellationToken ct = default)
    {
        var account = await db.PortalAccounts.FindAsync([accountId], ct) ?? throw new NotFoundException();
        if (account.Blocked) throw new DomainRuleException("This portal account is blocked. Unblock it first.");
        return await NewCodeAsync(account, TimeSpan.FromHours(options.Value.StaffIssuedCodeHours), user.Name, ct);
    }

    public async Task UpdateContactAsync(int accountId, string? contactNo, CancellationToken ct = default)
    {
        var digits = PlotIdentity.Phone(contactNo) ?? throw new DomainRuleException("Enter a valid mobile number.");
        var account = await db.PortalAccounts.FindAsync([accountId], ct) ?? throw new NotFoundException();
        account.ContactNo = digits;
        await RetireCodesAsync(accountId, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task SetBlockedAsync(int accountId, bool blocked, CancellationToken ct = default)
    {
        var account = await db.PortalAccounts.FindAsync([accountId], ct) ?? throw new NotFoundException();
        account.Blocked = blocked;
        account.SecurityStamp = Guid.NewGuid().ToString("N");
        await RetireCodesAsync(accountId, ct);
        await db.SaveChangesAsync(ct);
    }

    private async Task<string> NewCodeAsync(PortalAccount account, TimeSpan life, string? staff, CancellationToken ct)
    {
        // An SMS code leaves a counter code alone: the customer passes the "send code" step before typing it.
        await RetireCodesAsync(account.Id, ct, keepCounterCodes: staff == null);
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        db.AccessCodes.Add(new AccessCode
        {
            PortalAccountId = account.Id, CodeHash = Hasher.HashPassword(account, code),
            CreatedUtc = clock.UtcNow, ExpiresUtc = clock.UtcNow + life, IssuedByStaff = staff
        });
        await db.SaveChangesAsync(ct);
        return code;
    }

    private async Task RetireCodesAsync(int accountId, CancellationToken ct, bool keepCounterCodes = false)
    {
        foreach (var c in await db.AccessCodes.Where(c => c.PortalAccountId == accountId && c.UsedUtc == null
            && (!keepCounterCodes || c.IssuedByStaff == null)).ToListAsync(ct))
            c.UsedUtc = clock.UtcNow;
    }

    private Task<PortalAccount?> FindAsync(string plotNo, string block, string cnic, CancellationToken ct)
    {
        var (p, b, c) = (PlotIdentity.Code(plotNo), PlotIdentity.Code(block), PlotIdentity.Cnic(cnic));
        return db.PortalAccounts.FirstOrDefaultAsync(a => a.PlotNo == p && a.Block == b && a.Cnic == c, ct);
    }

    /// <summary>Catches a plot that was transferred to someone else after the account was made.</summary>
    internal async Task<bool> StillOwnerAsync(PortalAccount a, CancellationToken ct) =>
        (await plots.SearchAsync(a.PlotNo, a.Block, a.Cnic, ct)).Count > 0;
}
