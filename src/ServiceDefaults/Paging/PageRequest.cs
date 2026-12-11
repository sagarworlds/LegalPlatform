namespace ServiceDefaults.Paging;

/// <summary>
/// A bounded page of a list: how many items to skip and how many to return. Every list endpoint takes its
/// <c>from</c>/<c>size</c> query values through this, so a caller can never ask for an unbounded result set and the limits
/// are defined in one place.
/// </summary>
public readonly record struct PageRequest(int From, int Size)
{
    public const int DefaultSize = 20;
    public const int MaxSize = 100;

    /// <summary>
    /// Normalizes untrusted query values: a missing or negative <c>from</c> becomes 0, and <c>size</c> is clamped to
    /// 1..<paramref name="maxSize"/> (<paramref name="defaultSize"/> when missing).
    /// </summary>
    public static PageRequest Of(int? from, int? size, int defaultSize = DefaultSize, int maxSize = MaxSize) =>
        new(Math.Max(from ?? 0, 0), Math.Clamp(size ?? defaultSize, 1, maxSize));
}
