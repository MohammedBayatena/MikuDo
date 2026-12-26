using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace MikuDo.Services;

/// <summary>
/// What a diagram's bar in a preview asks of the app: its Mermaid code on the
/// clipboard, or a picture of it saved to a file.
/// </summary>
public static class PreviewDiagrams
{
    /// <summary>
    /// Does what a message from a diagram's bar asks; false for any other
    /// message. A saved picture is offered under a name starting with
    /// <paramref name="name"/>, the note's or the task's.
    /// </summary>
    public static bool Handle(WebView2 view, string message, string? name)
    {
        if (message.StartsWith("diagram-copy:"))
        {
            Copy(message["diagram-copy:".Length..]);
            return true;
        }
        if (message.StartsWith("diagram-save:"))
        {
            if (int.TryParse(message.AsSpan("diagram-save:".Length), out var index)) _ = SaveAsync(view, index, name);
            return true;
        }
        return false;
    }

    private static void Copy(string source)
    {
        try
        {
            Clipboard.SetText(NoteFiles.WithLineEndings(source.TrimEnd('\n'), "\r\n"));
        }
        catch (Exception ex)
        {
            // Another program can be holding the clipboard.
            LogService.Error("Could not copy a diagram's code", ex);
        }
    }

    /// <summary>Asks where to save a picture of diagram <paramref name="index"/>, then takes it and writes it there.</summary>
    private static async Task SaveAsync(WebView2 view, int index, string? name)
    {
        var stem = string.Concat((string.IsNullOrWhiteSpace(name) ? "Diagram" : $"{name.Trim()} diagram")
                                     .Split(Path.GetInvalidFileNameChars()));
        var dialog = new SaveFileDialog
        {
            Title = "Save diagram",
            FileName = index == 0 ? stem : $"{stem} {index + 1}",
            Filter = "PNG image|*.png",
            DefaultExt = ".png",
            AddExtension = true,
            OverwritePrompt = true
        };
        var owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);
        if (dialog.ShowDialog(owner) != true) return;

        try
        {
            var picture = await PictureAsync(view, index);
            if (picture == null)
            {
                DialogService.Notify("The diagram is no longer on the page.", "Save diagram");
                return;
            }
            await File.WriteAllBytesAsync(dialog.FileName, picture);
        }
        catch (Exception ex)
        {
            LogService.Error($"Could not save a diagram to {dialog.FileName}", ex);
            DialogService.Notify($"The diagram could not be saved:\n{ex.Message}", "Save diagram");
        }
    }

    /// <summary>
    /// A PNG of diagram <paramref name="index"/> as the page draws it, at
    /// twice the size it is drawn, without the zoom or the bar; null when the
    /// page has no such diagram.
    /// </summary>
    /// <remarks>
    /// Taken by the browser itself, so it has the page's own type and colours,
    /// which a copy of the drawing on its own would not. The browser places
    /// the picture in pixels of the page at 100%, and the page measures in
    /// its own pixels, which the preview's zoom makes larger.
    /// </remarks>
    public static async Task<byte[]?> PictureAsync(WebView2 view, int index)
    {
        var core = view.CoreWebView2;
        var zoom = view.ZoomFactor > 0 ? view.ZoomFactor : 1;
        var shown = $"window.mikudoDiagrams && window.mikudoDiagrams[{index}]";
        var pose = await core.ExecuteScriptAsync($"{shown} ? {shown}.pose() : null");
        try
        {
            using var where = JsonDocument.Parse(pose);
            if (where.RootElement.ValueKind != JsonValueKind.Object) return null;

            var at = where.RootElement;
            var request = JsonSerializer.Serialize(new
            {
                format = "png",
                captureBeyondViewport = !at.GetProperty("inView").GetBoolean(),
                clip = new
                {
                    x = at.GetProperty("x").GetDouble() * zoom,
                    y = at.GetProperty("y").GetDouble() * zoom,
                    width = at.GetProperty("width").GetDouble() * zoom,
                    height = at.GetProperty("height").GetDouble() * zoom,
                    scale = 2 / zoom
                }
            });
            var shot = await core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", request);
            using var result = JsonDocument.Parse(shot);
            return Convert.FromBase64String(result.RootElement.GetProperty("data").GetString() ?? string.Empty);
        }
        finally
        {
            await core.ExecuteScriptAsync($"{shown} && {shown}.unpose()");
        }
    }
}
