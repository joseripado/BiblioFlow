namespace BiblioFlow.Desktop.Models;

public enum MemberSortField
{
    Id,
    FullName,
    Email,
    Role,
    Status,
    CreatedAt
}

public sealed class MemberQuery
{
    public string SearchText { get; init; } = string.Empty;
    public ProfileRole? Role { get; init; }
    public ProfileStatus? Status { get; init; }
    public MemberSortField SortField { get; init; } = MemberSortField.FullName;
    public bool SortDescending { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 10;
}
