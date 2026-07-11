using Api.Domain;
using Microsoft.AspNetCore.Authorization;

namespace Api.Modules.Identity;

/// <summary>
/// Named authorization policies. Endpoints reference these instead of raw role
/// strings so a policy's meaning can evolve (e.g. claims requirements) in one place.
/// </summary>
public static class AuthPolicies
{
    public const string Admin = "Admin";
    public const string Driver = "Driver";

    public static void Configure(AuthorizationOptions options)
    {
        options.AddPolicy(Admin, policy => policy.RequireRole(RoleNames.Admin));
        options.AddPolicy(Driver, policy => policy.RequireRole(RoleNames.Driver));
    }
}
