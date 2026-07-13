using FluentValidation;

namespace Api.Modules.Booking;

public sealed record UpdateDriverProfileRequest(
    string DisplayName,
    string? BioEn,
    string[] Languages);

public sealed class UpdateDriverProfileRequestValidator : AbstractValidator<UpdateDriverProfileRequest>
{
    public UpdateDriverProfileRequestValidator()
    {
        RuleFor(request => request.DisplayName)
            .Must(value => !string.IsNullOrWhiteSpace(value))
            .WithMessage("Display name is required.")
            .MaximumLength(128);
        RuleFor(request => request.BioEn)
            .MaximumLength(2_048);
        RuleFor(request => request.Languages)
            .NotNull()
            .Must(languages => languages.Length <= 20)
            .WithMessage("At most 20 languages can be listed.");
        RuleForEach(request => request.Languages)
            .NotEmpty()
            .MaximumLength(16);
    }
}
