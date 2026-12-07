namespace BiblioFlow.Desktop.Services.Interfaces;

public interface IUserFacingErrorReporter
{
    void Report(Exception exception, string? userMessage = null);
}
