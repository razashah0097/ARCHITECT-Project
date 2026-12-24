using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Domain.Services;

public class StaffService(IPortalDb db, PortalClock clock)
{
    private static readonly PasswordHasher<StaffUser> Hasher = new();
    private static readonly string DummyHash = Hasher.HashPassword(null!, "not-a-real-password");

    public async Task<StaffUser?> SignInAsync(string userName, string password, CancellationToken ct = default)
    {
        userName = userName.Trim().ToLowerInvariant();
        var u = await db.StaffUsers.FirstOrDefaultAsync(x => x.UserName == userName, ct);
        // Hash even for an unknown name, so the response time does not reveal which names exist.
        var ok = Hasher.VerifyHashedPassword(u!, u?.PasswordHash ?? DummyHash, password) != PasswordVerificationResult.Failed;
        if (u is not { Active: true } || u.LockedUntilUtc > clock.UtcNow) return null;
        if (!ok)
        {
            if (++u.FailedLogins >= PasswordRules.MaxFailures)
            {
                u.FailedLogins = 0;
                u.LockedUntilUtc = clock.UtcNow + PasswordRules.LockTime;
            }
            await db.SaveChangesAsync(ct);
            return null;
        }
        if (u.FailedLogins != 0 || u.LockedUntilUtc != null)
        {
            u.FailedLogins = 0;
            u.LockedUntilUtc = null;
            await db.SaveChangesAsync(ct);
        }
        return u;
    }

    public async Task<StaffUser> CreateAsync(string userName, string fullName, StaffRole role, string password, bool mustChange = true, CancellationToken ct = default)
    {
        userName = (userName ?? "").Trim().ToLowerInvariant();
        if (userName.Length == 0 || string.IsNullOrWhiteSpace(fullName)) throw new DomainRuleException("Enter a user name and a full name.");
        if (!Enum.IsDefined(role)) throw new DomainRuleException("Choose a role.");
        PasswordRules.Check(password);
        if (await db.StaffUsers.AnyAsync(u => u.UserName == userName, ct)) throw new DomainRuleException("That user name is taken.");
        var user = new StaffUser { UserName = userName, FullName = fullName.Trim(), Role = role, MustChangePassword = mustChange, CreatedUtc = clock.UtcNow };
        user.PasswordHash = Hasher.HashPassword(user, password);
        db.StaffUsers.Add(user);
        await db.SaveChangesAsync(ct);
        return user;
    }

    public async Task UpdateAsync(int id, string fullName, StaffRole role, bool active, string? newPassword, int actingUserId, CancellationToken ct = default)
    {
        var u = await db.StaffUsers.FindAsync([id], ct) ?? throw new NotFoundException();
        if (string.IsNullOrWhiteSpace(fullName)) throw new DomainRuleException("Enter a full name.");
        if (!Enum.IsDefined(role)) throw new DomainRuleException("Choose a role.");
        if (id == actingUserId && (!active || role != u.Role)) throw new DomainRuleException("You cannot deactivate yourself or change your own role.");
        u.FullName = fullName.Trim();
        u.Role = role;
        u.Active = active;
        if (!string.IsNullOrEmpty(newPassword))
        {
            PasswordRules.Check(newPassword);
            u.PasswordHash = Hasher.HashPassword(u, newPassword);
            u.MustChangePassword = true;
            u.FailedLogins = 0;
            u.LockedUntilUtc = null;
        }
        u.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync(ct);
    }

    public async Task<StaffUser> ChangePasswordAsync(int id, string current, string next, CancellationToken ct = default)
    {
        var u = await db.StaffUsers.FindAsync([id], ct) ?? throw new NotFoundException();
        if (Hasher.VerifyHashedPassword(u, u.PasswordHash, current) == PasswordVerificationResult.Failed)
            throw new DomainRuleException("The current password is wrong.");
        PasswordRules.Check(next);
        if (next == current) throw new DomainRuleException("Choose a password you have not just used.");
        u.PasswordHash = Hasher.HashPassword(u, next);
        u.MustChangePassword = false;
        u.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync(ct);
        return u;
    }
}
