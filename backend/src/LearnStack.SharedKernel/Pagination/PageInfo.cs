namespace LearnStack.SharedKernel.Pagination;

/// <summary>
/// Cursor-pagination response envelope. Surface matches Standards 04
/// § Pagination so OpenAPI generation produces a uniform shape across
/// every list endpoint.
/// </summary>
public sealed record PageInfo(
    string? NextCursor,
    string? PreviousCursor,
    bool HasNext,
    bool HasPrevious)
{
    /// <summary>Derives the continuation flag from the forward cursor.</summary>
    public static PageInfo Forward(string? nextCursor) => new(nextCursor, null, nextCursor is not null, false);
}
