using System.Net.Http;

namespace RedditCli;

/// <summary>
/// Shows an image from URL. Downloads in background, displays in form. Deletes temp file when form closes.
/// </summary>
public class ImageViewerForm : Form
{
    private string? _tempPath;
    private static readonly HttpClient Http = new() { DefaultRequestHeaders = { { "User-Agent", "RedditCli/1.0" } } };

    public ImageViewerForm(string imageUrl)
    {
        Text = "Image";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(900, 700);
        FormBorderStyle = FormBorderStyle.Sizable;
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };

        var pic = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.Black
        };
        Controls.Add(pic);

        _ = LoadImageAsync(pic, imageUrl);
    }

    private async Task LoadImageAsync(PictureBox pic, string url)
    {
        try
        {
            var bytes = await Http.GetByteArrayAsync(url).ConfigureAwait(true);
            var ext = Path.GetExtension(new Uri(url).LocalPath);
            if (string.IsNullOrEmpty(ext) || ext.Length > 5) ext = ".jpg";
            _tempPath = Path.Combine(Path.GetTempPath(), $"reddit_cli_{Guid.NewGuid():N}{ext}");
            await File.WriteAllBytesAsync(_tempPath, bytes).ConfigureAwait(true);

            await this.InvokeIfRequired(() =>
            {
                pic.Image?.Dispose();
                pic.Image = Image.FromFile(_tempPath);
                Text = "Image (Esc to close)";
            }).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            await this.InvokeIfRequired(() =>
            {
                Text = "Error loading image";
                pic.Image = null;
                using var g = pic.CreateGraphics();
                g.DrawString(ex.Message, SystemFonts.DefaultFont, Brushes.White, 10, 10);
            }).ConfigureAwait(true);
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        try
        {
            if (_tempPath != null && File.Exists(_tempPath))
                File.Delete(_tempPath);
        }
        catch { /* ignore */ }
        base.OnFormClosed(e);
    }
}

internal static class FormExt
{
    public static Task InvokeIfRequired(this Form form, Action action)
    {
        if (form.InvokeRequired)
            return Task.Run(() => form.Invoke(action));
        action();
        return Task.CompletedTask;
    }
}
