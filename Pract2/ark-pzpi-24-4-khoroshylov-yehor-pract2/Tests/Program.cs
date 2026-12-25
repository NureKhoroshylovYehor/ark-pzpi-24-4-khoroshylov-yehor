using System.Text;
using B = OnlineStore.Before;
using A = OnlineStore.After;

namespace OnlineStore.Tests;

internal static class Program
{
    private record Scenario(string Name, string Input, params string[] Expected);

    // Кожне число у вхідному рядку відповідає одному натисканню Enter.
    private static readonly Scenario[] Cases =
    {
        new("Один товар", "2 1 1 5",
            "Блокнот × 1 = 120,00 грн", "Сума товарів: 120,00 грн"),
        new("Різні товари", "2 1 2 2 2 1 5",
            "Блокнот × 2", "Настільна лампа × 1", "Сума товарів: 740,00 грн"),
        new("Повторне додавання", "2 1 1 2 1 2 5",
            "Блокнот × 3 = 360,00 грн", "Сума товарів: 360,00 грн"),
        new("Зміна кількості", "2 3 1 3 3 4 5",
            "Кабель USB × 4", "Сума товарів: 600,00 грн"),
        new("Видалення товару", "2 1 1 2 2 1 4 2 5",
            "Товар видалено.", "Блокнот × 1", "Сума товарів: 120,00 грн"),
        new("Порожній кошик", "5",
            "Кошик порожній.", "Сума товарів: 0,00 грн"),
        new("Без знижки", "2 2 1 7",
            "Знижка 0 %: 0,00 грн", "Доставка: 60,00 грн", "До сплати: 560,00 грн"),
        new("Знижка змінює тариф", "2 2 2 6 10 7",
            "Знижка 10 %: 100,00 грн", "Доставка: 60,00 грн", "До сплати: 960,00 грн"),
        new("Доплата за третю одиницю", "2 3 3 7",
            "Доставка: 65,00 грн", "До сплати: 515,00 грн"),
        new("Рівно на порозі", "2 2 2 7",
            "Доставка: 0,00 грн", "До сплати: 1000,00 грн"),
        new("Понад поріг зі знижкою", "2 2 3 6 30 7",
            "Знижка 30 %: 450,00 грн", "Доставка: 0,00 грн", "До сплати: 1050,00 грн"),
        new("Округлення знижки", "2 5 1 6 10 7",
            "Знижка 10 %: 4,00 грн", "До сплати: 95,95 грн"),
        new("Оформлення без товарів", "7 8",
            "Помилка: Кошик порожній.", "Ще немає замовлень."),
        new("Нульова кількість", "2 1 0 5",
            "Помилка: Кількість має бути від 1 до 99.", "Сума товарів: 0,00 грн"),
        new("Перевищення ліміту", "2 1 99 2 1 1 5",
            "Помилка: Кількість має бути від 1 до 99.", "Блокнот × 99 = 11880,00 грн"),
        new("Від’ємна кількість", "2 3 1 3 3 -2 5",
            "Помилка: Кількість має бути від 1 до 99.", "Сума товарів: 150,00 грн"),
        new("Некоректна знижка", "6 10 6 31 5",
            "Помилка: Знижка має бути від 0 до 30 %.", "Особиста знижка: 10 %"),
        new("Невідомий товар", "2 9 5",
            "Помилка: Невідомий код товару.", "Сума товарів: 0,00 грн"),
        new("Текст замість числа", "2 1 abc 5",
            "Помилка: Введіть ціле число.", "Сума товарів: 0,00 грн"),
        new("Очищення після покупки", "2 1 1 7 5",
            "До сплати: 180,00 грн", "Кошик порожній.", "Сума товарів: 0,00 грн"),
        new("Попередній чек", "2 2 2 6 10 7 6 20 2 1 1 8",
            "До сплати: 960,00 грн", "Знижку збережено.", "Товар додано.",
            "Настільна лампа × 2", "Знижка 10 %: 100,00 грн",
            "До сплати: 960,00 грн"),
        new("Наступна покупка", "2 2 2 6 10 7 6 20 2 2 2 7",
            "До сплати: 960,00 грн", "Знижка 20 %: 200,00 грн",
            "До сплати: 860,00 грн")
    };

    private static string Run(Action<TextReader, TextWriter> start, string input)
    {
        using var reader = new StringReader(input.Replace(' ', '\n') + "\n0\n");
        using var output = new StringWriter();
        start(reader, output);
        return output.ToString();
    }

    private static bool Matches(string text, Scenario test)
    {
        int offset = 0;
        foreach (var expected in test.Expected)
        {
            int index = text.IndexOf(expected, offset, StringComparison.Ordinal);
            if (index < 0)
                return false;
            offset = index + expected.Length;
        }

        int errors = text.Split("Помилка: ").Length - 1;
        return errors == test.Expected.Count(s => s.StartsWith("Помилка: "));
    }

    private static bool ReadOnly<T>(IReadOnlyList<T> items)
    {
        if (items.Count != 1)
            return false;
        if (items is not IList<T> list)
            return true;
        try
        {
            list.RemoveAt(0);
            return false;
        }
        catch (NotSupportedException)
        {
            return items.Count == 1;
        }
    }

    public static int Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        int total = 0, passed = 0;
        void Check(string name, bool before, bool after, bool same)
        {
            total++;
            if (before && after && same)
                passed++;
            string State(bool result) => result ? "так" : "ні";
            Console.WriteLine($"{total:00}. {name} | до: {State(before)} | " +
                $"після: {State(after)} | збіг: {State(same)}");
        }

        foreach (var test in Cases)
        {
            string before = Run(B.Program.Run, test.Input);
            string after = Run(A.Program.Run, test.Input);
            Check(test.Name, Matches(before, test),
                Matches(after, test), before == after);
        }

        decimal feeB = B.DeliveryService.Calculate(999.99m, 2);
        decimal feeA = A.DeliveryService.Calculate(999.99m, 2);
        Check("Копійка до порога", feeB == 60m, feeA == 60m, feeB == feeA);

        var b = new B.ShoppingSession();
        var a = new A.ShoppingSession();
        b.Add(new B.Product(1, "Блокнот", 120m), 1);
        a.Cart.Add(new A.Product(1, "Блокнот", 120m), 1);
        bool safeB = ReadOnly(b.Items) && ReadOnly(b.Checkout().Items);
        bool safeA = ReadOnly(a.Cart.Items) && ReadOnly(a.Checkout().Items);
        Check("Захист обох колекцій", safeB, safeA, safeB == safeA);

        Console.WriteLine($"Успішно пройдено {passed} із {total} сценаріїв.");
        return passed == total ? 0 : 1;
    }
}
