using Api.Domain;
using FluentAssertions;

namespace Api.Tests;

public class BookingTransitionMatrixTests
{
    private static readonly BookingStatus[] AllStatuses = Enum.GetValues<BookingStatus>();

    /// <summary>
    /// The complete set of legal transitions, restated independently of the
    /// implementation so any drift in either direction fails the exhaustive
    /// matrix check below.
    /// </summary>
    private static readonly HashSet<(BookingStatus From, BookingStatus To)> ExpectedLegal =
    [
        (BookingStatus.PendingPayment, BookingStatus.PendingConfirmation),
        (BookingStatus.PendingPayment, BookingStatus.Abandoned),
        (BookingStatus.PendingConfirmation, BookingStatus.Confirmed),
        (BookingStatus.PendingConfirmation, BookingStatus.Declined),
        (BookingStatus.PendingConfirmation, BookingStatus.Expired),
        (BookingStatus.PendingConfirmation, BookingStatus.CancelledByTraveler),
        (BookingStatus.Confirmed, BookingStatus.Confirmed),
        (BookingStatus.Confirmed, BookingStatus.Completed),
        (BookingStatus.Confirmed, BookingStatus.CancelledByTraveler),
        (BookingStatus.Confirmed, BookingStatus.CancelledByDriver),
    ];

    public static TheoryData<BookingStatus, BookingStatus> AllPairs()
    {
        var data = new TheoryData<BookingStatus, BookingStatus>();
        foreach (var from in AllStatuses)
        {
            foreach (var to in AllStatuses)
            {
                data.Add(from, to);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AllPairs))]
    public void IsLegal_ShouldMatchExpectedMatrix_ForEveryStatusPair(BookingStatus from, BookingStatus to)
    {
        BookingTransitionMatrix.IsLegal(from, to).Should().Be(
            ExpectedLegal.Contains((from, to)),
            $"transition {from} -> {to} must {(ExpectedLegal.Contains((from, to)) ? "be" : "not be")} legal");
    }

    [Fact]
    public void IsLegal_ShouldRejectConfirmAfterExpiry()
    {
        BookingTransitionMatrix.IsLegal(BookingStatus.Expired, BookingStatus.Confirmed).Should().BeFalse();
    }

    [Fact]
    public void IsLegal_ShouldAllowSelfTransitionOnlyForConfirmed()
    {
        foreach (var status in AllStatuses)
        {
            BookingTransitionMatrix.IsLegal(status, status).Should().Be(
                status == BookingStatus.Confirmed,
                $"{status} -> {status} is legal only for reassignment of a confirmed booking");
        }
    }

    [Fact]
    public void IsTerminal_ShouldMatchStatesWithNoOutgoingTransitions()
    {
        foreach (var status in AllStatuses)
        {
            var hasOutgoing = AllStatuses.Any(to => BookingTransitionMatrix.IsLegal(status, to));
            BookingTransitionMatrix.IsTerminal(status).Should().Be(
                !hasOutgoing, $"{status} terminality must agree with the matrix");
        }
    }

    [Fact]
    public void IsInitial_ShouldAllowOnlyPaymentAndConfirmationEntry()
    {
        foreach (var status in AllStatuses)
        {
            BookingTransitionMatrix.IsInitial(status).Should().Be(
                status is BookingStatus.PendingPayment or BookingStatus.PendingConfirmation,
                $"{status} as a creation status");
        }
    }
}

public class TbilisiTimeTests
{
    [Fact]
    public void ToUtc_ShouldShiftGeorgianLocalTimeBackFourHours()
    {
        var utc = TbilisiTime.ToUtc(new DateOnly(2026, 8, 15), new TimeOnly(10, 30));

        utc.Should().Be(new DateTime(2026, 8, 15, 6, 30, 0, DateTimeKind.Utc));
        utc.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public void ToUtc_ShouldCrossToPreviousDay_WhenPickupIsBeforeFourAm()
    {
        var utc = TbilisiTime.ToUtc(new DateOnly(2026, 1, 1), new TimeOnly(2, 0));

        utc.Should().Be(new DateTime(2025, 12, 31, 22, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void SetPickup_ShouldKeepDateTimeAndUtcInstantConsistent()
    {
        var booking = new Api.Domain.Booking();

        booking.SetPickup(new DateOnly(2026, 9, 1), new TimeOnly(14, 0));

        booking.TravelDate.Should().Be(new DateOnly(2026, 9, 1));
        booking.PickupTime.Should().Be(new TimeOnly(14, 0));
        booking.PickupAtUtc.Should().Be(new DateTime(2026, 9, 1, 10, 0, 0, DateTimeKind.Utc));
    }
}
