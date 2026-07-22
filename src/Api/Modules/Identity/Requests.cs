using FluentValidation;

namespace Api.Modules.Identity;

public record RegisterRequest(
    string Email,
    string Password,
    bool AcceptedTermsAndPrivacy,
    string TurnstileToken);

public record LoginRequest(string Email, string Password, string TurnstileToken);

public record VerifyEmailRequest(long UserId, string Token);

public record ResendVerificationRequest(string Email, string TurnstileToken);

public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(320);
        // Identity's password policy is authoritative; this catches the obvious early.
        RuleFor(x => x.Password).NotEmpty().MinimumLength(8).MaximumLength(128);
        RuleFor(x => x.AcceptedTermsAndPrivacy)
            .Equal(true)
            .WithMessage("Terms and privacy consent is required.");
        RuleFor(x => x.TurnstileToken).NotEmpty().MaximumLength(2048);
    }
}

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(320);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(128);
        RuleFor(x => x.TurnstileToken).NotEmpty().MaximumLength(2048);
    }
}

public sealed class VerifyEmailRequestValidator : AbstractValidator<VerifyEmailRequest>
{
    public VerifyEmailRequestValidator()
    {
        RuleFor(x => x.UserId).GreaterThan(0);
        RuleFor(x => x.Token).NotEmpty();
    }
}

public sealed class ResendVerificationRequestValidator : AbstractValidator<ResendVerificationRequest>
{
    public ResendVerificationRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(320);
        RuleFor(x => x.TurnstileToken).NotEmpty().MaximumLength(2048);
    }
}
