using System.Text.Json;
using RedditCli.Models;

namespace RedditCli.Services;

public class SubscribeService
{
    private readonly string _path;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public SubscribeService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var dir = Path.Combine(appData, "RedditCli");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "subscriptions.json");
    }

    public IReadOnlyList<SubscribedItem> Load()
    {
        if (!File.Exists(_path))
            return new List<SubscribedItem>();

        try
        {
            var json = File.ReadAllText(_path);
            var list = JsonSerializer.Deserialize<List<SubscribedItem>>(json);
            return list ?? new List<SubscribedItem>();
        }
        catch
        {
            return new List<SubscribedItem>();
        }
    }

    public void Save(IEnumerable<SubscribedItem> items)
    {
        var list = items.ToList();
        File.WriteAllText(_path, JsonSerializer.Serialize(list, JsonOptions));
    }

    public void Subscribe(string name, bool isUser)
    {
        var list = Load().ToList();
        var normalized = isUser ? name.Trim() : name.Trim();
        if (list.Any(x => string.Equals(x.Name, normalized, StringComparison.OrdinalIgnoreCase) && x.IsUser == isUser))
            return;
        list.Add(new SubscribedItem { Name = normalized, IsUser = isUser });
        Save(list);
    }

    public void Unsubscribe(string name, bool isUser)
    {
        var list = Load().ToList();
        list.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase) && x.IsUser == isUser);
        Save(list);
    }
}
