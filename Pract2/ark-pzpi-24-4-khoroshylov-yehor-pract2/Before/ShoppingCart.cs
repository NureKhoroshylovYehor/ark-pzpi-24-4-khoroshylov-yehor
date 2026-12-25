namespace OnlineStore.Before;

public sealed class ShoppingCart
{
    private readonly List<CartItem> _items = new();

    public IReadOnlyList<CartItem> Items => _items.AsReadOnly();
    public decimal Subtotal => _items.Sum(item => item.Amount);

    public void Add(Product product, int quantity)
    {
        ArgumentNullException.ThrowIfNull(product);
        var item = new CartItem(product, quantity);
        int index = _items.FindIndex(i => i.Product.Id == product.Id);
        if (index < 0)
        {
            _items.Add(item);
            return;
        }

        var previous = _items[index];
        if (previous.Product != product)
            throw new ArgumentException("Код уже належить іншому товару.");

        _items[index] = new CartItem(product, previous.Quantity + quantity);
    }

    public void SetQuantity(int id, int quantity)
    {
        int index = _items.FindIndex(i => i.Product.Id == id);
        if (index < 0)
            throw new InvalidOperationException("Товару немає в кошику.");

        _items[index] = new CartItem(_items[index].Product, quantity);
    }

    public bool Remove(int id)
    {
        return _items.RemoveAll(i => i.Product.Id == id) > 0;
    }

    internal void Clear() => _items.Clear();
}
