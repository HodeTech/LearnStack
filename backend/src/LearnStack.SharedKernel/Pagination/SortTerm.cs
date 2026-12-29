namespace LearnStack.SharedKernel.Pagination;

/// <summary>
/// One term of an ordered sort, already parsed.
/// </summary>
/// <remarks>
/// Named <c>SortTerm</c> rather than the more obvious <c>SortKey</c> because
/// <c>System.Globalization.SortKey</c> exists: any file importing both
/// namespaces — and the API layer already imports
/// <c>System.Globalization</c> — would fail to compile on an ambiguous
/// reference. Cheap to avoid now, impossible once anything consumes it.
/// </remarks>
public sealed record SortTerm(string Field, SortDirection Direction);
