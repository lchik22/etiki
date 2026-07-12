namespace Api.Domain;

/// <summary>
/// An add-on included in a booking, with its price frozen at submission so
/// later catalog changes never alter what the traveler agreed to pay.
/// </summary>
public class BookingAddOn
{
    public long Id { get; set; }

    public long BookingId { get; set; }

    public Booking Booking { get; set; } = null!;

    public long AddOnId { get; set; }

    public AddOn AddOn { get; set; } = null!;

    public int PriceTetri { get; set; }
}
