namespace Api.Domain;

/// <summary>The fixed role set. Roles are seeded at startup and never created at runtime.</summary>
public static class RoleNames
{
    public const string Traveler = "Traveler";
    public const string Driver = "Driver";
    public const string Admin = "Admin";

    public static readonly string[] All = [Traveler, Driver, Admin];
}
