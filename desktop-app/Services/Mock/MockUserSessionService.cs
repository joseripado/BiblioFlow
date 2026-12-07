using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services.Mock;

public sealed class MockUserSessionService : IUserSessionService
{
    public UserSession GetCurrentOperator() => new()
    {
        FullName = "Elena Martínez",
        RoleLabel = "Administrator",
        Email = "elena.martinez@biblioflow.org",
        Initials = "EM",
        ShiftLabel = "Active shift - 9:00 AM - 3:00 PM",
        LibraryBranch = "Central Library"
    };
}
