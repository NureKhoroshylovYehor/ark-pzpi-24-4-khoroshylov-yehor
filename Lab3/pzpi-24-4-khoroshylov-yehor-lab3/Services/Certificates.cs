using System.Security.Cryptography.X509Certificates;

namespace Thermal;

public static class Certificates
{
    private static X509Certificate2Collection Personal()
    {
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly);
        return store.Certificates;
    }

    public static X509Certificate2 Select(string thumbprint)
    {
        var cert = Personal().Find(X509FindType.FindByThumbprint, thumbprint, false)
            .Single(x => x.HasPrivateKey);
        if (DateTime.Now < cert.NotBefore || DateTime.Now >= cert.NotAfter)
            throw new InvalidOperationException("Certificate outside validity period");
        return cert;
    }

    public static async Task Run(string[] args)
    {
        if (args is ["cert", "list"])
        {
            foreach (var c in Personal().Where(x => x.HasPrivateKey))
                Console.WriteLine($"{c.Thumbprint} {c.GetNameInfo(X509NameType.DnsName, false)} " +
                    $"{c.NotBefore.ToUniversalTime():O} {c.NotAfter.ToUniversalTime():O}");
            return;
        }
        if (args is not ["cert", "check", var endpoint] ||
            !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != "https")
            throw new ArgumentException("cert list | cert check https://host:port");
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        using var response = await client.GetAsync(new Uri(uri, "/openapi.json"));
        response.EnsureSuccessStatusCode();
        Console.WriteLine($"HTTPS {(int)response.StatusCode}");
    }
}
