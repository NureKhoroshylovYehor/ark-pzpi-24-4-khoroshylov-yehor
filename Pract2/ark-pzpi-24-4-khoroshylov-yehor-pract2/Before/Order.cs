namespace OnlineStore.Before;

public sealed class Order
{
    public string CustomerName { get; }
    public IReadOnlyList<CartItem> Items { get; }
    public int AppliedPercent { get; }
    public decimal Subtotal { get; }
    public decimal Discount { get; }
    public decimal Delivery { get; }
    public decimal Total { get; }

    internal Order(string name, IReadOnlyList<CartItem> items,
        int percent)
    {
        if (items.Count == 0)
            throw new InvalidOperationException("Кошик порожній.");

        CustomerName = name;
        Items = Array.AsReadOnly(items.ToArray());
        AppliedPercent = percent;
        Subtotal = Items.Sum(i => i.Amount);
        Discount = decimal.Round(Subtotal * percent / 100m,
            2, MidpointRounding.AwayFromZero);
        decimal net = Subtotal - Discount;
        int units = Items.Sum(i => i.Quantity);
        Delivery = DeliveryService.Calculate(net, units);
        Total = net + Delivery;
    }
}
