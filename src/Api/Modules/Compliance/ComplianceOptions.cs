namespace Api.Modules.Compliance;

public sealed class ComplianceOptions
{
    public const string SectionName = "Compliance";

    public string TermsPolicyVersion { get; set; } = "";

    public string PrivacyPolicyVersion { get; set; } = "";

    /// <summary>Zero disables document retention until the legal period is confirmed.</summary>
    public int KycDocumentRetentionMonths { get; set; }

    public bool KycRetentionDryRun { get; set; } = true;

    public int KycRetentionBatchSize { get; set; } = 100;
}
