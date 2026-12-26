using System.IO;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using MikuDo.Models;

namespace MikuDo.Services;

/// <summary>
/// Scripts the previews load from disk, through a host name the browser maps
/// to a folder, rather than inline in each page.
/// </summary>
/// <remarks>
/// Mermaid is 2.5 MB. Inline, every preview would carry and parse it on every
/// render, diagram or not; served from a mapped folder it is fetched only by
/// a page that has a diagram.
/// </remarks>
public static class WebAssets
{
    /// <summary>The host the assets are served from. ".example" is reserved, so it cannot shadow a real site.</summary>
    public const string Host = "mikudo-assets.example";

    private static readonly object Gate = new();
    private static string? _folder;

    private static readonly string[] Files = { "mermaid.min.js", "mermaid.LICENSE.txt" };

    /// <summary>Where the assets are unpacked; each is rewritten when the app carries a different one.</summary>
    public static string Folder
    {
        get
        {
            lock (Gate) return _folder ??= Unpack();
        }
    }

    private static string Unpack()
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Mikudo", "web");
        Directory.CreateDirectory(folder);

        foreach (var name in Files)
        {
            try
            {
                using var source = typeof(WebAssets).Assembly.GetManifestResourceStream("MikuDo.Web." + name);
                if (source == null) continue;

                var target = Path.Combine(folder, name);
                if (File.Exists(target) && new FileInfo(target).Length == source.Length) continue;

                using var file = File.Create(target);
                source.CopyTo(file);
            }
            catch (IOException ex)
            {
                // Another window's browser may be reading the old copy; it is kept.
                LogService.Error($"Could not unpack {name}", ex);
            }
        }

        var fonts = Path.Combine(folder, "fonts");
        Directory.CreateDirectory(fonts);
        foreach (var weight in new[] { "Regular", "Medium", "SemiBold", "Bold", "ExtraBold" })
        {
            var name = $"PlusJakartaSans-{weight}.ttf";
            try
            {
                var info = System.Windows.Application.GetResourceStream(
                    new Uri($"pack://application:,,,/MikuDo;component/Assets/Fonts/{name}"));
                if (info == null) continue;
                using var source = info.Stream;
                var target = Path.Combine(fonts, name);
                if (File.Exists(target) && new FileInfo(target).Length == source.Length) continue;
                using var file = File.Create(target);
                source.CopyTo(file);
            }
            catch (IOException ex)
            {
                LogService.Error($"Could not unpack {name}", ex);
            }
        }
        return folder;
    }

    /// <summary>Lets a preview load the assets from https://<see cref="Host"/>/.</summary>
    public static void Map(CoreWebView2 core)
        => core.SetVirtualHostNameToFolderMapping(Host, Folder, CoreWebView2HostResourceAccessKind.Allow);

    /// <summary>
    /// Draws the page's ```mermaid blocks in the theme's colours. A block that
    /// does not parse shows why, with its source, and the rest of the page is
    /// unaffected. A page with no diagram never loads Mermaid.
    /// </summary>
    /// <remarks>
    /// Each diagram drawn has a bar, shown while the pointer is over it, to
    /// zoom in and out, go back to how it was drawn, open it over the whole
    /// page, copy its Mermaid code, and save a picture of it. Dragging moves
    /// it; over the whole page the wheel zooms, and Esc closes it. The app
    /// does the copying and saving, through <see cref="PreviewDiagrams"/>,
    /// which finds each diagram's controls by its number in
    /// window.mikudoDiagrams.
    /// </remarks>
    public static string MermaidScript()
    {
        var config = new Dictionary<string, object>
        {
            ["startOnLoad"] = false,
            ["securityLevel"] = "strict",
            ["theme"] = "base",
            ["fontFamily"] = "'Plus Jakarta Sans','Segoe UI',sans-serif",
            ["sequence"] = new Dictionary<string, object>
            {
                ["actorFontSize"] = 13,
                ["messageFontSize"] = 12.5,
                ["noteFontSize"] = 12,
                ["actorFontWeight"] = 600
            },
            ["themeVariables"] = new Dictionary<string, object>
            {
                ["darkMode"] = App.IsDark,
                ["fontFamily"] = "'Plus Jakarta Sans','Segoe UI',sans-serif",
                ["fontSize"] = "13px",
                ["background"] = Palette.Css("InlineAddBgBrush"),
                ["primaryColor"] = Palette.Css("AccentSoftBrush"),
                ["primaryBorderColor"] = Palette.Css("AccentBorderStrongBrush"),
                ["primaryTextColor"] = Palette.Css("TextPrimaryBrush"),
                ["secondaryColor"] = Palette.Css("SurfaceSubtleBrush"),
                ["secondaryBorderColor"] = Palette.Css("BorderBrush"),
                ["secondaryTextColor"] = Palette.Css("TextPrimaryBrush"),
                ["tertiaryColor"] = Palette.Css("SurfaceMutedBrush"),
                ["tertiaryBorderColor"] = Palette.Css("BorderBrush"),
                ["tertiaryTextColor"] = Palette.Css("TextPrimaryBrush"),
                ["lineColor"] = Palette.Css("TextMutedBrush"),
                ["textColor"] = Palette.Css("TextSecondaryBrush"),
                ["mainBkg"] = Palette.Css("AccentSoftBrush"),
                ["nodeBorder"] = Palette.Css("AccentBorderStrongBrush"),
                ["clusterBkg"] = Palette.Css("SurfaceSubtleBrush"),
                ["clusterBorder"] = Palette.Css("BorderBrush"),
                ["edgeLabelBackground"] = Palette.Css("InlineAddBgBrush"),
                ["actorBkg"] = Palette.Css("AccentSoftBrush"),
                ["actorBorder"] = Palette.Css("AccentBorderStrongBrush"),
                ["actorTextColor"] = Palette.Css("TextPrimaryBrush"),
                ["actorLineColor"] = Palette.Css("BorderBrush"),
                ["signalColor"] = Palette.Css("TextMutedBrush"),
                ["signalTextColor"] = Palette.Css("TextSecondaryBrush"),
                ["noteBkgColor"] = Palette.Css("SurfaceSubtleBrush"),
                ["noteBorderColor"] = Palette.Css("BorderBrush"),
                ["noteTextColor"] = Palette.Css("TextSecondaryBrush")
            }
        };

        return """
            (function () {
              var blocks = Array.prototype.slice.call(document.querySelectorAll('pre.mermaid, div.mermaid, pre > code.language-mermaid'));
              if (!blocks.length) return;
              var config =
            """ + JsonSerializer.Serialize(config) + """
            ;
              function place(block) {
                var host = block.tagName === 'CODE' ? block.parentNode : block;
                var figure = document.createElement('div');
                figure.className = 'mikudo-diagram';
                host.parentNode.replaceChild(figure, host);
                return figure;
              }
              function fail(figure, title, detail, source) {
                figure.className = 'mikudo-diagram-error';
                figure.textContent = '';
                var head = document.createElement('div'); head.className = 'mikudo-diagram-error-title'; head.textContent = title;
                figure.appendChild(head);
                if (detail) { var why = document.createElement('div'); why.className = 'mikudo-diagram-error-detail'; why.textContent = detail; figure.appendChild(why); }
                var code = document.createElement('pre'); code.textContent = source; figure.appendChild(code);
              }
              function firstLines(text) { return String(text || '').split('\n').slice(0, 4).join('\n'); }
              var icons = {
                in: 'M12 5v14M5 12h14',
                out: 'M5 12h14',
                reset: 'M3 12a9 9 0 1 0 2.64-6.36L3 8M3 3v5h5',
                full: 'M8 3H5a2 2 0 0 0-2 2v3M21 8V5a2 2 0 0 0-2-2h-3M16 21h3a2 2 0 0 0 2-2v-3M3 16v3a2 2 0 0 0 2 2h3',
                close: 'M18 6 6 18M6 6l12 12',
                copy: 'M9 9h10a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2h-8a2 2 0 0 1-2-2zM5 15H4a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v1',
                save: 'M12 3v12M7 10l5 5 5-5M5 21h14',
                done: 'M5 13l4 4L19 7'
              };
              function icon(name) { return '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="' + icons[name] + '"/></svg>'; }
              var diagrams = window.mikudoDiagrams = {};
              function controls(figure, index, source) {
                var svg = figure.querySelector('svg');
                if (!svg) return;
                var canvas = document.createElement('div');
                canvas.className = 'mikudo-diagram-canvas';
                figure.insertBefore(canvas, svg);
                canvas.appendChild(svg);
                figure.setAttribute('data-diagram', index);

                var view = { s: 1, x: 0, y: 0 };
                var bar = document.createElement('div');
                bar.className = 'mikudo-diagram-bar';
                var level = document.createElement('span');
                level.className = 'mikudo-diagram-level';
                function apply() {
                  canvas.style.transform = 'translate(' + view.x + 'px,' + view.y + 'px) scale(' + view.s + ')';
                  level.textContent = Math.round(view.s * 100) + '%';
                }
                // Zooms to s, keeping the point (x, y) of the drawing's box where it is.
                function zoomAt(s, x, y) {
                  s = Math.min(8, Math.max(0.25, s));
                  view.x = x - s * (x - view.x) / view.s;
                  view.y = y - s * (y - view.y) / view.s;
                  view.s = s;
                  apply();
                }
                function zoom(by) { zoomAt(view.s * by, canvas.offsetWidth / 2, canvas.offsetHeight / 2); }
                function reset() { view = { s: 1, x: 0, y: 0 }; apply(); }
                function button(name, tip, act) {
                  var b = document.createElement('button');
                  b.type = 'button';
                  b.title = tip;
                  b.innerHTML = icon(name);
                  b.addEventListener('click', function (e) { e.preventDefault(); e.stopPropagation(); act(b); });
                  bar.appendChild(b);
                  return b;
                }
                function gap() { bar.appendChild(document.createElement('i')); }

                var hold = null;
                function full(on) {
                  if (on === figure.classList.contains('full')) return;
                  if (on) {
                    // Holds the diagram's place on the page while it is over the whole page.
                    var style = getComputedStyle(figure);
                    hold = document.createElement('div');
                    hold.style.height = figure.offsetHeight + 'px';
                    hold.style.marginTop = style.marginTop;
                    hold.style.marginBottom = style.marginBottom;
                    figure.parentNode.insertBefore(hold, figure);
                    figure.classList.add('full');
                  } else {
                    figure.classList.remove('full');
                    if (hold) hold.remove();
                    hold = null;
                  }
                  fullButton.innerHTML = icon(on ? 'close' : 'full');
                  fullButton.title = on ? 'Close (Esc)' : 'Over the whole page';
                  reset();
                }

                button('out', 'Zoom out', function () { zoom(1 / 1.25); });
                bar.appendChild(level);
                button('in', 'Zoom in', function () { zoom(1.25); });
                button('reset', 'As drawn', reset);
                gap();
                button('copy', 'Copy the Mermaid code', function (b) {
                  window.chrome.webview.postMessage('diagram-copy:' + source);
                  b.innerHTML = icon('done');
                  b.classList.add('done');
                  setTimeout(function () { b.innerHTML = icon('copy'); b.classList.remove('done'); }, 1400);
                });
                button('save', 'Save as a picture…', function () { window.chrome.webview.postMessage('diagram-save:' + index); });
                var fullButton = button('full', 'Over the whole page', function () { full(!figure.classList.contains('full')); });
                figure.appendChild(bar);
                apply();

                var drag = null;
                figure.addEventListener('pointerdown', function (e) {
                  if (e.button !== 0 || e.target.closest('.mikudo-diagram-bar')) return;
                  drag = { id: e.pointerId, x: e.clientX, y: e.clientY, vx: view.x, vy: view.y };
                  figure.setPointerCapture(e.pointerId);
                  figure.classList.add('dragging');
                  e.preventDefault();
                });
                figure.addEventListener('pointermove', function (e) {
                  if (!drag || e.pointerId !== drag.id) return;
                  view.x = drag.vx + e.clientX - drag.x;
                  view.y = drag.vy + e.clientY - drag.y;
                  apply();
                });
                function drop(e) {
                  if (!drag || e.pointerId !== drag.id) return;
                  drag = null;
                  figure.classList.remove('dragging');
                }
                figure.addEventListener('pointerup', drop);
                figure.addEventListener('pointercancel', drop);
                // On the page the wheel scrolls it; over the whole page it zooms at the pointer.
                figure.addEventListener('wheel', function (e) {
                  if (!figure.classList.contains('full')) return;
                  e.preventDefault();
                  e.stopPropagation();
                  var box = figure.getBoundingClientRect();
                  zoomAt(view.s * Math.pow(1.0015, -e.deltaY),
                         e.clientX - box.left - figure.clientLeft - canvas.offsetLeft,
                         e.clientY - box.top - figure.clientTop - canvas.offsetTop);
                }, { passive: false });

                var scrolled = null;
                diagrams[index] = {
                  full: full,
                  zoom: zoom,
                  reset: reset,
                  // The drawing as drawn, without the bar or the zoom, for the app to
                  // take a picture of: where it is in CSS pixels from the top of the
                  // page, and whether it is all in the window. It is scrolled into
                  // the window first, since a picture of a part of the page out of
                  // the window has the browser lay the page out again to take it.
                  pose: function () {
                    figure.classList.add('mikudo-capturing');
                    canvas.style.transform = 'none';
                    scrolled = { x: window.scrollX, y: window.scrollY };
                    if (!figure.classList.contains('full')) figure.scrollIntoView({ block: 'nearest', inline: 'nearest' });
                    var r = svg.getBoundingClientRect();
                    var x = r.left, y = r.top, w = r.width, h = r.height;
                    var vb = svg.viewBox && svg.viewBox.baseVal;
                    if (vb && vb.width > 0 && vb.height > 0) {
                      // The drawing keeps its proportions inside the box it is given.
                      var k = Math.min(w / vb.width, h / vb.height);
                      x += (w - vb.width * k) / 2;
                      y += (h - vb.height * k) / 2;
                      w = vb.width * k;
                      h = vb.height * k;
                    }
                    var outer = figure.getBoundingClientRect();
                    var pad = 12;
                    var left = Math.max(outer.left, x - pad), top = Math.max(outer.top, y - pad);
                    var right = Math.min(outer.right, x + w + pad), bottom = Math.min(outer.bottom, y + h + pad);
                    var page = document.documentElement;
                    return {
                      x: left + window.scrollX, y: top + window.scrollY, width: right - left, height: bottom - top,
                      inView: left >= 0 && top >= 0 && right <= page.clientWidth && bottom <= page.clientHeight
                    };
                  },
                  unpose: function () {
                    figure.classList.remove('mikudo-capturing');
                    apply();
                    if (scrolled) window.scrollTo(scrolled.x, scrolled.y);
                    scrolled = null;
                  }
                };
              }
              // Over the whole page, Esc closes the diagram, and + - 0 zoom it.
              document.addEventListener('keydown', function (e) {
                var open = document.querySelector('.mikudo-diagram.full');
                var shown = open && diagrams[open.getAttribute('data-diagram')];
                if (!shown || e.ctrlKey || e.altKey || e.metaKey) return;
                if (e.key === 'Escape') shown.full(false);
                else if (e.key === '+' || e.key === '=') shown.zoom(1.25);
                else if (e.key === '-' || e.key === '_') shown.zoom(1 / 1.25);
                else if (e.key === '0') shown.reset();
                else return;
                e.preventDefault();
              });
              function draw() {
                mermaid.initialize(config);
                blocks.forEach(function (block, i) {
                  var source = block.textContent;
                  var figure = place(block);
                  var id = 'mikudo-mermaid-' + i;
                  mermaid.render(id, source).then(function (result) {
                    figure.innerHTML = result.svg;
                    controls(figure, i, source);
                  }).catch(function (error) {
                    var stray = document.getElementById('d' + id);
                    if (stray) stray.remove();
                    fail(figure, 'This diagram could not be drawn', firstLines(error && error.message ? error.message : error), source);
                  });
                });
              }
              if (window.mermaid) { draw(); return; }
              var script = document.createElement('script');
              script.src = 'https://
            """ + Host + """
            /mermaid.min.js';
              script.onload = draw;
              script.onerror = function () {
                blocks.forEach(function (block) {
                  var source = block.textContent;
                  fail(place(block), 'Diagrams could not be loaded', '', source);
                });
              };
              document.head.appendChild(script);
            })();
            """;
    }
}
