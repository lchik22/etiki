using Api.Domain;
using Api.Modules.Booking;
using FluentAssertions;

namespace Api.Tests;

public class DriverEarningsCalculatorTests
{
    [Theory]
    [InlineData(10_005, 12.5, CollectedBy.Platform, 1_251, 8_754)]
    [InlineData(10_005, 12.5, CollectedBy.Driver, 1_251, -1_251)]
    [InlineData(10_000, 0, CollectedBy.Platform, 0, 10_000)]
    [InlineData(10_000, 100, CollectedBy.Driver, 10_000, -10_000)]
    public void Calculate_ShouldRoundCommissionPerBooking_AndRespectCollector(
        int grossTetri,
        decimal commissionPct,
        CollectedBy collectedBy,
        int expectedCommission,
        int expectedNet)
    {
        var result = DriverEarningsCalculator.Calculate(grossTetri, commissionPct, collectedBy);

        result.Should().Be(new DriverEarningAmounts(
            grossTetri,
            expectedCommission,
            expectedNet));
    }

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(100, -0.01)]
    [InlineData(100, 100.01)]
    public void Calculate_ShouldRejectAmountsOutsideDomain(int grossTetri, decimal commissionPct)
    {
        var action = () => DriverEarningsCalculator.Calculate(
            grossTetri,
            commissionPct,
            CollectedBy.Platform);

        action.Should().Throw<ArgumentOutOfRangeException>();
    }
}
