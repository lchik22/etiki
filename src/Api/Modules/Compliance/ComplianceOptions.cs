namespace Api.Modules.Compliance;

public sealed class ComplianceOptions
{
    public const string SectionName = "Compliance";

    public string TermsPolicyVersion { get; set; } = "";

    public string PrivacyPolicyVersion { get; set; } = "";
}
