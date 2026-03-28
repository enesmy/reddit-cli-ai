namespace RedditCli.Models;

public class Post
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public string? ImageUrl { get; set; }
    public string? Subreddit { get; set; }
    public string? Author { get; set; }
    public DateTimeOffset Published { get; set; }
    public string? Summary { get; set; }
    public string? Tag { get; set; }
}
