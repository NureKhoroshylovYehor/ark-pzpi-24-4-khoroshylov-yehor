namespace OnlineStore.Before;

public sealed record CartItem
{
    public Product Product { get; }
    public int Quantity { get; }
    public decimal Amount => Product.Price * Quantity;

    internal CartItem(Product product, int quantity)
    {
        if (quantity is < 1 or > 99)
            throw new ArgumentException("Кількість має бути від 1 до 99.");

        Product = product;
        Quantity = quantity;
    }
}
