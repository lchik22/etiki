using FluentValidation;

namespace Api.Modules.Reviews;

public sealed record SubmitReviewRequest(string Token, int Rating, string Text);

public sealed class SubmitReviewRequestValidator : AbstractValidator<SubmitReviewRequest>
{
    public SubmitReviewRequestValidator()
    {
        RuleFor(request => request.Token).NotEmpty().MaximumLength(4096);
        RuleFor(request => request.Rating).InclusiveBetween(1, 5);
        RuleFor(request => request.Text).NotEmpty().MaximumLength(2000);
    }
}

public sealed record RejectReviewRequest(string Reason);

public sealed class RejectReviewRequestValidator : AbstractValidator<RejectReviewRequest>
{
    public RejectReviewRequestValidator()
    {
        RuleFor(request => request.Reason).NotEmpty().MaximumLength(512);
    }
}
