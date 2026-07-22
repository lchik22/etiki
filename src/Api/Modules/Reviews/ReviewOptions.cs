namespace Api.Modules.Reviews;

/// <summary>Fixed review-link and post-trip timing rules.</summary>
public sealed class ReviewOptions
{
    public const string SectionName = "Reviews";

    public int InvitationDelayHours { get; set; } = 24;

    public int TokenLifetimeDays { get; set; } = 7;

    public int SweepBatchSize { get; set; } = 100;
}
