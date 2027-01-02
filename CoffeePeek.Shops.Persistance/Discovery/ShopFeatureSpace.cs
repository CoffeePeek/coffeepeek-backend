namespace CoffeePeek.Shops.Persistance.Discovery;

/// <summary>
/// What coffee shops have in common: tags, type, wave, brew methods and roasters. A feature weighs more the rarer it is,
/// so a shared roaster says much and a tag most shops carry says almost nothing.
/// </summary>
internal sealed class ShopFeatureSpace
{
    private readonly IReadOnlyDictionary<Guid, HashSet<string>> _shops;
    private readonly Dictionary<string, double> _weights;

    public ShopFeatureSpace(IReadOnlyDictionary<Guid, HashSet<string>> shops)
    {
        _shops = shops;
        _weights = shops.Values.SelectMany(f => f).GroupBy(f => f)
            .ToDictionary(g => g.Key, g => Math.Log((double)shops.Count / g.Count()));
    }

    /// <summary>The taste behind liked shops and directly chosen features; every one of them counts equally.</summary>
    public Dictionary<string, double> Profile(IEnumerable<Guid> likedShops, IEnumerable<string> chosenFeatures)
    {
        var profile = new Dictionary<string, double>();
        foreach (var vector in likedShops.Select(Vector).Concat(chosenFeatures.Select(f => Vector([f]))))
        {
            var length = Length(vector);
            if (length == 0) continue;
            foreach (var (feature, weight) in vector)
                profile[feature] = profile.GetValueOrDefault(feature) + weight / length;
        }
        return profile;
    }

    /// <summary>Cosine similarity of a shop to a profile, from 0 to 1.</summary>
    public double Affinity(Dictionary<string, double> profile, Guid shop)
    {
        var vector = Vector(shop);
        var lengths = Length(profile) * Length(vector);
        return lengths == 0 ? 0 : Math.Min(1, vector.Sum(f => f.Value * profile.GetValueOrDefault(f.Key)) / lengths);
    }

    /// <summary>How much the shared features of two shops say; low when they only share what most shops have.</summary>
    public double SharedEvidence(Guid first, Guid second)
    {
        var other = Vector(second);
        return Vector(first).Where(f => other.ContainsKey(f.Key)).Sum(f => f.Value * f.Value);
    }

    private Dictionary<string, double> Vector(Guid shop) => Vector(_shops.GetValueOrDefault(shop) ?? []);

    private Dictionary<string, double> Vector(IEnumerable<string> features) =>
        features.Where(_weights.ContainsKey).ToDictionary(f => f, f => _weights[f]);

    private static double Length(Dictionary<string, double> vector) => Math.Sqrt(vector.Values.Sum(w => w * w));
}
