namespace Empire.Core;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public interface IRandomSource
{
    /// <summary>Returns a value in [0, maxExclusive).</summary>
    int Next(int maxExclusive);
}

public sealed class SystemClock : IClock
{
    public static readonly SystemClock Instance = new();
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

public sealed class SystemRandomSource : IRandomSource
{
    public static readonly SystemRandomSource Instance = new();
    public int Next(int maxExclusive) => Random.Shared.Next(maxExclusive);
}

public static class RandomExtensions
{
    public static IReadOnlyList<T> Shuffle<T>(this IRandomSource random, IEnumerable<T> items)
    {
        var list = items.ToList();
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
        return list;
    }

    public static T Pick<T>(this IRandomSource random, IReadOnlyList<T> items) => items[random.Next(items.Count)];
}
