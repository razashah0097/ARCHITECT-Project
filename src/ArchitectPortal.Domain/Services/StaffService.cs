using ArchitectPortal.Domain.Abstractions;
using ArchitectPortal.Domain.Common;
using ArchitectPortal.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ArchitectPortal.Domain.Services;

public class StaffService
{
    private static readonly PasswordHasher<StaffUser> Hasher = new();
    private static readonly string DummyHash = Hasher.HashPassword(null!, "not-a-real-password");

    private readonly IPortalDb _db;
    private readonly PortalClock _clock;

    public StaffService(IPortalDb db, PortalClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<StaffUser?> SignInAsync(string userName, string password, CancellationToken ct = default)
    {
        userName = userName.Trim().ToLowerInvariant();
        var staffUser = await _db.StaffUsers.FirstOrDefaultAsync(x => x.UserName == userName, ct);
        // Hash even for an unknown name, so the response time does not reveal which names exist.
        var ok =
            Hasher.VerifyHashedPassword(staffUser!, staffUser?.PasswordHash ?? DummyHash, password)
            != PasswordVerificationResult.Failed;
        if (staffUser == null || !staffUser.Active || staffUser.LockedUntilUtc > _clock.UtcNow)
        {
            return null;
        }

        if (!ok)
        {
            staffUser.FailedLogins++;
            if (staffUser.FailedLogins >= PasswordRules.MaxFailures)
            {
                staffUser.FailedLogins = 0;
                staffUser.LockedUntilUtc = _clock.UtcNow + PasswordRules.LockTime;
            }

            await _db.SaveChangesAsync(ct);
            return null;
        }

        if (staffUser.FailedLogins != 0 || staffUser.LockedUntilUtc != null)
        {
            staffUser.FailedLogins = 0;
            staffUser.LockedUntilUtc = null;
            await _db.SaveChangesAsync(ct);
        }

        return staffUser;
    }

    public async Task<StaffUser> CreateAsync(
        string userName,
        string fullName,
        StaffRole role,
        string password,
        bool mustChange = true,
        CancellationToken ct = default
    )
    {
        userName = (userName ?? "").Trim().ToLowerInvariant();
        if (userName.Length == 0 || string.IsNullOrWhiteSpace(fullName))
        {
            throw new DomainRuleException("Enter a user name and a full name.");
        }

        if (!Enum.IsDefined(role))
        {
            throw new DomainRuleException("Choose a role.");
        }

        PasswordRules.Check(password);
        if (await _db.StaffUsers.AnyAsync(u => u.UserName == userName, ct))
        {
            throw new DomainRuleException("That user name is taken.");
        }

        var user = new StaffUser
        {
            UserName = userName,
            FullName = fullName.Trim(),
            Role = role,
            MustChangePassword = mustChange,
            CreatedUtc = _clock.UtcNow,
        };
        user.PasswordHash = Hasher.HashPassword(user, password);
        _db.StaffUsers.Add(user);
        await _db.SaveChangesAsync(ct);
        return user;
    }

    public async Task UpdateAsync(
        int id,
        string fullName,
        StaffRole role,
        bool active,
        string? newPassword,
        int actingUserId,
        CancellationToken ct = default
    )
    {
        var staffUser = await _db.StaffUsers.FindAsync([id], ct);
        if (staffUser == null)
        {
            throw new NotFoundException();
        }

        if (string.IsNullOrWhiteSpace(fullName))
        {
            throw new DomainRuleException("Enter a full name.");
        }

        if (!Enum.IsDefined(role))
        {
            throw new DomainRuleException("Choose a role.");
        }

        if (id == actingUserId && (!active || role != staffUser.Role))
        {
            throw new DomainRuleException("You cannot deactivate yourself or change your own role.");
        }

        staffUser.FullName = fullName.Trim();
        staffUser.Role = role;
        staffUser.Active = active;
        if (!string.IsNullOrEmpty(newPassword))
        {
            PasswordRules.Check(newPassword);
            staffUser.PasswordHash = Hasher.HashPassword(staffUser, newPassword);
            staffUser.MustChangePassword = true;
            staffUser.FailedLogins = 0;
            staffUser.LockedUntilUtc = null;
        }

        staffUser.SecurityStamp = Guid.NewGuid().ToString("N");
        await _db.SaveChangesAsync(ct);
    }

    public async Task<StaffUser> ChangePasswordAsync(
        int id,
        string current,
        string next,
        CancellationToken ct = default
    )
    {
        var staffUser = await _db.StaffUsers.FindAsync([id], ct);
        if (staffUser == null)
        {
            throw new NotFoundException();
        }

        if (
            Hasher.VerifyHashedPassword(staffUser, staffUser.PasswordHash, current) == PasswordVerificationResult.Failed
        )
        {
            throw new DomainRuleException("The current password is wrong.");
        }

        PasswordRules.Check(next);
        if (next == current)
        {
            throw new DomainRuleException("Choose a password you have not just used.");
        }

        staffUser.PasswordHash = Hasher.HashPassword(staffUser, next);
        staffUser.MustChangePassword = false;
        staffUser.SecurityStamp = Guid.NewGuid().ToString("N");
        await _db.SaveChangesAsync(ct);
        return staffUser;
    }
}
