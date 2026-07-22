using Api.Infrastructure.Outbox;

namespace Api.Modules.Reviews;

public static class ReviewsModule
{
    public static IServiceCollection AddReviewsModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<ReviewOptions>()
            .Bind(configuration.GetSection(ReviewOptions.SectionName))
            .Validate(options => options.InvitationDelayHours > 0,
                "Reviews:InvitationDelayHours must be greater than zero.")
            .Validate(options => options.TokenLifetimeDays > 0,
                "Reviews:TokenLifetimeDays must be greater than zero.")
            .Validate(options => options.SweepBatchSize > 0,
                "Reviews:SweepBatchSize must be greater than zero.")
            .ValidateOnStart();

        services.AddSingleton<IReviewLinkService, ReviewLinkService>();
        services.AddScoped<IReviewSubmissionService, ReviewSubmissionService>();
        services.AddScoped<IReviewModerationService, ReviewModerationService>();
        services.AddScoped<IReviewSweepService, ReviewSweepService>();
        services.AddScoped<IOutboxMessageHandler, ReviewEmailOutboxHandler>();
        return services;
    }
}
