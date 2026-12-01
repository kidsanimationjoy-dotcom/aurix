using System.Text.RegularExpressions;

namespace Aurix.Desktop.Services;

public enum DesktopTaskStepKind
{
    LaunchApplication,
    OpenWebsite,
    SearchWeb,
    CloseApplication,
    InspectWindows,
    InspectControls,
    ClickButton,
    TypeText,
    CreateTextFile
}

public sealed record DesktopTaskStep(
    DesktopTaskStepKind Kind,
    string Description,
    string? Executable = null,
    string? TargetApp = null,
    string? TargetName = null,
    string? InputText = null);

public sealed record DesktopTaskPlan(
    bool IsValid,
    string Summary,
    IReadOnlyList<DesktopTaskStep> Steps,
    string? Error = null);

public static class DesktopTaskPlanner
{
    private static readonly Dictionary<string, (string DisplayName, string Executable, string[] ProcessNames)> Applications =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["notepad"] = ("Notepad", "notepad.exe", new[] { "notepad" }),
            ["calculator"] = ("Calculator", "calc.exe", new[] { "CalculatorApp", "calc" }),
            ["calc"] = ("Calculator", "calc.exe", new[] { "CalculatorApp", "calc" }),
            ["paint"] = ("Paint", "mspaint.exe", new[] { "mspaint" }),
            ["mspaint"] = ("Paint", "mspaint.exe", new[] { "mspaint" }),
            ["file explorer"] = ("File Explorer", "explorer.exe", new[] { "explorer" }),
            ["explorer"] = ("File Explorer", "explorer.exe", new[] { "explorer" }),
            ["edge"] = ("Microsoft Edge", "msedge.exe", new[] { "msedge" }),
            ["microsoft edge"] = ("Microsoft Edge", "msedge.exe", new[] { "msedge" }),
            ["chrome"] = ("Google Chrome", "chrome.exe", new[] { "chrome" }),
            ["google chrome"] = ("Google Chrome", "chrome.exe", new[] { "chrome" }),
            ["terminal"] = ("Windows Terminal", "wt.exe", new[] { "WindowsTerminal", "wt" }),
            ["windows terminal"] = ("Windows Terminal", "wt.exe", new[] { "WindowsTerminal", "wt" }),
            ["discord"] = ("Discord", "Discord.exe", new[] { "Discord" }),
            ["spotify"] = ("Spotify", "Spotify.exe", new[] { "Spotify" })
        };

    public static DesktopTaskPlan CreatePlan(string? userText)
    {
        var command = (userText ?? string.Empty).Trim();
        if (command.Length == 0)
            return Invalid("Type or say a task first.");

        if (command.Length > 6_000)
            return Invalid("AURIX limits a task instruction to 6,000 characters.");

        var normalized = Regex.Replace(command, @"\s+", " ").Trim();

        var searchMatch = Regex.Match(normalized,
            """^(?:please\s+)?search (?:the )?web for "(?<query>[^"]{1,400})" in (?<browser>Google Chrome|Chrome|Microsoft Edge|Edge)$""",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (searchMatch.Success)
        {
            var query = searchMatch.Groups["query"].Value.Trim();
            var browserName = searchMatch.Groups["browser"].Value;
            if (!TryGetApplication(browserName, out var searchBrowser) ||
                !BrowserLaunchPolicy.IsSupportedBrowser(searchBrowser.DisplayName))
                return Invalid("Choose Chrome or Edge for web searches.");

            if (!BrowserLaunchPolicy.TryBuildSearchUrl(query, out _, out var searchError))
                return Invalid(searchError);

            return Valid(
                $"AURIX will search Google for the exact phrase \\"{query}\\" in {searchBrowser.DisplayName}. It will open the results page only; it will not click results, submit forms or enter website data.",
                new DesktopTaskStep(DesktopTaskStepKind.SearchWeb,
                    $"Search the web for \\"{query}\\" in {searchBrowser.DisplayName}",
                    TargetApp: searchBrowser.DisplayName,
                    InputText: query));
        }

        var websiteMatch = Regex.Match(normalized,
            """^(?:please\s+)?(?:open|visit|navigate to|go to) (?<url>https?://\S+) in (?<browser>Google Chrome|Chrome|Microsoft Edge|Edge)$""",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (websiteMatch.Success)
        {
            var browserName = websiteMatch.Groups["browser"].Value;
            if (!TryGetApplication(browserName, out var browser) ||
                !BrowserLaunchPolicy.IsSupportedBrowser(browser.DisplayName))
                return Invalid("Choose Chrome or Edge to open a website.");

            if (!BrowserLaunchPolicy.TryValidateUrl(websiteMatch.Groups["url"].Value, out var uri, out var urlError))
                return Invalid(urlError);

            return Valid(
                $"AURIX will open {uri.AbsoluteUri} in {browser.DisplayName}. It will navigate to the page only; it will not click controls or submit forms.",
                new DesktopTaskStep(DesktopTaskStepKind.OpenWebsite,
                    $"Open {uri.AbsoluteUri} in {browser.DisplayName}",
                    TargetApp: browser.DisplayName,
                    TargetName: uri.AbsoluteUri));
        }

        var fileMatch = Regex.Match(command,
            @"^\s*(?:please\s+)?create\s+(?:a\s+)?text file named\s+""(?<filename>[^""]+)""\s+(?:on|in)\s+(?<folder>Desktop|Documents)\s+with content\s+""(?<content>[\s\S]{0,4000})""\s*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (fileMatch.Success)
        {
            var fileName = fileMatch.Groups["filename"].Value;
            var folder = fileMatch.Groups["folder"].Value;
            var content = fileMatch.Groups["content"].Value;
            if (!DesktopFileService.IsAllowedFileName(fileName))
                return Invalid("Choose a simple .txt filename such as notes.txt. Folder paths and special device names are not allowed.");
            return Valid(
                $"AURIX will create a new {fileName} in your {folder} folder after showing you the exact contents for approval. Existing files will never be overwritten.",
                new DesktopTaskStep(DesktopTaskStepKind.CreateTextFile, $"Create {fileName} in {folder}",
                    TargetApp: folder, TargetName: fileName, InputText: content));
        }

        if (Regex.IsMatch(normalized,
            @"^(show|list|inspect)( me)? (the )?(open )?(windows|apps|applications)$",
            RegexOptions.IgnoreCase)
            || Regex.IsMatch(normalized, @"^what (apps|windows|applications) are open\??$",
                RegexOptions.IgnoreCase))
        {
            return Valid(
                "Read-only inspection: list the titles of visible open windows on this PC.",
                new DesktopTaskStep(DesktopTaskStepKind.InspectWindows, "Inspect visible open windows"));
        }

        var closeMatch = Regex.Match(normalized, @"^close (?:the )?(?<app>.+)$", RegexOptions.IgnoreCase);
        if (closeMatch.Success)
        {
            if (!TryGetApplication(closeMatch.Groups["app"].Value, out var closeApp))
                return Invalid("Choose a supported app to close, such as Notepad, Paint or Calculator.");
            if (closeApp.DisplayName is not ("Notepad" or "Paint" or "Calculator"))
                return Invalid("For safety, AURIX can only close Notepad, Paint or Calculator in this preview.");
            return Valid(
                $"AURIX will request a normal close of {closeApp.DisplayName}. It will ask for approval first; the app may show its own save prompt.",
                new DesktopTaskStep(DesktopTaskStepKind.CloseApplication, $"Close {closeApp.DisplayName}", TargetApp: closeApp.DisplayName));
        }
        var inspectMatch = Regex.Match(normalized, @"^inspect controls in (?<app>.+)$", RegexOptions.IgnoreCase);
        if (inspectMatch.Success)
        {
            if (!TryGetApplication(inspectMatch.Groups["app"].Value, out var inspectApp))
                return Invalid("Choose an app AURIX supports, such as Notepad, Edge, Chrome, Paint, Calculator, Discord or Spotify.");

            return Valid(
                $"Read-only inspection: list accessible control names in {inspectApp.DisplayName}. Field values and password controls are not read.",
                new DesktopTaskStep(DesktopTaskStepKind.InspectControls, $"Inspect controls in {inspectApp.DisplayName}", TargetApp: inspectApp.DisplayName));
        }

        var clickMatch = Regex.Match(
            normalized,
            @"^click button ""(?<button>[^""]+)"" in (?<app>.+)$",
            RegexOptions.IgnoreCase);
        if (clickMatch.Success)
        {
            var buttonName = clickMatch.Groups["button"].Value.Trim();
            if (buttonName.Length == 0)
                return Invalid("Name the button you want AURIX to click.");

            if (!TryGetApplication(clickMatch.Groups["app"].Value, out var clickApp))
                return Invalid("Choose a supported target app, such as Notepad, Edge, Chrome, Paint, Calculator, Discord or Spotify.");

            return Valid(
                $"AURIX will locate the exact visible button “{buttonName}” in {clickApp.DisplayName}. It will ask for your approval before clicking.",
                new DesktopTaskStep(
                    DesktopTaskStepKind.ClickButton,
                    $"Click button “{buttonName}” in {clickApp.DisplayName}",
                    TargetApp: clickApp.DisplayName,
                    TargetName: buttonName));
        }

        var typeMatch = Regex.Match(
            normalized,
            @"^type ""(?<text>[^""]*)"" into ""(?<control>[^""]+)"" in (?<app>.+)$",
            RegexOptions.IgnoreCase);
        if (typeMatch.Success)
        {
            var inputText = typeMatch.Groups["text"].Value;
            var controlName = typeMatch.Groups["control"].Value.Trim();
            if (controlName.Length == 0 || inputText.Length == 0)
                return Invalid("Include both the text and the exact field name.");

            if (!TryGetApplication(typeMatch.Groups["app"].Value, out var typeApp))
                return Invalid("Choose a supported target app, such as Notepad, Edge, Chrome, Paint, Calculator, Discord or Spotify.");

            return Valid(
                $"AURIX will locate the editable field “{controlName}” in {typeApp.DisplayName}, show you the text and ask for approval before replacing the field value.",
                new DesktopTaskStep(
                    DesktopTaskStepKind.TypeText,
                    $"Type text into “{controlName}” in {typeApp.DisplayName}",
                    TargetApp: typeApp.DisplayName,
                    TargetName: controlName,
                    InputText: inputText));
        }

        var launchText = Regex.Replace(
            normalized,
            @"^(please\s+)?(open|launch|start)\s+",
            string.Empty,
            RegexOptions.IgnoreCase);

        if (string.Equals(launchText, normalized, StringComparison.OrdinalIgnoreCase))
            return Invalid("Try “Open Calculator and Notepad”, “Open https://example.com in Chrome”, “Search the web for \"AURIX desktop assistant\" in Edge”, “Show open windows”, or “Inspect controls in Notepad”.");

        var parts = Regex.Split(launchText, @"\s*(?:,|;|\band then\b|\bthen\b|\band\b)\s*",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        var steps = new List<DesktopTaskStep>();
        foreach (var rawPart in parts)
        {
            var appName = rawPart.Trim().Trim('.', '!', '?');
            appName = Regex.Replace(appName, @"^(the|a|an)\s+", string.Empty, RegexOptions.IgnoreCase);

            if (!TryGetApplication(appName, out var app))
                return Invalid($"I don't have an approved launcher for “{appName}”. Available apps: Notepad, Calculator, Paint, File Explorer, Edge, Chrome, Windows Terminal, Discord and Spotify.");

            steps.Add(new DesktopTaskStep(
                DesktopTaskStepKind.LaunchApplication,
                $"Open {app.DisplayName}",
                app.Executable));
        }

        return steps.Count == 0
            ? Invalid("I couldn't find an application to open.")
            : Valid(
                "AURIX will run these local steps:\n" +
                string.Join("\n", steps.Select((step, index) => $"{index + 1}. {step.Description}")) +
                "\n\nOnly the listed applications will be launched. No shell command or model-generated script will run.",
                steps.ToArray());
    }

    public static bool TryGetApplication(
        string name,
        out (string DisplayName, string Executable, string[] ProcessNames) app)
    {
        var normalized = Regex.Replace(name.Trim(), @"^(the|a|an)\s+", string.Empty, RegexOptions.IgnoreCase);
        return Applications.TryGetValue(normalized, out app);
    }

    private static DesktopTaskPlan Valid(string summary, params DesktopTaskStep[] steps)
        => new(true, summary, steps);

    private static DesktopTaskPlan Invalid(string message)
        => new(false, "No task plan created.", Array.Empty<DesktopTaskStep>(), message);
}
