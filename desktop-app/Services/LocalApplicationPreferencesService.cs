using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services;

public sealed class LocalApplicationPreferencesService : IApplicationPreferencesService, IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _filePath;
    private readonly SemaphoreSlim _fileGate = new(1, 1);
    private ApplicationPreferences? _cachedPreferences;

    public LocalApplicationPreferencesService(string? filePath = null)
    {
        _filePath = Path.GetFullPath(filePath ?? GetDefaultFilePath());
    }

    public async Task<ApplicationPreferences> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _fileGate.WaitAsync(cancellationToken);
        try
        {
            if (_cachedPreferences is not null)
                return _cachedPreferences;

            if (!File.Exists(_filePath))
            {
                _cachedPreferences = ApplicationPreferences.Default;
                return _cachedPreferences;
            }

            var json = await File.ReadAllTextAsync(_filePath, cancellationToken);
            var preferences = JsonSerializer.Deserialize<ApplicationPreferences>(json, SerializerOptions)
                              ?? throw new InvalidDataException("Application preferences are empty.");
            Validate(preferences);
            _cachedPreferences = preferences;
            return preferences;
        }
        finally
        {
            _fileGate.Release();
        }
    }

    public async Task SaveAsync(
        ApplicationPreferences preferences,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        Validate(preferences);

        await _fileGate.WaitAsync(cancellationToken);
        try
        {
            var directory = Path.GetDirectoryName(_filePath)
                            ?? throw new InvalidOperationException("The preferences file path has no parent directory.");
            Directory.CreateDirectory(directory);

            var temporaryPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
            try
            {
                var json = JsonSerializer.Serialize(preferences, SerializerOptions);
                await File.WriteAllTextAsync(temporaryPath, json, cancellationToken);
                File.Move(temporaryPath, _filePath, overwrite: true);
                _cachedPreferences = preferences;
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
        }
        finally
        {
            _fileGate.Release();
        }
    }

    public void Dispose() => _fileGate.Dispose();

    private static string GetDefaultFilePath()
    {
        var localDataPath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localDataPath))
            throw new InvalidOperationException("The local application data folder is unavailable.");

        return Path.Combine(localDataPath, "BiblioFlow", "settings.json");
    }

    private static void Validate(ApplicationPreferences preferences)
    {
        if (!Enum.IsDefined(preferences.StartupSection))
            throw new InvalidDataException("The configured startup section is not supported.");
    }
}
