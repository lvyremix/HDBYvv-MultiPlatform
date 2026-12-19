using System.Text.Json;
using HDBYvv.Windows.Core;
using HDBYvv.Windows.Models;

namespace HDBYvv.Windows.Core;

public sealed class AppStore
{
    private readonly string _filePath;
    private readonly object _lock = new();
    private AppDataStore _data;

    public AppStore()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HDBYvv");
        Directory.CreateDirectory(dir);
        _filePath = Path.Combine(dir, "settings.json");
        _data = Load();
        SmartDnsHttp.EnableAliDoh = _data.Settings.EnableAliDoh;
    }

    private AppDataStore Load()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                var loaded = JsonSerializer.Deserialize<AppDataStore>(File.ReadAllText(_filePath));
                if (loaded != null) return loaded;
            }
        }
        catch { }
        return new AppDataStore();
    }

    private void SaveUnsafe()
    {
        try
        {
            var json = JsonSerializer.Serialize(_data, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_filePath, json);
        }
        catch { }
    }

    public AppSettings GetSettings()
    {
        lock (_lock) return _data.Settings;
    }

    public void UpdateSettings(AppSettings settings)
    {
        lock (_lock)
        {
            _data.Settings = settings;
            SmartDnsHttp.EnableAliDoh = settings.EnableAliDoh;
            SaveUnsafe();
        }
    }

    public List<LiveRoom> GetFavorites()
    {
        lock (_lock) return _data.Favorites.ToList();
    }

    public bool ToggleFavorite(LiveRoom room)
    {
        lock (_lock)
        {
            int idx = _data.Favorites.FindIndex(r => r.Platform == room.Platform && r.RoomId == room.RoomId);
            bool added;
            if (idx >= 0) { _data.Favorites.RemoveAt(idx); added = false; }
            else { _data.Favorites.Insert(0, room); added = true; }
            SaveUnsafe();
            return added;
        }
    }

    public List<LiveRoom> GetHistory()
    {
        lock (_lock) return _data.History.ToList();
    }

    public void AddHistory(LiveRoom room)
    {
        lock (_lock)
        {
            _data.History.RemoveAll(r => r.Platform == room.Platform && r.RoomId == room.RoomId);
            _data.History.Insert(0, room);
            if (_data.History.Count > 100) _data.History.RemoveRange(100, _data.History.Count - 100);
            SaveUnsafe();
        }
    }
}
