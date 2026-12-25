namespace OnlineStore.Before;

public static class DeliveryService
{
    public static decimal Calculate(decimal net, int units)
    {
        if (net < 0m || units < 1)
            throw new ArgumentException("Хибні дані для доставки.");

        if (net >= 1000m)
            return 0m;

        return 60m + ExtraFee(units);
    }

    public static decimal ExtraFee(int units)
    {
        return Math.Max(0, units - 2) * 5m;
    }
}
