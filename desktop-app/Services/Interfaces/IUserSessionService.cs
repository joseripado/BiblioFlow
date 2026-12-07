using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface IUserSessionService
{
    UserSession GetCurrentOperator();
}
