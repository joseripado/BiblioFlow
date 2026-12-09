using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface IAuthenticatedUserSession
{
    void SetAuthenticatedUser(UserSession userSession);
    void Clear();
}
