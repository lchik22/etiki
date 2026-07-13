using Api.Domain;
using Api.Modules.Booking;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace Api.Tests;

public class BookingRefundCalculatorTests
{
    private static readonly DateTime CancelledAtUtc =
        new(2026, 7, 13, 12, 0, 0, DateTimeKind.Utc);

    public static TheoryData<TimeSpan, int> ConfirmedTiers => new()
    {
        { TimeSpan.FromHours(48) + TimeSpan.FromTicks(1), 25_001 },
        { TimeSpan.FromHours(48), 25_001 },
        { TimeSpan.FromHours(48) - TimeSpan.FromTicks(1), 12_501 },
        { TimeSpan.FromHours(24) + TimeSpan.FromTicks(1), 12_501 },
        { TimeSpan.FromHours(24), 12_501 },
        { TimeSpan.FromHours(24) - TimeSpan.FromTicks(1), 0 },
    };

    [Theory]
    [MemberData(nameof(ConfirmedTiers))]
    public void Calculate_ShouldApplyExactConfirmedBoundaries(
        TimeSpan timeUntilPickup,
        int expectedRefundTetri)
    {
        var calculator = CreateCalculator();

        var result = calculator.Calculate(
            25_001,
            BookingStatus.Confirmed,
            CancelledAtUtc + timeUntilPickup,
            CancelledAtUtc,
            BookingCancellationCause.Traveler);

        result.Should().Be(expectedRefundTetri);
    }

    [Fact]
    public void Calculate_ShouldAlwaysFullyRefundBeforeDriverConfirmation()
    {
        var calculator = CreateCalculator();

        var result = calculator.Calculate(
            25_001,
            BookingStatus.PendingConfirmation,
            CancelledAtUtc.AddHours(1),
            CancelledAtUtc,
            BookingCancellationCause.Traveler);

        result.Should().Be(25_001);
    }

    [Theory]
    [InlineData(BookingStatus.Confirmed)]
    [InlineData(BookingStatus.Declined)]
    [InlineData(BookingStatus.Expired)]
    [InlineData(BookingStatus.CancelledByDriver)]
    public void Calculate_ShouldFullyRefundDriverOrSystemCause_AtAnyTime(BookingStatus status)
    {
        var calculator = CreateCalculator();

        var result = calculator.Calculate(
            25_001,
            status,
            CancelledAtUtc.AddHours(-1),
            CancelledAtUtc,
            BookingCancellationCause.DriverOrSystem);

        result.Should().Be(25_001);
    }

    [Fact]
    public void Calculate_ShouldHonorConfiguredThresholdsAndPercentage()
    {
        var calculator = CreateCalculator(new BookingOptions
        {
            CancellationFullRefundHours = 72,
            CancellationPartialRefundHours = 36,
            CancellationPartialRefundPct = 25,
        });

        var result = calculator.Calculate(
            10_003,
            BookingStatus.Confirmed,
            CancelledAtUtc.AddHours(40),
            CancelledAtUtc,
            BookingCancellationCause.Traveler);

        result.Should().Be(2_501);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 2)]
    public void Calculate_ShouldRoundFractionalTetriToNearestAwayFromZero(
        int totalTetri,
        int expectedRefundTetri)
    {
        var calculator = CreateCalculator();

        var result = calculator.Calculate(
            totalTetri,
            BookingStatus.Confirmed,
            CancelledAtUtc.AddHours(30),
            CancelledAtUtc,
            BookingCancellationCause.Traveler);

        result.Should().Be(expectedRefundTetri);
    }

    [Fact]
    public void Calculate_ShouldRejectTravelerCancellationFromIllegalStatus()
    {
        var calculator = CreateCalculator();

        var action = () => calculator.Calculate(
            25_001,
            BookingStatus.Completed,
            CancelledAtUtc.AddDays(2),
            CancelledAtUtc,
            BookingCancellationCause.Traveler);

        action.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Calculate_ShouldRejectNegativeTotal()
    {
        var calculator = CreateCalculator();

        var action = () => calculator.Calculate(
            -1,
            BookingStatus.PendingConfirmation,
            CancelledAtUtc.AddDays(2),
            CancelledAtUtc,
            BookingCancellationCause.Traveler);

        action.Should().Throw<ArgumentOutOfRangeException>();
    }

    private static BookingRefundCalculator CreateCalculator(BookingOptions? options = null) =>
        new(Options.Create(options ?? new BookingOptions()));
}
