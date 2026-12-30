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

namespace MoneyGrowth.Api.Features.Staff;

public sealed class StaffAccountService(
    AppDbContext db,
    UserManager<AppUser> userManager,
    TimeProvider timeProvider) : IStaffAccountService
{
    public Task<StaffAccountCreatedResponse> CreateAsAdminAsync(
        Guid adminUserId,
        Guid branchId,
        CreateStaffAccountRequest request,
        CancellationToken ct)
        => CreateAsync(
            adminUserId,
            Roles.Admin,
            db.Branches.Where(branch => branch.Id == branchId),
            request,
            ct);

    public Task<StaffAccountCreatedResponse> CreateAsProviderAsync(
        Guid ownerUserId,
        Guid branchId,
        CreateStaffAccountRequest request,
        CancellationToken ct)
        => CreateAsync(
            ownerUserId,
            Roles.Provider,
            db.Branches.Where(branch =>
                branch.Id == branchId &&
                branch.Provider.OwnerUserId == ownerUserId),
            request,
            ct);

    public async Task<PagedResult<ProviderStaffResponse>> GetProviderStaffAsync(
        Guid ownerUserId,
        Guid? branchId,
        bool? isActive,
        int? page,
        int? pageSize,
        CancellationToken ct)
    {
        IQueryable<StaffMember> query = db.StaffMembers
            .AsNoTracking()
            .Where(member => member.Branch.Provider.OwnerUserId == ownerUserId);
        if (branchId is { } selectedBranch)
        {
            query = query.Where(member => member.BranchId == selectedBranch);
        }

        if (isActive is { } active)
        {
            query = query.Where(member => member.IsActive == active);
        }

        return await query
            .OrderBy(member => member.User.DisplayName)
            .ThenBy(member => member.Id)
            .Select(member => new ProviderStaffResponse(
                member.Id,
                member.UserId,
                member.BranchId,
                member.Branch.Name,
                member.User.DisplayName,
                member.User.Email,
                member.User.PhoneNumber,
                member.Role,
                member.IsActive,
                member.User.IsActive,
                member.User.MustChangePassword,
                // Must match IsManagedByProviderAsync.
                !db.StaffMembers.Any(other =>
                    other.UserId == member.UserId &&
                    other.Branch.ProviderId != member.Branch.ProviderId) &&
                !db.UserRoles.Any(userRole =>
                    userRole.UserId == member.UserId &&
                    db.Roles.Any(role => role.Id == userRole.RoleId && role.Name != Roles.Cashier)),
                member.CreatedAt))
            .ToPagedResultAsync(page, pageSize, ct);
    }

    public Task DisableAsync(Guid ownerUserId, Guid staffId, CancellationToken ct)
        => ExecuteAsync(
            "staff_disable",
            async () =>
            {
                StaffMember staff = await GetOwnedStaffAsync(ownerUserId, staffId, ct);
                AppUser user = staff.User;
                Guid providerId = staff.Branch.ProviderId;

                // Redemption requires exactly one active assignment, so leaving a second one active at this
                // provider could grant the person redemption rights instead of removing them.
                List<StaffMember> activeAssignments = await db.StaffMembers
                    .Where(member =>
                        member.UserId == user.Id &&
                        member.IsActive &&
                        member.Branch.ProviderId == providerId)
                    .ToListAsync(ct);
                bool disableAccount = user.IsActive && await IsManagedByProviderAsync(user, providerId, ct);
                if (activeAssignments.Count == 0 && !disableAccount)
                {
                    return true;
                }

                foreach (StaffMember assignment in activeAssignments)
                {
                    assignment.IsActive = false;
                }

                if (disableAccount)
                {
                    user.IsActive = false;
                    user.DisabledByProviderId = providerId;
                }

                await db.RevokeRefreshTokensAsync(user.Id, timeProvider.GetUtcNow(), ct);
                AddStaffAudit(ownerUserId, "StaffDisabled", staff, new
                {
                    ActorRole = Roles.Provider,
                    StaffMemberId = staff.Id,
                    UserId = user.Id,
                    ProviderId = providerId,
                    staff.BranchId,
                    AccountDisabled = disableAccount
                });
                await db.SaveChangesAsync(ct);
                return true;
            },
            ct);

    public Task EnableAsync(Guid ownerUserId, Guid staffId, CancellationToken ct)
        => ExecuteAsync(
            "staff_enable",
            async () =>
            {
                StaffMember staff = await GetOwnedStaffAsync(ownerUserId, staffId, ct);
                AppUser user = staff.User;
                Guid providerId = staff.Branch.ProviderId;
                if (!user.IsActive && user.DisabledByProviderId != providerId)
                {
                    throw new ConflictException(
                        "This account was not disabled by your provider. Contact an administrator to enable it.",
                        "StaffAccountDisabled");
                }

                if (staff.IsActive && user.IsActive)
                {
                    return true;
                }

                if (await db.StaffMembers.AnyAsync(
                    member => member.UserId == user.Id && member.Id != staff.Id && member.IsActive,
                    ct))
                {
                    throw new ConflictException(
                        "This person already has another active branch assignment.",
                        "StaffAlreadyAssigned");
                }

                bool accountEnabled = !user.IsActive;
                staff.IsActive = true;
                user.IsActive = true;
                user.DisabledByProviderId = null;
                AddStaffAudit(ownerUserId, "StaffEnabled", staff, new
                {
                    ActorRole = Roles.Provider,
                    StaffMemberId = staff.Id,
                    UserId = user.Id,
                    ProviderId = providerId,
                    staff.BranchId,
                    AccountEnabled = accountEnabled
                });
                await db.SaveChangesAsync(ct);
                return true;
            },
            ct);

    public Task<StaffPasswordResetResponse> ResetPasswordAsync(
        Guid ownerUserId,
        Guid staffId,
        CancellationToken ct)
        => ExecuteAsync(
            "staff_password_reset",
            async () =>
            {
                StaffMember staff = await GetOwnedStaffAsync(ownerUserId, staffId, ct);
                AppUser user = staff.User;
                Guid providerId = staff.Branch.ProviderId;
                if (!await IsManagedByProviderAsync(user, providerId, ct))
                {
                    throw new AppException(
                        StatusCodes.Status403Forbidden,
                        "Forbidden",
                        "Only an administrator can reset the password of this account.",
                        "StaffAccountNotManaged");
                }

                string temporaryPassword = await userManager.AssignTemporaryPasswordAsync(user);
                await db.RevokeRefreshTokensAsync(user.Id, timeProvider.GetUtcNow(), ct);
                AddStaffAudit(ownerUserId, "StaffPasswordReset", staff, new
                {
                    ActorRole = Roles.Provider,
                    StaffMemberId = staff.Id,
                    UserId = user.Id,
                    ProviderId = providerId,
                    staff.BranchId,
                    MustChangePassword = true,
                    TemporaryPasswordGenerated = true
                });
                await db.SaveChangesAsync(ct);
                return new StaffPasswordResetResponse(temporaryPassword);
            },
            ct);

    private async Task<StaffAccountCreatedResponse> CreateAsync(
        Guid actorUserId,
        string actorRole,
        IQueryable<Branch> allowedBranch,
        CreateStaffAccountRequest request,
        CancellationToken ct)
    {
        // Fixed before the first attempt, so a retry after an uncertain commit recognizes its own account
        // instead of reporting a duplicate and losing the password.
        Guid userId = Guid.CreateVersion7();
        Guid staffId = Guid.CreateVersion7();
        string temporaryPassword = TemporaryPasswordGenerator.Generate();
        string email = request.Email.Trim();
        string fullName = request.FullName.Trim();

        try
        {
            return await db.ExecuteInExecutionStrategyTransactionAsync(async () =>
            {
                Branch branch = await allowedBranch.AsNoTracking().FirstOrDefaultAsync(ct)
                    ?? throw new NotFoundException("The branch was not found.");
                var response = new StaffAccountCreatedResponse(
                    staffId,
                    userId,
                    branch.Id,
                    fullName,
                    email,
                    request.Phone,
                    request.Role,
                    MustChangePassword: true,
                    temporaryPassword);
                if (await db.StaffMembers.AnyAsync(member => member.Id == staffId, ct))
                {
                    return response;
                }

                var user = new AppUser
                {
                    Id = userId,
                    UserName = email,
                    Email = email,
                    EmailConfirmed = true,
                    MustChangePassword = true,
                    DisplayName = fullName,
                    PhoneNumber = request.Phone
                };
                EnsureCreated(await userManager.CreateAsync(user, temporaryPassword));

                // Managers use the Cashier authorization role too; StaffMember.Role tells them apart.
                EnsureCreated(await userManager.AddToRoleAsync(user, Roles.Cashier));

                db.StaffMembers.Add(new StaffMember
                {
                    Id = staffId,
                    UserId = userId,
                    BranchId = branch.Id,
                    Role = request.Role,
                    IsActive = true
                });
                db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
                    actorUserId,
                    "StaffAccountCreated",
                    nameof(StaffMember),
                    staffId,
                    new
                    {
                        ActorRole = actorRole,
                        StaffMemberId = staffId,
                        UserId = userId,
                        branch.ProviderId,
                        BranchId = branch.Id,
                        Role = request.Role.ToString(),
                        MustChangePassword = true,
                        TemporaryPasswordGenerated = true
                    }));
                await db.SaveChangesAsync(ct);
                return response;
            }, ct);
        }
        catch (Exception exception) when (DatabaseExceptionClassifier.IsUniqueViolation(exception))
        {
            // Two requests for the same email passed the Identity check together; the unique index decided.
            throw EmailAlreadyInUse();
        }
        catch (Exception exception) when (DatabaseExceptionClassifier.IsTransientOrConflict(exception))
        {
            throw DatabaseConflictMapper.Map(
                exception,
                "staff_account_creation",
                "The staff account creation conflicted with another update.");
        }
    }

    private async Task<TResult> ExecuteAsync<TResult>(
        string codePrefix,
        Func<Task<TResult>> operation,
        CancellationToken ct)
    {
        try
        {
            return await db.ExecuteInExecutionStrategyTransactionAsync(
                operation,
                ct,
                IsolationLevel.Serializable);
        }
        catch (Exception exception) when (DatabaseExceptionClassifier.IsTransientOrConflict(exception))
        {
            throw DatabaseConflictMapper.Map(
                exception,
                codePrefix,
                "The staff member was changed by another request. Reload and try again.");
        }
    }

    private async Task<StaffMember> GetOwnedStaffAsync(Guid ownerUserId, Guid staffId, CancellationToken ct)
        => await db.StaffMembers
            .Include(member => member.User)
            .Include(member => member.Branch)
            .FirstOrDefaultAsync(
                member => member.Id == staffId && member.Branch.Provider.OwnerUserId == ownerUserId,
                ct)
            ?? throw new NotFoundException("The staff member was not found.");

    /// <summary>
    /// A provider controls the whole account (password, sign-in) only when it is purely a staff account of that
    /// provider. Administrators can assign any existing user to a branch, and such a person's own account must
    /// not be taken over or locked by the provider.
    /// </summary>
    private async Task<bool> IsManagedByProviderAsync(AppUser user, Guid providerId, CancellationToken ct)
        => (await userManager.GetRolesAsync(user)).All(role => role == Roles.Cashier) &&
            !await db.StaffMembers.AnyAsync(
                member => member.UserId == user.Id && member.Branch.ProviderId != providerId,
                ct);

    private void AddStaffAudit(Guid actorUserId, string action, StaffMember staff, object details)
        => db.AdminAuditLogs.Add(AdminAuditLogFactory.Create(
            actorUserId,
            action,
            nameof(StaffMember),
            staff.Id,
            details));

    private static void EnsureCreated(IdentityResult result)
    {
        if (result.Succeeded)
        {
            return;
        }

        if (result.Errors.Any(error =>
            error.Code is nameof(IdentityErrorDescriber.DuplicateEmail) or
                nameof(IdentityErrorDescriber.DuplicateUserName)))
        {
            throw EmailAlreadyInUse();
        }

        throw new AppException(
            StatusCodes.Status400BadRequest,
            "Staff account creation failed",
            string.Join(" ", result.Errors.Select(error => error.Description)));
    }

    private static ConflictException EmailAlreadyInUse()
        => new("An account with this email already exists.", "EmailAlreadyInUse");
}
