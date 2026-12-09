using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Services.Authentication;

public sealed record SupabaseProfile(
    Guid Id,
    string FullName,
    string? Email,
    ProfileRole Role,
    ProfileStatus Status);
