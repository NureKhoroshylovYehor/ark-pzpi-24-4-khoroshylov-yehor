namespace OnlineStore.After;

public sealed class ShoppingSession
{
    public Customer Customer { get; } = new("Гість");
    public ShoppingCart Cart { get; } = new();

    public Order Checkout()
    {
        var order = new Order(Customer.Name, Cart.Items,
            Customer.DiscountPercent);
        Cart.Clear();
        return order;
    }
}
