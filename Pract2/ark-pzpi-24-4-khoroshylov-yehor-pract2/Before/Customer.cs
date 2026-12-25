namespace OnlineStore.Before;

public sealed class Customer
{
    public string Name { get; }

    public Customer(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Потрібне ім’я покупця.");
        Name = name;
    }
}
