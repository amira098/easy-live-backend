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

    public DateTimeOffset CreatedAt { get; set; }
}
