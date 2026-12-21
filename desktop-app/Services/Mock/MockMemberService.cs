using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services.Mock;

public sealed class MockMemberService : IMemberService
{
    private readonly object _sync = new();
    private readonly List<MemberProfile> _members = CreateMembers();
    private readonly IUserSessionService _userSessionService;

    public MockMemberService(IUserSessionService userSessionService)
    {
        _userSessionService = userSessionService ??
            throw new ArgumentNullException(nameof(userSessionService));
    }

    public bool CanViewMemberDirectory
    {
        get
        {
            var operatorProfile = _userSessionService.GetCurrentOperator();
            return operatorProfile.Status == ProfileStatus.Active &&
                   (IsRole(operatorProfile.RoleLabel, "Librarian") ||
                    IsRole(operatorProfile.RoleLabel, "Admin") ||
                    IsRole(operatorProfile.RoleLabel, "Administrator"));
        }
    }

    public bool CanChangeRoles =>
        RoleChangePolicy.CanChangeAnyRole(_userSessionService.GetCurrentOperator());

    public IReadOnlyList<ProfileRole> GetAssignableRoles(MemberProfile member) =>
        RoleChangePolicy.GetAssignableRoles(_userSessionService.GetCurrentOperator(), member);

    public bool CanCreateMembers => CanViewMemberDirectory;

    public Task<MemberProfile> CreateMemberAsync(
        NewMemberRequest request,
        CancellationToken cancellationToken = default)
    {
        var (fullName, email) = MemberRequestValidation.Validate(request);
        if (!CanCreateMembers)
            throw new UnauthorizedAccessException("Only active library staff can add members.");
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            if (_members.Any(member => string.Equals(member.Email, email, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("An account with this email address already exists.");

            var member = new MemberProfile
            {
                Id = Guid.NewGuid(),
                FullName = fullName,
                Email = email,
                Role = ProfileRole.Member,
                Status = ProfileStatus.Active,
                CreatedAt = DateTime.UtcNow
            };
            _members.Add(member);
            return Task.FromResult(member);
        }
    }

    public Task<PagedResult<MemberProfile>> GetMembersAsync(
        MemberQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ValidateQuery(query);
        EnsureCanViewDirectory();
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            IEnumerable<MemberProfile> filtered = _members;
            if (!string.IsNullOrWhiteSpace(query.SearchText))
            {
                var search = query.SearchText.Trim();
                filtered = filtered.Where(member =>
                    member.FullName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    (member.Email?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false));
            }

            if (query.Role.HasValue)
                filtered = filtered.Where(member => member.Role == query.Role.Value);
            if (query.Status.HasValue)
                filtered = filtered.Where(member => member.Status == query.Status.Value);

            var ordered = ApplySorting(filtered, query.SortField, query.SortDescending);
            var totalCount = ordered.Count();
            var pageCount = Math.Max(1, (int)Math.Ceiling(totalCount / (double)query.PageSize));
            var page = Math.Min(query.Page, pageCount);
            var members = ordered
                .Skip((page - 1) * query.PageSize)
                .Take(query.PageSize)
                .ToArray();

            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new PagedResult<MemberProfile>
            {
                Items = members,
                TotalCount = totalCount,
                Page = page,
                PageSize = query.PageSize
            });
        }
    }

    public Task<MemberProfile?> GetMemberByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        EnsureCanViewDirectory();
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
            return Task.FromResult(_members.FirstOrDefault(member => member.Id == id));
    }

    public Task<MemberProfile> GetCurrentProfileAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var operatorProfile = _userSessionService.GetCurrentOperator();
        var role = operatorProfile.RoleLabel.ToUpperInvariant() switch
        {
            "ADMIN" or "ADMINISTRATOR" => ProfileRole.Admin,
            "LIBRARIAN" => ProfileRole.Librarian,
            _ => ProfileRole.Member
        };
        return Task.FromResult(new MemberProfile
        {
            Id = operatorProfile.UserId,
            FullName = operatorProfile.FullName,
            Email = operatorProfile.Email,
            Role = role,
            Status = operatorProfile.Status
        });
    }

    public Task<MemberProfile> SetMemberRoleAsync(
        Guid id,
        ProfileRole role,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(role))
            throw new ArgumentOutOfRangeException(nameof(role), "Select a valid member role.");
        var operatorSession = _userSessionService.GetCurrentOperator();
        RoleChangePolicy.EnsureCanAssign(operatorSession, id, role);

        lock (_sync)
        {
            var index = _members.FindIndex(member => member.Id == id);
            if (index < 0)
                throw new KeyNotFoundException("The selected member could not be found.");

            var current = _members[index];
            if (!RoleChangePolicy.GetAssignableRoles(operatorSession, current).Contains(role))
                throw new UnauthorizedAccessException(RoleChangePolicy.LibrarianScopeMessage);
            if ((role is ProfileRole.Librarian or ProfileRole.Admin) &&
                current.Status != ProfileStatus.Active)
            {
                throw new InvalidOperationException("Staff roles can only be assigned to active members.");
            }

            if (current.Role == ProfileRole.Admin &&
                role != ProfileRole.Admin &&
                !_members.Any(member =>
                    member.Id != current.Id &&
                    member.Role == ProfileRole.Admin &&
                    member.Status == ProfileStatus.Active))
            {
                throw new InvalidOperationException("At least one active administrator must remain.");
            }

            var updated = new MemberProfile
            {
                Id = current.Id,
                FullName = current.FullName,
                Email = current.Email,
                Role = role,
                Status = current.Status,
                CreatedAt = current.CreatedAt
            };
            _members[index] = updated;
            return Task.FromResult(updated);
        }
    }

    public Task<MemberProfile> SynchronizeSanctionStatusAsync(
        Guid id,
        bool hasActiveSanction,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            var index = _members.FindIndex(member => member.Id == id);
            if (index < 0)
                throw new KeyNotFoundException("The selected member could not be found.");

            var current = _members[index];
            if (current.Status == ProfileStatus.Deregistered)
                return Task.FromResult(current);

            var status = hasActiveSanction ? ProfileStatus.Sanctioned : ProfileStatus.Active;
            if (current.Status == status)
                return Task.FromResult(current);

            var updated = new MemberProfile
            {
                Id = current.Id,
                FullName = current.FullName,
                Email = current.Email,
                Role = current.Role,
                Status = status,
                CreatedAt = current.CreatedAt
            };
            _members[index] = updated;
            return Task.FromResult(updated);
        }
    }

    private static void ValidateQuery(MemberQuery query)
    {
        if (query.Page < 1)
            throw new ArgumentOutOfRangeException(nameof(query.Page), "Page must be greater than zero.");
        if (query.PageSize < 1)
            throw new ArgumentOutOfRangeException(nameof(query.PageSize), "Page size must be greater than zero.");
        if (!Enum.IsDefined(query.SortField))
            throw new ArgumentOutOfRangeException(nameof(query.SortField), "Select a valid sort field.");
        if (query.Role.HasValue && !Enum.IsDefined(query.Role.Value))
            throw new ArgumentOutOfRangeException(nameof(query.Role), "Select a valid member role.");
        if (query.Status.HasValue && !Enum.IsDefined(query.Status.Value))
            throw new ArgumentOutOfRangeException(nameof(query.Status), "Select a valid account status.");
    }

    private void EnsureCanViewDirectory()
    {
        if (!CanViewMemberDirectory)
            throw new UnauthorizedAccessException("Only active library staff can view the member directory.");
    }

    private static bool IsRole(string currentRole, string expectedRole) =>
        string.Equals(currentRole, expectedRole, StringComparison.OrdinalIgnoreCase);

    private static IOrderedEnumerable<MemberProfile> ApplySorting(
        IEnumerable<MemberProfile> members,
        MemberSortField field,
        bool descending)
    {
        Func<MemberProfile, object?> key = field switch
        {
            MemberSortField.Id => member => member.Id,
            MemberSortField.FullName => member => member.FullName,
            MemberSortField.Email => member => member.Email,
            MemberSortField.Role => member => member.Role,
            MemberSortField.Status => member => member.Status,
            MemberSortField.CreatedAt => member => member.CreatedAt,
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };

        return descending
            ? members.OrderByDescending(key).ThenBy(member => member.Id)
            : members.OrderBy(key).ThenBy(member => member.Id);
    }

    private static List<MemberProfile> CreateMembers()
    {
        var records = new (string Name, string? Email, ProfileRole Role, ProfileStatus Status)[]
        {
            ("Elena Martínez", "elena.martinez@example.org", ProfileRole.Admin, ProfileStatus.Active),
            ("Lucía Fernández", "lucia.fernandez@example.org", ProfileRole.Librarian, ProfileStatus.Active),
            ("Mateo García", "mateo.garcia@example.org", ProfileRole.Member, ProfileStatus.Active),
            ("Sofía López", "sofia.lopez@example.org", ProfileRole.Member, ProfileStatus.Sanctioned),
            ("Daniel Ruiz", "daniel.ruiz@example.org", ProfileRole.Member, ProfileStatus.Active),
            ("Valentina Torres", "valentina.torres@example.org", ProfileRole.Member, ProfileStatus.Active),
            ("Diego Sánchez", "diego.sanchez@example.org", ProfileRole.Librarian, ProfileStatus.Active),
            ("Camila Romero", "camila.romero@example.org", ProfileRole.Member, ProfileStatus.Deregistered),
            ("Gabriel Herrera", "gabriel.herrera@example.org", ProfileRole.Member, ProfileStatus.Active),
            ("Isabella Díaz", "isabella.diaz@example.org", ProfileRole.Member, ProfileStatus.Active),
            ("Tomás Navarro", null, ProfileRole.Member, ProfileStatus.Active),
            ("Mariana Castillo", "mariana.castillo@example.org", ProfileRole.Member, ProfileStatus.Active),
            ("Nicolás Vargas", "nicolas.vargas@example.org", ProfileRole.Member, ProfileStatus.Sanctioned),
            ("Paula Mendoza", "paula.mendoza@example.org", ProfileRole.Librarian, ProfileStatus.Active),
            ("Andrés Silva", "andres.silva@example.org", ProfileRole.Member, ProfileStatus.Active),
            ("Carolina Rojas", "carolina.rojas@example.org", ProfileRole.Member, ProfileStatus.Active),
            ("Javier Morales", "javier.morales@example.org", ProfileRole.Member, ProfileStatus.Active),
            ("Renata Cruz", "renata.cruz@example.org", ProfileRole.Member, ProfileStatus.Active)
        };

        return records.Select((record, index) => new MemberProfile
        {
            Id = Guid.Parse($"00000000-0000-0000-0000-{index + 1:000000000000}"),
            FullName = record.Name,
            Email = record.Email,
            Role = record.Role,
            Status = record.Status,
            CreatedAt = DateTime.UtcNow.AddDays(-index * 17)
        }).ToList();
    }
}
