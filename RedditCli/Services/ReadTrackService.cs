using System.Text.Json;

namespace RedditCli.Services;

public class ReadTrackService
{
    private readonly string _dir;
    private readonly string _readPath;
    private readonly string _listedPath;
    private HashSet<string> _read = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _listed = new(StringComparer.OrdinalIgnoreCase);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public ReadTrackService()
    {
        _dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RedditCli");
        Directory.CreateDirectory(_dir);
        _readPath = Path.Combine(_dir, "read_posts.json");
        _listedPath = Path.Combine(_dir, "listed_posts.json");
        Load();
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_readPath))
            {
                var json = File.ReadAllText(_readPath);
                var list = JsonSerializer.Deserialize<List<string>>(json);
                if (list != null) _read = new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch { /* ignore */ }

        try
        {
            if (File.Exists(_listedPath))
            {
                var json = File.ReadAllText(_listedPath);
                var list = JsonSerializer.Deserialize<List<string>>(json);
                if (list != null) _listed = new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch { /* ignore */ }
    }

    public void MarkAsRead(string? url)
    {
        if (string.IsNullOrEmpty(url)) return;
        if (_read.Add(url))
            SaveRead();
    }

    public void MarkAsListed(IEnumerable<string?> urls)
    {
        var added = false;
        foreach (var u in urls)
        {
            if (string.IsNullOrEmpty(u)) continue;
            if (_listed.Add(u)) added = true;
        }
        if (added) SaveListed();
    }

    public bool IsRead(string? url) => !string.IsNullOrEmpty(url) && _read.Contains(url);
    public bool WasListed(string? url) => !string.IsNullOrEmpty(url) && _listed.Contains(url);

    private void SaveRead()
    {
        try { File.WriteAllText(_readPath, JsonSerializer.Serialize(_read.ToList(), JsonOptions)); }
        catch { /* ignore */ }
    }

    private void SaveListed()
    {
        try { File.WriteAllText(_listedPath, JsonSerializer.Serialize(_listed.ToList(), JsonOptions)); }
        catch { /* ignore */ }
    }
}
