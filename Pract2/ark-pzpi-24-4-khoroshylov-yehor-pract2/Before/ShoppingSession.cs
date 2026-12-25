namespace OnlineStore.Before;

public sealed class ShoppingSession
{
    private readonly ShoppingCart _cart = new();
    private int _discountPercent;

    public Customer Customer { get; } = new("Гість");
    public int DiscountPercent => _discountPercent;
    public IReadOnlyList<CartItem> Items => _cart.Items;
    public decimal Subtotal => _cart.Subtotal;

    public void SetDiscount(int percent)
    {
        if (percent is < 0 or > 30)
            throw new ArgumentException("Знижка має бути від 0 до 30 %.");
        _discountPercent = percent;
    }

    public void Add(Product product, int quantity)
        => _cart.Add(product, quantity);

    public void SetQuantity(int id, int quantity)
        => _cart.SetQuantity(id, quantity);

    public bool Remove(int id) => _cart.Remove(id);

    public Order Checkout()
    {
        var order = new Order(Customer.Name, _cart.Items,
            _discountPercent);
        _cart.Clear();
        return order;
    }
}
