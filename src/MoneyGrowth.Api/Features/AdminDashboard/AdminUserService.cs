using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MoneyGrowth.Api.Auth;
using MoneyGrowth.Api.Common.DatabaseCommands;
using MoneyGrowth.Api.Common.Errors;
using MoneyGrowth.Api.Common.Pagination;
using MoneyGrowth.Api.Domain;
using MoneyGrowth.Api.Features.Settlements;
using MoneyGrowth.Api.Persistence;

namespace MoneyGrowth.Api.Features.AdminDashboard;

public sealed class AdminUserService(
    AppDbContext db,
    UserManager<AppUser> userManager,
    RoleManager<IdentityRole<Guid>> roleManager,
    TimeProvider timeProvider) : IAdminUserService
{
    private static readonly string[] AssignableRoles = [Roles.User, Roles.Admin];

    public async Task<PagedResult<AdminUserResponse>> GetUsersAsync(
        string? search,
        string? role,
        bool? isActive,
        int? page,
        int? pageSize,
        CancellationToken ct)
    {
        (int normalizedPage, int normalizedSize) = Paging.Normalize(page, pageSize);
        IQueryable<AppUser> query = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            string term = search.Trim().ToLowerInvariant();
            query = query.Where(user =>
                (user.Email != null && user.Email.ToLower().Contains(term)) ||
                (user.DisplayName != null && user.DisplayName.ToLower().Contains(term)) ||
                (user.PhoneNumber != null && user.PhoneNumber.Contains(search.Trim())));
        }

        if (!string.IsNullOrWhiteSpace(role))
        {
            IdentityRole<Guid>? selectedRole = await roleManager.FindByNameAsync(role.Trim());
            if (selectedRole is null)
            {
                return new PagedResult<AdminUserResponse>([], normalizedPage, normalizedSize, 0);
            }

            query = query.Where(user => db.UserRoles.Any(userRole =>
                userRole.UserId == user.Id && userRole.RoleId == selectedRole.Id));
        }

        if (isActive is { } active)
        {
            query = query.Where(user => user.IsActive == active);
        }

        int totalCount = await query.CountAsync(ct);
        List<AppUser> users = await query
            .OrderBy(user => user.Id)
            .Skip((int)Math.Min((long)(normalizedPage - 1) * normalizedSize, int.MaxValue))
            .Take(normalizedSize)
            .ToListAsync(ct);

        var responses = new List<AdminUserResponse>(users.Count);
        foreach (AppUser user in users)
        {
            responses.Add(await ToUserResponseAsync(user, ct));
        }

        return new PagedResult<AdminUserResponse>(
            responses,
            normalizedPage,
            normalizedSize,
            totalCount);
    }

    public async Task<AdminUserDetailsResponse> GetUserAsync(Guid userId, CancellationToken ct)
    {
        AppUser? user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.Id == userId, ct);
        if (user is null)
        {
            throw new NotFoundException("The user was not found.");
        }

        List<UserCardStatus> cardStatuses = await db.UserCards.AsNoTracking()
            .Where(card => card.UserId == userId)
            .Select(card => card.Status)
            .ToListAsync(ct);
        var cards = new AdminUserCardSummary(
            cardStatuses.Count,
            cardStatuses.Count(status => status == UserCardStatus.PendingPayment),
            cardStatuses.Count(status => status == UserCardStatus.Active),
            cardStatuses.Count(status => status == UserCardStatus.Expired),
            cardStatuses.Count(status => status == UserCardStatus.Cancelled));

        List<Redemption> redemptions = await db.Redemptions.AsNoTracking()
            .Include(redemption => redemption.Provider)
            .Include(redemption => redemption.Branch)
            .Where(redemption => redemption.UserId == userId)
            .OrderByDescending(redemption => redemption.CreatedAt)
            .Take(5)
            .ToListAsync(ct);
        IReadOnlyList<AdminUserRedemptionSummary> recentRedemptions = redemptions
            .Select(redemption => new AdminUserRedemptionSummary(
                redemption.Id,
                redemption.CreatedAt,
                redemption.Provider.Name,
                redemption.Branch.Name,
                redemption.TotalAmount,
                redemption.Status))
            .ToList();

        return new AdminUserDetailsResponse(
            await ToUserResponseAsync(user, ct),
            cards,
            recentRedemptions);
    }

    public async Task DisableAsync(
        Guid adminUserId,
        Guid userId,
        DisableUserRequest request,
        CancellationToken ct)
    {
        if (adminUserId == userId)
        {
            throw new ConflictException("An administrator cannot disable their own account.");
        }

        await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
        {
            AppUser? user = await db.Users.FirstOrDefaultAsync(candidate => candidate.Id == userId, ct);
            if (user is null)
            {
                throw new NotFoundException("The user was not found.");
            }

            if (!user.IsActive)
            {
                return;
            }

            if (await userManager.IsInRoleAsync(user, Roles.Admin) &&
                await CountActiveAdminsAsync(ct) <= 1)
            {
                throw new ConflictException("The last active administrator cannot be disabled.");
            }

            user.IsActive = false;
            DateTimeOffset now = timeProvider.GetUtcNow();
            await db.RefreshTokens
                .Where(token => token.UserId == user.Id && token.RevokedAt == null)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(token => token.RevokedAt, (DateTimeOffset?)now),
                    ct);
            db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                adminUserId,
                "UserDisabled",
                nameof(AppUser),
                user.Id,
                new { UserId = user.Id, ReasonProvided = !string.IsNullOrWhiteSpace(request.Reason) }));
            await db.SaveChangesAsync(ct);
        }, ct, IsolationLevel.Serializable);
    }

    public async Task EnableAsync(Guid adminUserId, Guid userId, CancellationToken ct)
    {
        await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
        {
            AppUser? user = await db.Users.FirstOrDefaultAsync(candidate => candidate.Id == userId, ct);
            if (user is null)
            {
                throw new NotFoundException("The user was not found.");
            }

            if (!user.IsActive)
            {
                user.IsActive = true;
                db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                    adminUserId,
                    "UserEnabled",
                    nameof(AppUser),
                    user.Id,
                    new { UserId = user.Id }));
                await db.SaveChangesAsync(ct);
            }
        }, ct, IsolationLevel.Serializable);
    }

    public async Task<IReadOnlyList<string>> SetRolesAsync(
        Guid adminUserId,
        Guid userId,
        SetUserRolesRequest request,
        CancellationToken ct)
    {
        string[] requestedRoles = request.Roles
            .Select(role => role.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (requestedRoles.Any(role =>
            !AssignableRoles.Contains(role, StringComparer.OrdinalIgnoreCase)))
        {
            throw new AppException(
                StatusCodes.Status400BadRequest,
                "Invalid roles",
                "Only User and Admin roles can be assigned here. Provider and Cashier roles are managed through their feature endpoints.");
        }

        string[] canonicalRoles = AssignableRoles
            .Where(allowed => requestedRoles.Contains(allowed, StringComparer.OrdinalIgnoreCase))
            .ToArray();
        return await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
        {
                AppUser? user = await db.Users.FirstOrDefaultAsync(candidate => candidate.Id == userId, ct);
                if (user is null)
                {
                    throw new NotFoundException("The user was not found.");
                }

                IList<string> existingRoles = await userManager.GetRolesAsync(user);
                bool wasAdmin = existingRoles.Contains(Roles.Admin, StringComparer.OrdinalIgnoreCase);
                bool willBeAdmin = canonicalRoles.Contains(Roles.Admin, StringComparer.OrdinalIgnoreCase);
                if (user.IsActive && wasAdmin && !willBeAdmin && await CountActiveAdminsAsync(ct) <= 1)
                {
                    throw new ConflictException("The last active administrator role cannot be removed.");
                }

                string[] rolesToRemove = existingRoles
                    .Where(existing =>
                        AssignableRoles.Contains(existing, StringComparer.OrdinalIgnoreCase) &&
                        !canonicalRoles.Contains(existing, StringComparer.OrdinalIgnoreCase))
                    .ToArray();
                string[] rolesToAdd = canonicalRoles
                    .Where(requested => !existingRoles.Contains(requested, StringComparer.OrdinalIgnoreCase))
                    .ToArray();

                if (rolesToRemove.Length > 0)
                {
                    IdentityResult removed = await userManager.RemoveFromRolesAsync(user, rolesToRemove);
                    EnsureIdentitySuccess(removed);
                }

                if (rolesToAdd.Length > 0)
                {
                    IdentityResult added = await userManager.AddToRolesAsync(user, rolesToAdd);
                    EnsureIdentitySuccess(added);
                }

                if (rolesToRemove.Length > 0 || rolesToAdd.Length > 0)
                {
                    db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                        adminUserId,
                        "UserRolesChanged",
                        nameof(AppUser),
                        user.Id,
                        new
                        {
                            UserId = user.Id,
                            PreviousRoles = existingRoles.Order(StringComparer.Ordinal),
                            NewRoles = existingRoles
                                .Where(existing => !rolesToRemove.Contains(existing, StringComparer.OrdinalIgnoreCase))
                                .Concat(rolesToAdd)
                                .Order(StringComparer.Ordinal)
                        }));
                    await db.SaveChangesAsync(ct);
                }

                return existingRoles
                    .Where(existing => !rolesToRemove.Contains(existing, StringComparer.OrdinalIgnoreCase))
                    .Concat(rolesToAdd)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Order(StringComparer.Ordinal)
                    .ToArray();
        }, ct, IsolationLevel.Serializable);
    }

    public async Task<ResetUserPasswordResponse> ResetPasswordAsync(
        Guid adminUserId,
        Guid userId,
        CancellationToken ct)
    {
        try
        {
            return await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
            {
                AppUser? user = await db.Users.FirstOrDefaultAsync(
                    candidate => candidate.Id == userId,
                    ct);
                if (user is null)
                {
                    throw new NotFoundException("The user was not found.");
                }

                string temporaryPassword = TemporaryPasswordGenerator.Generate();
                string resetToken = await userManager.GeneratePasswordResetTokenAsync(user);
                IdentityResult reset = await userManager.ResetPasswordAsync(
                    user,
                    resetToken,
                    temporaryPassword);
                if (!reset.Succeeded)
                {
                    throw new AppException(
                        StatusCodes.Status400BadRequest,
                        "Password reset failed",
                        "The temporary password could not be assigned.");
                }

                user.MustChangePassword = true;
                await db.SaveChangesAsync(ct);
                await db.RefreshTokens
                    .Where(token => token.UserId == user.Id && token.RevokedAt == null)
                    .ExecuteUpdateAsync(
                        setters => setters.SetProperty(
                            token => token.RevokedAt,
                            (DateTimeOffset?)timeProvider.GetUtcNow()),
                        ct);
                db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                    adminUserId,
                    "UserPasswordReset",
                    nameof(AppUser),
                    user.Id,
                    new
                    {
                        UserId = user.Id,
                        MustChangePassword = true,
                        TemporaryPasswordGenerated = true
                    }));
                await db.SaveChangesAsync(ct);
                return new ResetUserPasswordResponse(temporaryPassword);
            }, ct, IsolationLevel.Serializable);
        }
        catch (Exception exception) when (
            DatabaseExceptionClassifier.IsTransientOrConflict(exception))
        {
            throw DatabaseConflictMapper.Map(
                exception,
                "admin_password_reset",
                "The password reset conflicted with another update.");
        }
    }

    public async Task<AdminUserLedgerResponse> GetLedgerAsync(
        Guid userId,
        int? page,
        int? pageSize,
        CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(user => user.Id == userId, ct))
        {
            throw new NotFoundException("The user was not found.");
        }

        IQueryable<LedgerEntry> query = db.LedgerEntries.AsNoTracking()
            .Where(entry => entry.UserCardBalance.UserCard.UserId == userId);
        (int normalizedPage, int normalizedSize) = Paging.Normalize(page, pageSize);
        int totalCount = await query.CountAsync(ct);
        List<AdminUserLedgerEntryResponse> entries = await query
            .OrderByDescending(entry => entry.Id)
            .Skip((int)Math.Min((long)(normalizedPage - 1) * normalizedSize, int.MaxValue))
            .Take(normalizedSize)
            .Select(entry => new AdminUserLedgerEntryResponse(
                entry.Id,
                entry.UserCardBalance.UserCardId,
                entry.UserCardBalance.UserCard.PlanName,
                entry.UserCardBalance.Kind,
                entry.Type,
                entry.Amount,
                entry.BalanceAfter,
                entry.ReferenceType,
                entry.ReferenceId,
                entry.Note,
                entry.CreatedAt))
            .ToListAsync(ct);

        return new AdminUserLedgerResponse(entries, normalizedPage, normalizedSize, totalCount);
    }

    private async Task<AdminUserResponse> ToUserResponseAsync(AppUser user, CancellationToken ct)
    {
        IList<string> roles = await userManager.GetRolesAsync(user);
        return new AdminUserResponse(
            user.Id,
            user.Email ?? string.Empty,
            user.DisplayName,
            user.PhoneNumber,
            user.IsActive,
            user.CreatedAt,
            roles.Order(StringComparer.Ordinal).ToArray());
    }

    private async Task<int> CountActiveAdminsAsync(CancellationToken ct)
    {
        IdentityRole<Guid>? adminRole = await roleManager.FindByNameAsync(Roles.Admin);
        if (adminRole is null)
        {
            return 0;
        }

        return await db.Users.CountAsync(user =>
            user.IsActive &&
            db.UserRoles.Any(userRole =>
                userRole.UserId == user.Id && userRole.RoleId == adminRole.Id),
            ct);
    }

    private static void EnsureIdentitySuccess(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new AppException(
                StatusCodes.Status400BadRequest,
                "User update failed",
                "The requested user roles could not be updated.");
        }
    }
}
