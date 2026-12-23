using System.Text.Json;
using LeLo.Core.Models;

namespace LeLo.Core.Services;

public sealed class UpdateStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public string StateFilePath { get; }

    public UpdateStateStore(string? stateFilePath = null)
    {
        StateFilePath = stateFilePath ?? AppConstants.GetUpdateStateFilePath();
    }

    public PersistedUpdateState Load()
    {
        try
        {
            if (!File.Exists(StateFilePath)) return new PersistedUpdateState();
            var json = File.ReadAllText(StateFilePath);
            return JsonSerializer.Deserialize<PersistedUpdateState>(json) ?? new PersistedUpdateState();
        }
        catch
        {
            return new PersistedUpdateState();
        }
    }

    public void Save(PersistedUpdateState state)
    {
        try
        {
            var dir = Path.GetDirectoryName(StateFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tempPath = StateFilePath + ".tmp";
            var json = JsonSerializer.Serialize(state, JsonOptions);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, StateFilePath, overwrite: true);
        }
        catch
        {
            // Never crash the app if local state persistence fails
        }
    }
}
