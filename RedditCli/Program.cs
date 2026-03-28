using RedditCli.Models;
using RedditCli.Services;

namespace RedditCli;

static class Program
{
    private const int PostsPerPage = 25;

    private static readonly RssService Rss = new();
    private static readonly SubscribeService SubService = new();
    private static readonly ReadTrackService ReadTrack = new();
    private static List<Post> _currentPosts = new();
    private static int _selectedIndex;
    private static int _currentPage = 1;
    private static string _currentPrompt = "home";
    /// <summary>r = subreddit, u = user, home = merged list (no lazy).</summary>
    private static string _feedKind = "home";
    private static string _feedArg = "";
    private static string? _afterCursor;
    private static string? _beforeCursor;
    /// <summary>Lazy feed: cache of loaded pages so Left goes to actual previous page. Index 0 = page 1.</summary>
    private static readonly List<(List<Post> posts, string? after, string? before)> _lazyPageCache = new();

    static async Task Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; Environment.Exit(0); };

        Console.WriteLine("Reddit CLI v1.0. Type 'home' to load your feed or 'sub' to see subscriptions.");

        while (true)
        {
            Console.Write("\n> ");
            var line = Console.ReadLine()?.Trim() ?? "";
            if (string.IsNullOrEmpty(line)) continue;

            ClearScreen();
            var parts = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            var cmd = parts[0].ToLowerInvariant();
            var arg = parts.Length > 1 ? parts[1].Trim() : "";

            switch (cmd)
            {
                case "r":
                    if (string.IsNullOrEmpty(arg)) { Console.WriteLine("Usage: r <subreddit>"); break; }
                    await LoadSubredditAsync(arg).ConfigureAwait(false);
                    break;
                case "u":
                    if (string.IsNullOrEmpty(arg)) { Console.WriteLine("Usage: u <username>"); break; }
                    await LoadUserAsync(arg).ConfigureAwait(false);
                    break;
                case "home":
                    await ShowHomeAsync().ConfigureAwait(false);
                    break;
                case "sub":
                case "subscribe":
                    if (string.IsNullOrEmpty(arg)) { PrintSubList(); break; }
                    if (arg.StartsWith("r/", StringComparison.OrdinalIgnoreCase))
                    {
                        SubService.Subscribe(arg[2..].Trim(), false);
                        Console.WriteLine($"Subscribed to r/{arg[2..].Trim()}");
                    }
                    else if (arg.StartsWith("u/", StringComparison.OrdinalIgnoreCase))
                    {
                        SubService.Subscribe(arg[2..].Trim(), true);
                        Console.WriteLine($"Subscribed to u/{arg[2..].Trim()}");
                    }
                    else
                    {
                        SubService.Subscribe(arg, false);
                        Console.WriteLine($"Subscribed to r/{arg}");
                    }
                    break;
                case "unsub":
                case "unsubscribe":
                    if (string.IsNullOrEmpty(arg)) { Console.WriteLine("Usage: unsub <r/subreddit|u/username>"); break; }
                    if (arg.StartsWith("r/", StringComparison.OrdinalIgnoreCase))
                        SubService.Unsubscribe(arg[2..].Trim(), false);
                    else if (arg.StartsWith("u/", StringComparison.OrdinalIgnoreCase))
                        SubService.Unsubscribe(arg[2..].Trim(), true);
                    else
                        SubService.Unsubscribe(arg, false);
                    Console.WriteLine($"Unsubscribed {arg}");
                    break;
                case "list":
                case "subs":
                    PrintSubList();
                    break;
                case "quit":
                case "exit":
                case "q":
                    return;
                default:
                    Console.WriteLine("Commands: r <subreddit> | u <username> | home | sub [r/x|u/y] | unsub r/x | list | quit");
                    break;
            }
        }
    }

    private static void PrintSubList()
    {
        var subs = SubService.Load().ToList();
        Console.WriteLine("=== Your subscriptions (sub / unsub / list) ===");
        if (subs.Count == 0)
        {
            Console.WriteLine("  (none)");
            Console.WriteLine("  Add: sub r/SubredditName   or   sub u/Username");
            Console.WriteLine("  Example: sub r/programming");
            return;
        }
        Console.WriteLine($"  Total: {subs.Count}");
        foreach (var s in subs)
            Console.WriteLine("  · " + (s.IsUser ? $"u/{s.Name}" : $"r/{s.Name}"));
    }

    private static void SubscribeToCurrentChannel()
    {
        if (!IsLazyFeed || string.IsNullOrEmpty(_feedArg)) return;
        var isUser = _feedKind == "u";
        SubService.Subscribe(_feedArg, isUser);
        var label = isUser ? $"u/{_feedArg}" : $"r/{_feedArg}";
        Console.WriteLine($"\n  Subscribed to {label}");
        Console.WriteLine("  (Press any key to continue)");
        Console.ReadKey(true);
        RenderList();
    }

    private static void UnsubscribeFromCurrentChannel()
    {
        if (!IsLazyFeed || string.IsNullOrEmpty(_feedArg)) return;
        var isUser = _feedKind == "u";
        SubService.Unsubscribe(_feedArg, isUser);
        var label = isUser ? $"u/{_feedArg}" : $"r/{_feedArg}";
        Console.WriteLine($"\n  Unsubscribed from {label}");
        Console.WriteLine("  (Press any key to continue)");
        Console.ReadKey(true);
        RenderList();
    }

    private static async Task ShowHomeAsync()
    {
        var subs = SubService.Load().ToList();
        if (subs.Count == 0)
        {
            Console.WriteLine("No subscriptions. Add some with: sub r/SubredditName");
            Console.WriteLine("Example: sub r/programming");
            _currentPosts = new List<Post>();
            _currentPrompt = "home";
            return;
        }
        await LoadHomeAsync(subs).ConfigureAwait(false);
    }

    private static async Task LoadSubredditAsync(string subreddit)
    {
        _feedKind = "r";
        _feedArg = subreddit;
        _currentPrompt = $"r/{subreddit}";
        await LoadLazyPageAsync(null, null).ConfigureAwait(false);
    }

    private static async Task LoadUserAsync(string username)
    {
        _feedKind = "u";
        _feedArg = username;
        _currentPrompt = $"u/{username}";
        await LoadLazyPageAsync(null, null).ConfigureAwait(false);
    }

    private static async Task LoadLazyPageAsync(string? after, string? before)
    {
        ShowLoading($"Loading {_currentPrompt}...");
        try
        {
            await FetchLazyPageAsync(after, before).ConfigureAwait(false);
            _selectedIndex = 0;
            RenderList();
            await RunListNavigationAsync();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error: {ex.Message}");
        }
    }

    private static void ShowLoading(string message = "Loading...")
    {
        ClearScreen();
        Console.WriteLine(message);
    }

    private static async Task FetchLazyPageAsync(string? after, string? before)
    {
        if (after != null)
            ReadTrack.MarkAsListed(_currentPosts.Select(x => x.Url));
        (IReadOnlyList<Post> posts, var nextAfter, var nextBefore) = _feedKind == "u"
            ? await Rss.GetUserPageAsync(_feedArg, after, before).ConfigureAwait(false)
            : await Rss.GetSubredditPageAsync(_feedArg, after, before).ConfigureAwait(false);
        var list = posts.ToList();
        _currentPosts = list;
        _afterCursor = nextAfter;
        _beforeCursor = nextBefore;
        if (after != null)
        {
            _currentPage++;
            _lazyPageCache.Add((list, nextAfter, nextBefore));
        }
        else
        {
            _currentPage = 1;
            _lazyPageCache.Clear();
            _lazyPageCache.Add((list, nextAfter, nextBefore));
        }
    }

    private static void GoToLazyPreviousPage()
    {
        if (_currentPage <= 1 || _currentPage - 1 > _lazyPageCache.Count) return;
        ReadTrack.MarkAsListed(_currentPosts.Select(x => x.Url));
        var prev = _lazyPageCache[_currentPage - 2];
        _currentPosts = prev.posts;
        _afterCursor = prev.after;
        _beforeCursor = prev.before;
        _currentPage--;
    }

    private static async Task LoadHomeAsync(List<SubscribedItem> subs)
    {
        ClearScreen();
        Console.WriteLine("=== Subscriptions ===");
        if (subs.Count == 0)
        {
            Console.WriteLine("  (none) Use: sub r/Name or sub u/Username");
        }
        else
        {
            foreach (var s in subs)
                Console.WriteLine("  · " + (s.IsUser ? $"u/{s.Name}" : $"r/{s.Name}"));
        }
        Console.WriteLine("\nLoading Home feed...");
        try
        {
            _feedKind = "home";
            _feedArg = "";
            _currentPosts = (await Rss.GetMultipleFeedsAsync(subs).ConfigureAwait(false)).ToList();
            _afterCursor = null;
            _beforeCursor = null;
            _selectedIndex = 0;
            _currentPage = 1;
            _currentPrompt = "Home (subscribed)";
            RenderList();
            await RunListNavigationAsync();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error: {ex.Message}");
        }
    }

    private static bool IsLazyFeed => _feedKind == "r" || _feedKind == "u";
    private static int TotalPages => _currentPosts.Count == 0 ? 1 : (int)Math.Ceiling(_currentPosts.Count / (double)PostsPerPage);

    private static void RenderList()
    {
        ClearScreen();
        var subHint = IsLazyFeed ? "S/X sub/unsub | " : "";
        Console.WriteLine($"=== {_currentPrompt} === ({subHint}↑/↓, Enter view, I image, ←/→ page, Q back)");

        if (_currentPosts.Count == 0)
        {
            Console.WriteLine("No posts.");
            RenderPageFooter();
            return;
        }

        if (IsLazyFeed)
        {
            _currentPage = Math.Max(1, _currentPage);
            _selectedIndex = Math.Clamp(_selectedIndex, 0, _currentPosts.Count - 1);
            for (int i = 0; i < _currentPosts.Count; i++)
            {
                var p = _currentPosts[i];
                SetPostColor(p.Url);
                var marker = i == _selectedIndex ? ">" : " ";
                var imgHint = !string.IsNullOrEmpty(p.ImageUrl) ? " [IMG]" : "";
                var tagHint = !string.IsNullOrEmpty(p.Tag) ? $" ({p.Tag})" : "";
                var title = p.Title.Length > 80 ? p.Title[..77] + "..." : p.Title;
                Console.WriteLine($"{marker} {(_currentPage - 1) * PostsPerPage + i + 1}. {title}{tagHint}{imgHint}");
            }
        }
        else
        {
            _currentPage = Math.Clamp(_currentPage, 1, TotalPages);
            int start = (_currentPage - 1) * PostsPerPage;
            int end = Math.Min(start + PostsPerPage, _currentPosts.Count);
            _selectedIndex = Math.Clamp(_selectedIndex, start, end - 1);
            for (int i = start; i < end; i++)
            {
                var p = _currentPosts[i];
                SetPostColor(p.Url);
                var marker = i == _selectedIndex ? ">" : " ";
                var imgHint = !string.IsNullOrEmpty(p.ImageUrl) ? " [IMG]" : "";
                var tagHint = !string.IsNullOrEmpty(p.Tag) ? $" ({p.Tag})" : "";
                var title = p.Title.Length > 80 ? p.Title[..77] + "..." : p.Title;
                Console.WriteLine($"{marker} {i + 1}. {title}{tagHint}{imgHint}");
            }
        }

        Console.ResetColor();
        RenderPageFooter();
    }

    private static void MarkCurrentPageAsListed()
    {
        if (_currentPosts.Count == 0) return;
        int start = (_currentPage - 1) * PostsPerPage;
        int end = Math.Min(start + PostsPerPage, _currentPosts.Count);
        if (start >= end) return;
        ReadTrack.MarkAsListed(_currentPosts.Skip(start).Take(end - start).Select(x => x.Url));
    }

    private static void ClearScreen()
    {
        Console.ResetColor();
        try
        {
            // ANSI escape codes: 
            // \x1b[H  -> Move cursor to home (top-left)
            // \x1b[2J -> Clear entire screen
            // \x1b[3J -> Clear scrollback buffer (important for Windows Terminal/VS Code)
            Console.Write("\x1b[H\x1b[2J\x1b[3J");
            Console.Clear();
            Console.SetCursorPosition(0, 0);
        }
        catch
        {
            // Fallback for limited terminals
            try { Console.Write("\x1b[H\x1b[2J"); } catch { }
        }
    }

    private static void SetPostColor(string? url)
    {
        if (ReadTrack.IsRead(url))
            Console.ForegroundColor = ConsoleColor.DarkGray;
        else if (!ReadTrack.WasListed(url))
            Console.ForegroundColor = ConsoleColor.Green;
        else
            Console.ForegroundColor = ConsoleColor.White;
    }

    private static void RenderPageFooter()
    {
        if (_currentPosts.Count == 0) return;
        var parts = new List<string>();
        if (IsLazyFeed)
        {
            parts.Add($"Page {_currentPage}");
            if (_currentPage > 1) parts.Add("← Prev");
            if (_afterCursor != null) parts.Add("Next →");
        }
        else
        {
            for (int p = 1; p <= TotalPages; p++)
                parts.Add(p == _currentPage ? $"[Page {p}]" : $"Page {p}");
        }
        Console.WriteLine();
        Console.WriteLine("--- " + string.Join(" · ", parts) + " ---");
    }

    private static async Task RunListNavigationAsync()
    {
        bool wasVisible = true;
        try { wasVisible = Console.CursorVisible; } catch { }
        try { Console.CursorVisible = false; } catch { }

        try
        {
            while (true)
            {
                var key = Console.ReadKey(true);
                if (key.Key == ConsoleKey.Q)
                    return;

                if (_currentPosts.Count == 0) continue;

                switch (key.Key)
                {
                    case ConsoleKey.UpArrow:
                        if (IsLazyFeed)
                        {
                            _selectedIndex = Math.Max(0, _selectedIndex - 1);
                        }
                        else
                        {
                            _selectedIndex = Math.Max(0, _selectedIndex - 1);
                            if (_selectedIndex < (_currentPage - 1) * PostsPerPage)
                                _currentPage = Math.Max(1, _currentPage - 1);
                        }
                        RenderList();
                        break;
                    case ConsoleKey.DownArrow:
                        if (IsLazyFeed)
                        {
                            _selectedIndex = Math.Min(_currentPosts.Count - 1, _selectedIndex + 1);
                        }
                        else
                        {
                            _selectedIndex = Math.Min(_currentPosts.Count - 1, _selectedIndex + 1);
                            if (_selectedIndex >= _currentPage * PostsPerPage)
                                _currentPage = Math.Min(TotalPages, _currentPage + 1);
                        }
                        RenderList();
                        break;
                    case ConsoleKey.LeftArrow:
                        if (IsLazyFeed && _currentPage > 1)
                        {
                            GoToLazyPreviousPage();
                            _selectedIndex = 0;
                            RenderList();
                        }
                        else if (!IsLazyFeed && _currentPage > 1)
                        {
                            MarkCurrentPageAsListed();
                            _currentPage--;
                            _selectedIndex = (_currentPage - 1) * PostsPerPage;
                            RenderList();
                        }
                        break;
                    case ConsoleKey.RightArrow:
                        if (IsLazyFeed && _afterCursor != null)
                        {
                            ShowLoading();
                            await FetchLazyPageAsync(_afterCursor, null);
                            _selectedIndex = 0;
                            RenderList();
                        }
                        else if (!IsLazyFeed && _currentPage < TotalPages)
                        {
                            MarkCurrentPageAsListed();
                            _currentPage++;
                            _selectedIndex = (_currentPage - 1) * PostsPerPage;
                            RenderList();
                        }
                        break;
                    case ConsoleKey.Enter:
                        await ShowCurrentContentAsync();
                        break;
                    case ConsoleKey.Y:
                        if (_selectedIndex >= 0 && _selectedIndex < _currentPosts.Count)
                        {
                            await ShowCommentsAsync(_currentPosts[_selectedIndex].Url);
                            RenderList();
                        }
                        break;
                    case ConsoleKey.I:
                        OpenCurrentImage();
                        break;
                    case ConsoleKey.S:
                        SubscribeToCurrentChannel();
                        break;
                    case ConsoleKey.X:
                        UnsubscribeFromCurrentChannel();
                        break;
                    case ConsoleKey.D1:
                    case ConsoleKey.D2:
                    case ConsoleKey.D3:
                    case ConsoleKey.D4:
                    case ConsoleKey.D5:
                    case ConsoleKey.D6:
                    case ConsoleKey.D7:
                    case ConsoleKey.D8:
                    case ConsoleKey.D9:
                        if (!IsLazyFeed) { int pageNum = key.Key - ConsoleKey.D1 + 1; if (pageNum <= TotalPages) { MarkCurrentPageAsListed(); _currentPage = pageNum; _selectedIndex = (_currentPage - 1) * PostsPerPage; RenderList(); } }
                        break;
                    case ConsoleKey.NumPad1:
                    case ConsoleKey.NumPad2:
                    case ConsoleKey.NumPad3:
                    case ConsoleKey.NumPad4:
                    case ConsoleKey.NumPad5:
                    case ConsoleKey.NumPad6:
                    case ConsoleKey.NumPad7:
                    case ConsoleKey.NumPad8:
                    case ConsoleKey.NumPad9:
                        if (!IsLazyFeed) { int np = key.Key - ConsoleKey.NumPad1 + 1; if (np <= TotalPages) { MarkCurrentPageAsListed(); _currentPage = np; _selectedIndex = (_currentPage - 1) * PostsPerPage; RenderList(); } }
                        break;
                    default:
                        break;
                }
            }
        }
        finally
        {
            try { Console.CursorVisible = wasVisible; } catch { }
        }
    }

    private static async Task ShowCurrentContentAsync()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _currentPosts.Count) return;
        var p = _currentPosts[_selectedIndex];

        while (true)
        {
            ClearScreen();
            Console.WriteLine("Loading content...");
            var content = await Rss.GetPostContentAsync(p.Url).ConfigureAwait(false);

            ReadTrack.MarkAsRead(p.Url);

            ClearScreen();
            if (content == null)
            {
                Console.WriteLine("=== " + p.Title + " ===\n");
                Console.WriteLine("(Could not load full content.)");
            }
            else
            {
                Console.WriteLine("=== " + content.Value.title + " ===\n");
                if (!string.IsNullOrWhiteSpace(content.Value.body))
                    WriteWrapped(content.Value.body);
                else
                    Console.WriteLine("(No text content.)");
            }
            if (!string.IsNullOrEmpty(p.Url))
                Console.WriteLine("\nLink: " + p.Url);

            var hasAuthor = !string.IsNullOrWhiteSpace(p.Author) && !string.Equals(p.Author, "[deleted]", StringComparison.OrdinalIgnoreCase);
            var authorSuffix = hasAuthor ? " | U = author posts (u/" + p.Author + ")" : "";
            Console.WriteLine($"\n--- Y = comments{authorSuffix} | any key = back ---");

            var key = Console.ReadKey(true);
            if (key.Key == ConsoleKey.Y)
            {
                await ShowCommentsAsync(p.Url);
                continue; // Re-show post content after returning from comments
            }
            if (hasAuthor && key.Key == ConsoleKey.U)
            {
                await LoadUserAsync(p.Author!.Trim());
                break;
            }
            else
            {
                RenderList();
                break;
            }
        }
    }

    private static async Task ShowCommentsAsync(string postUrl)
    {
        ClearScreen();
        Console.WriteLine("Loading comments...");
        var comments = await Rss.GetCommentsAsync(postUrl).ConfigureAwait(false);

        ClearScreen();
        Console.WriteLine("=== Comments ===\n");
        if (comments.Count == 0)
        {
            Console.WriteLine("(No comments found or could not load.)");
        }
        else
        {
            foreach (var c in comments)
            {
                PrintCommentsRecursive(c);
            }
        }

        Console.WriteLine("\n--- Press any key to return to post ---");
        Console.ReadKey(true);
    }

    private static void PrintCommentsRecursive(Comment c)
    {
        var prefix = "";
        for (int i = 0; i < c.Depth; i++) prefix += "** ";
        
        var line = $"{prefix}{c.Author}----> {c.Body.Replace("\n", " ").Replace("\r", "")}";
        // Limiting body length for readable list view? 
        // The user example shows a compact view.
        WriteWrapped(line);

        foreach (var reply in c.Replies)
        {
            PrintCommentsRecursive(reply);
        }
    }

    private static void WriteWrapped(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        var width = Console.WindowWidth > 10 ? Console.WindowWidth - 2 : 78;
        var lines = text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd();
            if (line.Length == 0)
            {
                Console.WriteLine();
                continue;
            }

            int idx = 0;
            while (idx < line.Length)
            {
                int len = Math.Min(width, line.Length - idx);
                // mümkünse boşlukta kır
                if (idx + len < line.Length)
                {
                    int lastSpace = line.LastIndexOf(' ', idx + len, len);
                    if (lastSpace > idx)
                        len = lastSpace - idx;
                }
                Console.WriteLine(line.Substring(idx, len));
                idx += len;
                while (idx < line.Length && line[idx] == ' ')
                    idx++;
            }
        }
    }

    private static void OpenCurrentImage()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _currentPosts.Count) return;
        var imgUrl = _currentPosts[_selectedIndex].ImageUrl;
        if (string.IsNullOrEmpty(imgUrl))
        {
            Console.WriteLine("No image for this post.");
            return;
        }
        try
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using var form = new ImageViewerForm(imgUrl);
            form.ShowDialog();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Could not show image: {ex.Message}");
        }
    }
}
