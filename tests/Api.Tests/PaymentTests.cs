using Api.Domain;
using FluentAssertions;

namespace Api.Tests;

public sealed class PaymentTests
{
    public static TheoryData<PaymentStatus, PaymentStatus> AllowedTransitions => new()
    {
        { PaymentStatus.Created, PaymentStatus.Pending },
        { PaymentStatus.Created, PaymentStatus.Authorized },
        { PaymentStatus.Created, PaymentStatus.Captured },
        { PaymentStatus.Created, PaymentStatus.Failed },
        { PaymentStatus.Created, PaymentStatus.Voided },
        { PaymentStatus.Pending, PaymentStatus.Authorized },
        { PaymentStatus.Pending, PaymentStatus.Captured },
        { PaymentStatus.Pending, PaymentStatus.Failed },
        { PaymentStatus.Pending, PaymentStatus.Voided },
        { PaymentStatus.Authorized, PaymentStatus.Captured },
        { PaymentStatus.Authorized, PaymentStatus.Voided },
        { PaymentStatus.Captured, PaymentStatus.Voided },
    };

    public static IEnumerable<object[]> DisallowedTransitions()
    {
        var allowed = AllowedTransitions
            .Select(row => ((PaymentStatus)row[0], (PaymentStatus)row[1]))
            .ToHashSet();

        foreach (var from in Enum.GetValues<PaymentStatus>())
        {
            foreach (var to in Enum.GetValues<PaymentStatus>())
            {
                if (!allowed.Contains((from, to)))
                {
                    yield return [from, to];
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(AllowedTransitions))]
    public void TransitionMatrix_ShouldAllowForwardAndTerminalTransitions(
        PaymentStatus from,
        PaymentStatus to)
    {
        PaymentTransitionMatrix.CanAdvance(from, to).Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(DisallowedTransitions))]
    public void TransitionMatrix_ShouldRejectDuplicateBackwardAndTerminalTransitions(
        PaymentStatus from,
        PaymentStatus to)
    {
        PaymentTransitionMatrix.CanAdvance(from, to).Should().BeFalse();
    }

    [Fact]
    public void TryAdvanceTo_ShouldSetAuthorizationAndCaptureTimestamps_WhenStatesAreSkipped()
    {
        var payment = new Payment
        {
            Status = PaymentStatus.Created,
            UpdatedAtUtc = new DateTime(2026, 7, 20, 8, 0, 0, DateTimeKind.Utc),
        };
        var resolvedAt = new DateTime(2026, 7, 20, 9, 0, 0, DateTimeKind.Utc);

        var advanced = payment.TryAdvanceTo(PaymentStatus.Captured, resolvedAt);

        advanced.Should().BeTrue();
        payment.Status.Should().Be(PaymentStatus.Captured);
        payment.AuthorizedAtUtc.Should().Be(resolvedAt);
        payment.CapturedAtUtc.Should().Be(resolvedAt);
        payment.UpdatedAtUtc.Should().Be(resolvedAt);
    }

    [Fact]
    public void TryAdvanceTo_ShouldLeaveRowUnchanged_WhenCallbackIsNonAdvancing()
    {
        var originalTimestamp = new DateTime(2026, 7, 20, 8, 0, 0, DateTimeKind.Utc);
        var payment = new Payment
        {
            Status = PaymentStatus.Captured,
            AuthorizedAtUtc = originalTimestamp,
            CapturedAtUtc = originalTimestamp,
            UpdatedAtUtc = originalTimestamp,
        };

        var advanced = payment.TryAdvanceTo(
            PaymentStatus.Authorized,
            originalTimestamp.AddMinutes(5));

        advanced.Should().BeFalse();
        payment.Status.Should().Be(PaymentStatus.Captured);
        payment.AuthorizedAtUtc.Should().Be(originalTimestamp);
        payment.CapturedAtUtc.Should().Be(originalTimestamp);
        payment.UpdatedAtUtc.Should().Be(originalTimestamp);
    }

    [Fact]
    public void TryAdvanceTo_ShouldRejectNonUtcTimestamp()
    {
        var payment = new Payment();

        var act = () => payment.TryAdvanceTo(
            PaymentStatus.Pending,
            new DateTime(2026, 7, 20, 9, 0, 0, DateTimeKind.Local));

        act.Should().Throw<ArgumentException>();
    }
}
