using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using BiblioFlow.Desktop.Services.Authentication;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services;

public sealed class WindowsDpapiTokenStorage : ISecureTokenStorage
{
    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public WindowsDpapiTokenStorage(string? filePath = null)
    {
        _filePath = Path.GetFullPath(filePath ?? GetDefaultFilePath());
    }

    public async Task<StoredSupabaseSession?> ReadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(_filePath))
                return null;

            var protectedBytes = await File.ReadAllBytesAsync(_filePath, cancellationToken);
            try
            {
                var clearBytes = ProtectedData.Unprotect(
                    protectedBytes,
                    optionalEntropy: null,
                    DataProtectionScope.CurrentUser);
                try
                {
                    var session = JsonSerializer.Deserialize<StoredSupabaseSession>(clearBytes);
                    if (session is null ||
                        string.IsNullOrWhiteSpace(session.AccessToken) ||
                        string.IsNullOrWhiteSpace(session.RefreshToken) ||
                        session.UserId == Guid.Empty ||
                        session.ExpiresAtUtc == default)
                    {
                        File.Delete(_filePath);
                        return null;
                    }

                    return session;
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(clearBytes);
                }
            }
            catch (CryptographicException)
            {
                File.Delete(_filePath);
                return null;
            }
            catch (JsonException)
            {
                File.Delete(_filePath);
                return null;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(
        StoredSupabaseSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var directory = Path.GetDirectoryName(_filePath)
                            ?? throw new InvalidOperationException("The secure session path has no parent directory.");
            Directory.CreateDirectory(directory);

            var clearBytes = JsonSerializer.SerializeToUtf8Bytes(session);
            try
            {
                var protectedBytes = ProtectedData.Protect(
                    clearBytes,
                    optionalEntropy: null,
                    DataProtectionScope.CurrentUser);
                var temporaryPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
                try
                {
                    await File.WriteAllBytesAsync(temporaryPath, protectedBytes, cancellationToken);
                    File.Move(temporaryPath, _filePath, overwrite: true);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(protectedBytes);
                    if (File.Exists(temporaryPath))
                        File.Delete(temporaryPath);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(clearBytes);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(_filePath))
                File.Delete(_filePath);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static string GetDefaultFilePath()
    {
        var localDataPath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localDataPath))
            throw new InvalidOperationException("The local application data folder is unavailable.");

        return Path.Combine(localDataPath, "BiblioFlow", "auth", "session.dat");
    }
}
