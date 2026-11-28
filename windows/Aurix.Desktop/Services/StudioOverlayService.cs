using System.IO;
using System.Net;
using System.Text;

namespace Aurix.Desktop.Services;

public static class StudioOverlayService
{
    public static string RenderLowerThird(string title, string subtitle, string theme)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Length > 80)
            throw new ArgumentException("Enter a title of 1–80 characters.", nameof(title));
        if (subtitle.Length > 160)
            throw new ArgumentException("The subtitle must be 160 characters or fewer.", nameof(subtitle));

        var palette = theme switch
        {
            "Gold" => (Accent: "#F4C66A", Base: "#191B24", Text: "#FFF8E8"),
            "Graphite" => (Accent: "#B8C6D8", Base: "#151A22", Text: "#F5F7FA"),
            _ => (Accent: "#6CCBFF", Base: "#0D2740", Text: "#F1F8FF")
        };

        var safeTitle = WebUtility.HtmlEncode(title.Trim());
        var safeSubtitle = WebUtility.HtmlEncode(subtitle.Trim());
        return $$\"\"\"
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <style>
    html,body{margin:0;width:100%;height:100%;overflow:hidden;background:transparent;font-family:Segoe UI,Arial,sans-serif}
    .lower-third{position:absolute;left:5.5%;bottom:9%;display:flex;align-items:stretch;gap:0;max-width:84%;
      color:{{palette.Text}};background:rgba(9,18,31,.90);border:1px solid rgba(255,255,255,.13);
      border-radius:12px;box-shadow:0 12px 35px rgba(0,0,0,.25);padding:0 34px 0 0;overflow:hidden}
    .accent{width:9px;background:{{palette.Accent}};margin-right:25px}
    .copy{padding:18px 0 18px 0}
    .title{font-size:38px;font-weight:750;line-height:1.1;letter-spacing:.2px}
    .subtitle{font-size:22px;line-height:1.25;margin-top:7px;color:{{palette.Accent}}}
  </style>
</head>
<body>
  <section class="lower-third" aria-label="AURIX generated lower-third overlay">
    <div class="accent"></div>
    <div class="copy"><div class="title">{{safeTitle}}</div>
    {{(safeSubtitle.Length == 0 ? string.Empty : "<div class=\"subtitle\">" + safeSubtitle + "</div>")}}
    </div>
  </section>
</body>
</html>
\"\"\";
    }

    public static string WriteLowerThird(string title, string subtitle, string theme)
    {
        var html = RenderLowerThird(title, subtitle, theme);
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AURIX", "Studio", "Overlays");
        Directory.CreateDirectory(directory);
        var filePath = Path.Combine(directory, $"lower-third-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.html");
        using var stream = new FileStream(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(html);
        writer.Flush();
        return filePath;
    }
}