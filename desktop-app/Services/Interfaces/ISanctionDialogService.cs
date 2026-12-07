using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Interfaces;

public interface ISanctionDialogService
{
    Task ShowSanctionDetailsAsync(SanctionListItem sanction);
}
