using Microsoft.AspNetCore.Identity;

namespace Api.Domain;

/// <summary>Application user; primary keys are bigint per the database convention.</summary>
public class AppUser : IdentityUser<long>
{
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
