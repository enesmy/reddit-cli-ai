# Reddit CLI

A command-line interface for reading Reddit. It uses RSS and JSON feeds for read-only access. You can view post titles, content, images, and now comments directly in your terminal.

## Features

- **Read-only Reddit experience**: Quick browsing without overhead.
- **Content Viewer**: Read post text directly in the CLI.
- **Image Support**: Press 'I' to view images in a separate window (Windows only).
- **Nested Comments**: Press 'Y' to view post comments in a nested tree format.
- **Subscriptions**: Follow your favorite subreddits and users to create a custom home feed.

## Requirements

- .NET 8 SDK
- Windows (Windows Forms is used for the image viewer)

## Build and Run

```bash
dotnet build RedditCli.sln
dotnet run --project RedditCli
```

## Commands

| Command | Description |
|-------|----------|
| `r <subreddit>` | Opens a subreddit feed (e.g., `r programming`) |
| `u <username>` | Opens a user's submitted posts (e.g., `u EnesMY`) |
| `home` | Opens a merged feed of all your subscriptions |
| `sub r/<name>` or `sub u/<name>` | Subscribe to a subreddit or user |
| `unsub r/<name>` or `unsub u/<name>` | Unsubscribe |
| `list` | Show your current subscriptions |
| `quit` / `q` | Exit the application |

## Navigation (While in a Feed)

- **↑ / ↓** — Move selection up or down.
- **Enter** — View the content of the selected post (renders in CLI).
- **Y** — View nested comments for the selected post.
- **I** — View the post's image (if available).
- **← / →** or **1–9** — Change pages.
- **Q** — Return to the command prompt.

## Subscriptions

Subscriptions are stored locally in your user profile:
`%LocalAppData%\RedditCli\subscriptions.json`

When you type `home`, the app merges the feeds from all your subscribed subreddits and users into a single chronological list.

## Usage Example

```bash
> sub r/programming
> sub r/dotnet
> home
Loading Home (subscribed)...
=== Home (subscribed) === (↑/↓ move, Enter view, Y comments, I image, Q back)
> 1. Some post title [IMG]
  2. Another post
...
```
Navigate using arrow keys. Press **Enter** to read text, **Y** to read comments, and **I** to pop open an image window.
