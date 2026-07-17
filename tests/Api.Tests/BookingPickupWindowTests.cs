using Api.Domain;
using Api.Modules.Booking;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace Api.Tests;

public class BookingPickupWindowTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 13, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Evaluate_ShouldAllowExactMinimumLeadTime()
    {
        var window = CreateWindow();
        var pickup = ToTbilisi(Now.AddHours(24));

        window.Evaluate(pickup.Date, pickup.Time).Should().Be(PickupWindowResult.Allowed);
    }

    [Fact]
    public void Evaluate_ShouldRejectPickupInsideMinimumLeadTime()
    {
        var window = CreateWindow();
        var pickup = ToTbilisi(Now.AddHours(24).AddMinutes(-1));

        window.Evaluate(pickup.Date, pickup.Time).Should().Be(PickupWindowResult.TooSoon);
    }

    [Fact]
    public void Evaluate_ShouldAllowExactMaximumHorizon()
    {
        var window = CreateWindow();
        var pickup = ToTbilisi(Now.AddDays(180));

        window.Evaluate(pickup.Date, pickup.Time).Should().Be(PickupWindowResult.Allowed);
    }

    [Fact]
    public void Evaluate_ShouldRejectPickupBeyondMaximumHorizon()
    {
        var window = CreateWindow();
        var pickup = ToTbilisi(Now.AddDays(180).AddMinutes(1));

        window.Evaluate(pickup.Date, pickup.Time).Should().Be(PickupWindowResult.TooFar);
    }

    [Fact]
    public void SelectableDates_ShouldSpanFromLeadTimeDateToHorizonDate()
    {
        var window = CreateWindow();

        var (earliest, latest) = window.SelectableDates();

        // Tbilisi is UTC+4: 2026-07-13 10:00Z + 24 h is 2026-07-14 14:00 local.
        earliest.Should().Be(new DateOnly(2026, 7, 14));
        latest.Should().Be(new DateOnly(2027, 1, 9));
    }

    [Fact]
    public void SelectableDates_ShouldAgreeWithEvaluate_AtBothBounds()
    {
        var window = CreateWindow();
        var (earliest, latest) = window.SelectableDates();

        // Late enough in the day to clear the lead time on the earliest date.
        window.Evaluate(earliest, new TimeOnly(23, 0)).Should().Be(PickupWindowResult.Allowed);
        window.Evaluate(earliest.AddDays(-1), new TimeOnly(23, 0)).Should().Be(PickupWindowResult.TooSoon);
        window.Evaluate(latest, new TimeOnly(0, 30)).Should().Be(PickupWindowResult.Allowed);
        window.Evaluate(latest.AddDays(1), new TimeOnly(12, 0)).Should().Be(PickupWindowResult.TooFar);
    }

    private static BookingPickupWindow CreateWindow() => new(
        Options.Create(new BookingOptions
        {
            MinLeadTimeHours = 24,
            MaxBookingHorizonDays = 180,
        }),
        new FixedTimeProvider(Now));

    private static (DateOnly Date, TimeOnly Time) ToTbilisi(DateTimeOffset instant)
    {
        var local = TimeZoneInfo.ConvertTime(instant, TbilisiTime.Zone);
        return (DateOnly.FromDateTime(local.DateTime), TimeOnly.FromDateTime(local.DateTime));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
