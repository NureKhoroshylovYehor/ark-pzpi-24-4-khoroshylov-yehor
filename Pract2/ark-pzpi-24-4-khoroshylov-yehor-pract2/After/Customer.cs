namespace OnlineStore.After;

public sealed class Customer
{
    private int _discountPercent;

    public string Name { get; }
    public int DiscountPercent => _discountPercent;

    public Customer(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Потрібне ім’я покупця.");
        Name = name;
    }

    public void SetDiscount(int percent)
    {
        if (percent is < 0 or > 30)
            throw new ArgumentException("Знижка має бути від 0 до 30 %.");
        _discountPercent = percent;
    }
}
