namespace Api.Modules.Compliance;

public static class ComplianceModule
{
    public static IServiceCollection AddComplianceModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<ComplianceOptions>()
            .Bind(configuration.GetSection(ComplianceOptions.SectionName))
            .Validate(
                options => IsVersion(options.TermsPolicyVersion),
                "Compliance:TermsPolicyVersion must be 1 to 64 characters.")
            .Validate(
                options => IsVersion(options.PrivacyPolicyVersion),
                "Compliance:PrivacyPolicyVersion must be 1 to 64 characters.")
            .ValidateOnStart();
        services.AddScoped<IConsentRecorder, ConsentRecorder>();
        return services;
    }

    private static bool IsVersion(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 64;
}
