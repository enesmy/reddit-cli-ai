using System.ServiceModel.Syndication;
using System.Text.Json;
using System.Xml;
using RedditCli.Models;

namespace RedditCli.Services;

public class RssService
{
    private readonly HttpClient _http = new()
    {
        DefaultRequestHeaders = { { "User-Agent", "RedditCli/1.0" } }
    };

    /// <summary>Fetches full post body from Reddit JSON API (no link, just content).</summary>
    public async Task<(string title, string body)?> GetPostContentAsync(string postUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(postUrl)) return null;
        var jsonUrl = postUrl.TrimEnd('/').TrimEnd();
        if (!jsonUrl.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            jsonUrl += ".json";
        try
        {
            var stream = await _http.GetStreamAsync(jsonUrl, ct).ConfigureAwait(false);
            await using var _ = stream.ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
                return null;
            var listing = root[0];
            var children = listing.GetProperty("data").GetProperty("children");
            if (children.GetArrayLength() == 0) return null;
            var post = children[0].GetProperty("data");
            var title = post.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
            var selftext = post.TryGetProperty("selftext", out var s) ? s.GetString() ?? "" : "";
            var selftextHtml = post.TryGetProperty("selftext_html", out var sh) ? sh.GetString() : null;
            var body = !string.IsNullOrEmpty(selftext)
                ? selftext
                : (!string.IsNullOrEmpty(selftextHtml) ? StripHtml(selftextHtml) : "");
            return (title, body);
        }
        catch
        {
            return null;
        }
    }

    public async Task<List<Comment>> GetCommentsAsync(string postUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(postUrl)) return new List<Comment>();
        var jsonUrl = postUrl.TrimEnd('/').TrimEnd();
        if (!jsonUrl.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            jsonUrl += ".json";
        try
        {
            var stream = await _http.GetStreamAsync(jsonUrl, ct).ConfigureAwait(false);
            await using var _ = stream.ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() < 2)
                return new List<Comment>();

            var commentListing = root[1];
            return ParseComments(commentListing, 0);
        }
        catch
        {
            return new List<Comment>();
        }
    }

    private List<Comment> ParseComments(JsonElement listing, int depth)
    {
        var comments = new List<Comment>();
        if (listing.ValueKind != JsonValueKind.Object) return comments;

        if (!listing.TryGetProperty("data", out var data)) return comments;
        if (!data.TryGetProperty("children", out var children)) return comments;

        foreach (var c in children.EnumerateArray())
        {
            var kind = c.GetProperty("kind").GetString();
            if (kind != "t1") continue; // t1 is comment type

            var d = c.GetProperty("data");
            var comment = new Comment
            {
                Author = d.TryGetProperty("author", out var au) ? au.GetString() ?? "[unknown]" : "[unknown]",
                Body = d.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
                Depth = depth
            };

            if (d.TryGetProperty("replies", out var replies) && replies.ValueKind == JsonValueKind.Object)
            {
                comment.Replies = ParseComments(replies, depth + 1);
            }

            comments.Add(comment);
        }

        return comments;
    }

    private static string StripHtml(string html)
    {
        if (string.IsNullOrEmpty(html)) return "";
        var s = System.Text.RegularExpressions.Regex.Replace(html, @"<[^>]+>", " ");
        s = System.Net.WebUtility.HtmlDecode(s);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
        return s;
    }

    private static string SubredditFeedUrl(string subreddit) =>
        $"https://old.reddit.com/r/{subreddit.Trim()}/.rss";

    private static string UserFeedUrl(string username) =>
        $"https://old.reddit.com/user/{username.Trim()}/.rss";

    /// <summary>Lazy-loaded page (25 items). after/before for next/prev page.</summary>
    public async Task<(IReadOnlyList<Post> posts, string? after, string? before)> GetSubredditPageAsync(string subreddit, string? after = null, string? before = null, CancellationToken ct = default)
    {
        const int limit = 25;
        var q = $"?limit={limit}";
        if (!string.IsNullOrEmpty(after)) q += "&after=" + Uri.EscapeDataString(after);
        if (!string.IsNullOrEmpty(before)) q += "&before=" + Uri.EscapeDataString(before);
        var url = $"https://old.reddit.com/r/{subreddit.Trim()}/hot.json{q}";
        return await FetchListingPageAsync(url, subreddit: subreddit, ct: ct).ConfigureAwait(false);
    }

    /// <summary>Lazy-loaded page (25 items) for user submitted.</summary>
    public async Task<(IReadOnlyList<Post> posts, string? after, string? before)> GetUserPageAsync(string username, string? after = null, string? before = null, CancellationToken ct = default)
    {
        const int limit = 25;
        var q = $"?limit={limit}";
        if (!string.IsNullOrEmpty(after)) q += "&after=" + Uri.EscapeDataString(after);
        if (!string.IsNullOrEmpty(before)) q += "&before=" + Uri.EscapeDataString(before);
        var url = $"https://old.reddit.com/user/{username.Trim()}/submitted.json{q}";
        return await FetchListingPageAsync(url, isUser: true, userTitle: username, ct: ct).ConfigureAwait(false);
    }

    private async Task<(IReadOnlyList<Post> posts, string? after, string? before)> FetchListingPageAsync(string jsonUrl, string? subreddit = null, bool isUser = false, string? userTitle = null, CancellationToken ct = default)
    {
        await using var stream = await _http.GetStreamAsync(jsonUrl, ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return (Array.Empty<Post>(), null, null);
        var data = root.GetProperty("data");
        var children = data.GetProperty("children");
        var list = new List<Post>();
        foreach (var c in children.EnumerateArray())
        {
            var d = c.GetProperty("data");
            var post = JsonChildToPost(d, subreddit, userTitle);
            if (post != null) list.Add(post);
        }
        var after = data.TryGetProperty("after", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
        var before = data.TryGetProperty("before", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : null;
        return (list, after, before);
    }

    private static Post? JsonChildToPost(JsonElement d, string? subreddit, string? userTitle)
    {
        var title = d.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
        var permalink = d.TryGetProperty("permalink", out var pl) ? pl.GetString() ?? "" : "";
        var url = string.IsNullOrEmpty(permalink) ? "" : "https://old.reddit.com" + (permalink.StartsWith("/") ? "" : "/") + permalink;
        var author = d.TryGetProperty("author", out var au) ? au.GetString() : userTitle;
        var created = d.TryGetProperty("created_utc", out var cu) && cu.TryGetDouble(out var sec) ? DateTimeOffset.FromUnixTimeSeconds((long)sec) : default;
        string? imageUrl = null;
        if (d.TryGetProperty("thumbnail", out var th) && th.ValueKind == JsonValueKind.String)
        {
            var thStr = th.GetString();
            if (!string.IsNullOrEmpty(thStr) && (thStr.StartsWith("http", StringComparison.OrdinalIgnoreCase)))
                imageUrl = thStr;
        }
        if (imageUrl == null && d.TryGetProperty("url", out var u))
        {
            var uStr = u.GetString();
            if (IsImageUrl(uStr ?? "")) imageUrl = uStr;
        }
        var sub = subreddit ?? (d.TryGetProperty("subreddit", out var sr) ? sr.GetString() : null);
        var tag = d.TryGetProperty("link_flair_text", out var lf) ? lf.GetString() : null;
        return new Post { Title = title, Url = url, ImageUrl = imageUrl, Subreddit = sub, Author = author, Published = created, Tag = tag };
    }

    public async Task<IReadOnlyList<Post>> GetMultipleFeedsAsync(IEnumerable<SubscribedItem> items, CancellationToken ct = default)
    {
        var all = new List<Post>();
        foreach (var item in items)
        {
            try
            {
                var (posts, _, _) = await (item.IsUser ? GetUserPageAsync(item.Name, null, null, ct) : GetSubredditPageAsync(item.Name, null, null, ct)).ConfigureAwait(false);
                foreach (var p in posts)
                    all.Add(p);
            }
            catch
            {
                // skip failed feed
            }
        }
        return all.OrderByDescending(p => p.Published).ToList();
    }

    private async Task<IReadOnlyList<Post>> FetchFeedAsync(string feedUrl, string? subreddit = null, bool isUser = false, CancellationToken ct = default)
    {
        await using var stream = await _http.GetStreamAsync(feedUrl, ct).ConfigureAwait(false);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { Async = true });
        var feed = SyndicationFeed.Load(reader);

        var list = new List<Post>();
        foreach (var item in feed.Items)
        {
            var post = ItemToPost(item, subreddit, isUser ? feed.Title?.Text : null);
            list.Add(post);
        }
        return list;
    }

    private static Post ItemToPost(SyndicationItem item, string? subreddit, string? userTitle)
    {
        var link = item.Links.FirstOrDefault(l => l.RelationshipType == "alternate") ?? item.Links.FirstOrDefault();
        var url = link?.Uri?.ToString() ?? "";

        string? imageUrl = null;
        if (item.Content is TextSyndicationContent content)
            imageUrl = ExtractImageUrl(content.Text);
        if (imageUrl == null && item.Summary is TextSyndicationContent summary)
            imageUrl = ExtractImageUrl(summary.Text);
        if (imageUrl == null)
        {
            foreach (var l in item.Links)
            {
                if (l.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true)
                {
                    imageUrl = l.Uri?.ToString();
                    break;
                }
                var u = l.Uri?.ToString() ?? "";
                if (IsImageUrl(u)) { imageUrl = u; break; }
            }
        }

        return new Post
        {
            Title = item.Title?.Text ?? "",
            Url = url,
            ImageUrl = imageUrl,
            Subreddit = subreddit,
            Author = item.Authors.FirstOrDefault()?.Name ?? userTitle,
            Published = item.PublishDate,
            Summary = (item.Summary as TextSyndicationContent)?.Text
        };
    }

    private static string? ExtractImageUrl(string? html)
    {
        if (string.IsNullOrEmpty(html)) return null;
        var imgMatch = System.Text.RegularExpressions.Regex.Match(html, @"<img[^>]+src=[""]([^""]+)[""]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (imgMatch.Success) return imgMatch.Groups[1].Value;
        var hrefMatch = System.Text.RegularExpressions.Regex.Match(html, @"href=[""](https?://[^""]+\.(?:jpg|jpeg|png|gif|webp))[""]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (hrefMatch.Success) return hrefMatch.Groups[1].Value;
        var redditImg = System.Text.RegularExpressions.Regex.Match(html, @"href=[""](https?://(?:i\.redd\.it|preview\.redd\.it|external-preview\.redd\.it)/[^""]+)[""]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return redditImg.Success ? redditImg.Groups[1].Value : null;
    }

    private static bool IsImageUrl(string url)
    {
        if (string.IsNullOrEmpty(url)) return false;
        return url.Contains("i.redd.it", StringComparison.OrdinalIgnoreCase) ||
               url.Contains("i.imgur.com", StringComparison.OrdinalIgnoreCase) ||
               url.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
               url.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ||
               url.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
               url.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) ||
               url.EndsWith(".webp", StringComparison.OrdinalIgnoreCase);
    }
}
