namespace MikuDo.Services;

/// <summary>
/// Checklist boxes a preview lets the user tick. Each box carries the line of
/// the Markdown it was drawn from, and a tick comes back to the app as that
/// line and the box's new state, for the app to write into the text.
/// </summary>
public static class PreviewChecklist
{
    /// <summary>
    /// Makes the page's boxes tickable. A tick shows its item done, or open
    /// again, on the page straight away, and is sent to the app.
    /// </summary>
    public const string Script = """
        (function () {
          document.querySelectorAll('input[type=checkbox][data-line]').forEach(function (box) {
            box.disabled = false;
            box.addEventListener('change', function () {
              var item = box.closest('li.task-list-item');
              if (item) item.classList.toggle('done', box.checked);
              window.chrome.webview.postMessage('tick:' + box.getAttribute('data-line') + ':' + (box.checked ? 1 : 0));
            });
          });
        })();
        """;

    /// <summary>"tick:LINE:1" ticks the box on that line; "tick:LINE:0" clears it.</summary>
    public static bool TryParse(string message, out int line, out bool done)
    {
        line = -1;
        done = false;
        if (!message.StartsWith("tick:")) return false;

        var parts = message[5..].Split(':');
        if (parts.Length != 2 || parts[1] is not ("0" or "1") || !int.TryParse(parts[0], out line) || line < 0) return false;
        done = parts[1] == "1";
        return true;
    }
}
