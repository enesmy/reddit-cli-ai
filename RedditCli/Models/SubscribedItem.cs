namespace RedditCli.Models;

public class SubscribedItem
{
    public string Name { get; set; } = "";  // subreddit name or username
    public bool IsUser { get; set; }        // true = user feed, false = subreddit
}
