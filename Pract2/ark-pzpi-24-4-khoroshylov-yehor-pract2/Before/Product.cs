namespace OnlineStore.Before;

public sealed record Product
{
    public int Id { get; }
    public string Name { get; }
    public decimal Price { get; }

    public Product(int id, string name, decimal price)
    {
        if (id <= 0 || string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Некоректний код або назва товару.");
        if (price <= 0m || price != decimal.Round(price, 2))
            throw new ArgumentException("Ціна має бути додатною з точністю до копійки.");

        Id = id;
        Name = name;
        Price = price;
    }
}
