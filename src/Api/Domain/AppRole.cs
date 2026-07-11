using Microsoft.AspNetCore.Identity;

namespace Api.Domain;

public class AppRole : IdentityRole<long>
{
    public AppRole()
    {
    }

    public AppRole(string roleName) : base(roleName)
    {
    }
}
