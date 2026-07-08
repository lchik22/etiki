namespace Api.Modules.Identity;

public static class IdentityEndpoints
{
    public static IEndpointRouteBuilder MapIdentityEndpoints(this IEndpointRouteBuilder app)
    {
        // Registration, login, and token-refresh endpoints are added with the identity feature.
        return app;
    }
}
