namespace RedditCli.Models;

public class Comment
{
    public string Author { get; set; } = "";
    public string Body { get; set; } = "";
    public List<Comment> Replies { get; set; } = new();
    public int Depth { get; set; }
}
