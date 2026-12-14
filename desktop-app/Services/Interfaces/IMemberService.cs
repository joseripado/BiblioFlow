using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface IMemberService
{
    bool CanChangeRoles { get; }
    bool CanCreateMembers { get; }
    Task<PagedResult<MemberProfile>> GetMembersAsync(
        MemberQuery query,
        CancellationToken cancellationToken = default);
    Task<MemberProfile?> GetMemberByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);
    Task<MemberProfile> GetCurrentProfileAsync(
        CancellationToken cancellationToken = default);
    Task<MemberProfile> CreateMemberAsync(
        NewMemberRequest request,
        CancellationToken cancellationToken = default);
    Task<MemberProfile> SetMemberRoleAsync(
        Guid id,
        ProfileRole role,
        CancellationToken cancellationToken = default);
    Task<MemberProfile> SynchronizeSanctionStatusAsync(
        Guid id,
        bool hasActiveSanction,
        CancellationToken cancellationToken = default);
}
