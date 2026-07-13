using System.Text.Json;
using Api.Modules.Booking;
using FluentAssertions;

namespace Api.Tests;

public class BookingPriceSnapshotTests
{
    [Fact]
    public void Calculate_ShouldAddRouteAndAddOns_AndOrderSnapshotDeterministically()
    {
        var snapshot = BookingPriceSnapshot.Calculate(
            new RoutePriceSnapshot("test-route", "Test Route", 12_550),
            new VehicleClassPriceSnapshot("sedan", "Sedan"),
            [
                new AddOnPriceSnapshot("wifi", "Wi-Fi", 1_000),
                new AddOnPriceSnapshot("child_seat", "Child seat", 500),
            ]);

        snapshot.TotalTetri.Should().Be(14_050);
        snapshot.AddOns.Select(addOn => addOn.Code).Should().Equal("child_seat", "wifi");
        snapshot.SchemaVersion.Should().Be(1);
    }

    [Fact]
    public void ToJson_ShouldUseTheStableBookingSnapshotShape()
    {
        var snapshot = BookingPriceSnapshot.Calculate(
            new RoutePriceSnapshot("test-route", "Test Route", 12_550),
            new VehicleClassPriceSnapshot("sedan", "Sedan"),
            [new AddOnPriceSnapshot("child_seat", "Child seat", 500)]);

        using var document = JsonDocument.Parse(snapshot.ToJson());
        var root = document.RootElement;

        root.GetProperty("schemaVersion").GetInt32().Should().Be(1);
        root.GetProperty("route").GetProperty("priceTetri").GetInt32().Should().Be(12_550);
        root.GetProperty("vehicleClass").GetProperty("code").GetString().Should().Be("sedan");
        root.GetProperty("addOns")[0].GetProperty("code").GetString().Should().Be("child_seat");
        root.GetProperty("totalTetri").GetInt32().Should().Be(13_050);
    }

    [Fact]
    public void Calculate_ShouldRejectNegativeCatalogPrices()
    {
        var act = () => BookingPriceSnapshot.Calculate(
            new RoutePriceSnapshot("test-route", "Test Route", 12_550),
            new VehicleClassPriceSnapshot("sedan", "Sedan"),
            [new AddOnPriceSnapshot("invalid", "Invalid", -1)]);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Calculate_ShouldRejectTotalsOutsideIntegerTetriRange()
    {
        var act = () => BookingPriceSnapshot.Calculate(
            new RoutePriceSnapshot("test-route", "Test Route", int.MaxValue),
            new VehicleClassPriceSnapshot("sedan", "Sedan"),
            [new AddOnPriceSnapshot("extra", "Extra", 1)]);

        act.Should().Throw<OverflowException>();
    }
}
