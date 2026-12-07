using Application.Ai.Pricing;

namespace Application.Billing;

// A credit pack is sold only when the catalog's price is exactly the one in appsettings: the margins are
// checked against appsettings, the buyer pays the catalog's. A pack where they differ is not sold at all
public static class CreditPackSale
{
    public static bool Matches(CreditPack pack, CreditPackPrice price) =>
        string.Equals(pack.Id, price.PackId, StringComparison.OrdinalIgnoreCase)
        && string.Equals(pack.Currency, price.Currency, StringComparison.OrdinalIgnoreCase)
        && BillingMoney.MinorUnits(pack.Price, pack.Currency) == price.Amount;

    // Packs in their appsettings order, with what is wrong with the ones left out
    public static (List<CreditPack> OnSale, List<string> Problems) Check(IEnumerable<CreditPack> packs, IReadOnlyList<CreditPackPrice> prices)
    {
        var onSale = new List<CreditPack>();
        var problems = new List<string>();

        foreach (var pack in packs)
        {
            var price = prices.FirstOrDefault(x => string.Equals(x.PackId, pack.Id, StringComparison.OrdinalIgnoreCase));
            if (price is null)
                problems.Add($"{pack.Id}: no usable price in the catalog");
            else if (!Matches(pack, price))
                problems.Add($"{pack.Id}: the catalog has {price.Amount} {price.Currency.ToUpperInvariant()} (minor units), " +
                             $"appsettings {BillingMoney.MinorUnits(pack.Price, pack.Currency)} {pack.Currency.ToUpperInvariant()}");
            else
                onSale.Add(pack);
        }

        return (onSale, problems);
    }
}
