using System.Globalization;
using System.Text;

namespace OnlineStore.Before;

public static class Program
{
    private static readonly Product[] Catalog =
    {
        new(1, "Блокнот", 120m),
        new(2, "Настільна лампа", 500m),
        new(3, "Кабель USB", 150m),
        new(4, "Навушники", 1000m),
        new(5, "Ручка", 39.95m)
    };

    public static void Main()
    {
        Console.InputEncoding = Encoding.UTF8;
        Console.OutputEncoding = new UTF8Encoding(false);
        Run(Console.In, Console.Out);
    }

    public static void Run(TextReader input, TextWriter output)
    {
        var session = new ShoppingSession();
        Order? lastOrder = null;
        output.WriteLine("Інтернет-магазин. Покупець " + session.Customer.Name);
        PrintCatalog(output);
        while (true)
        {
            output.WriteLine();
            output.WriteLine("1. Каталог    2. Додати    3. Змінити кількість");
            output.WriteLine("4. Видалити   5. Кошик     6. Задати знижку");
            output.WriteLine("7. Оформити   8. Останнє замовлення   0. Вийти");
            output.Write("Ваша дія: ");
            string? command = input.ReadLine()?.Trim();
            if (command is null or "0")
                return;

            try
            {
                switch (command)
                {
                    case "1":
                        PrintCatalog(output);
                        break;
                    case "2":
                        int code = ReadNumber("Код товару: ");
                        var product = Catalog.FirstOrDefault(p => p.Id == code)
                            ?? throw new ArgumentException("Невідомий код товару.");
                        int quantity = ReadNumber("Кількість: ");
                        session.Add(product, quantity);
                        output.WriteLine("Товар додано.");
                        break;
                    case "3":
                        int id = ReadNumber("Код товару: ");
                        int count = ReadNumber("Нова кількість: ");
                        session.SetQuantity(id, count);
                        output.WriteLine("Кількість змінено.");
                        break;
                    case "4":
                        int key = ReadNumber("Код товару: ");
                        bool removed = session.Remove(key);
                        output.WriteLine(removed ? "Товар видалено." : "Товару немає в кошику.");
                        break;
                    case "5":
                        if (session.Items.Count == 0)
                            output.WriteLine("Кошик порожній.");
                        PrintItems(output, session.Items);
                        output.WriteLine($"Сума товарів: {Money(session.Subtotal)}");
                        output.WriteLine($"Особиста знижка: {session.DiscountPercent} %");
                        break;
                    case "6":
                        int percent = ReadNumber("Знижка від 0 до 30 %: ");
                        session.SetDiscount(percent);
                        output.WriteLine("Знижку збережено.");
                        break;
                    case "7":
                        lastOrder = session.Checkout();
                        output.WriteLine("Замовлення оформлено.");
                        PrintOrder(output, lastOrder);
                        break;
                    case "8":
                        if (lastOrder is null)
                            output.WriteLine("Ще немає замовлень.");
                        else
                            PrintOrder(output, lastOrder);
                        break;
                    default:
                        output.WriteLine("Невідома команда.");
                        break;
                }
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException)
            {
                output.WriteLine("Помилка: " + error.Message);
            }
        }

        int ReadNumber(string prompt)
        {
            output.Write(prompt);
            if (!int.TryParse(input.ReadLine(), out int value))
                throw new ArgumentException("Введіть ціле число.");
            return value;
        }
    }

    private static string Money(decimal amount)
    {
        return amount.ToString("F2", CultureInfo.InvariantCulture).Replace('.', ',') + " грн";
    }

    private static void PrintCatalog(TextWriter output)
    {
        output.WriteLine("Каталог товарів");
        foreach (var product in Catalog)
            output.WriteLine($"{product.Id}. {product.Name} — {Money(product.Price)}");
    }

    private static void PrintItems(TextWriter output, IReadOnlyList<CartItem> items)
    {
        foreach (var item in items)
            output.WriteLine($"{item.Product.Name} × {item.Quantity} = {Money(item.Amount)}");
    }

    private static void PrintOrder(TextWriter output, Order order)
    {
        output.WriteLine($"Замовлення покупця «{order.CustomerName}»");
        PrintItems(output, order.Items);
        output.WriteLine($"Сума товарів: {Money(order.Subtotal)}");
        output.WriteLine($"Знижка {order.AppliedPercent} %: {Money(order.Discount)}");
        output.WriteLine($"Доставка: {Money(order.Delivery)}");
        output.WriteLine($"До сплати: {Money(order.Total)}");
    }
}
