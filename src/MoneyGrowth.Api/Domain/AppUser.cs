using Microsoft.AspNetCore.Identity;

namespace MoneyGrowth.Api.Domain;

public class AppUser : IdentityUser<Guid>
{
    public AppUser()
    {
        Id = Guid.CreateVersion7();
    }

    public string? DisplayName { get; set; }

    public bool IsActive { get; set; } = true;

    public bool MustChangePassword { get; set; }

    /// <summary>
    /// Set while the account is inactive because this provider disabled its staff member. Null when an administrator
    /// disabled the account, which a provider must not be able to undo.
    /// </summary>
    public Guid? DisabledByProviderId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
