using System.Text.Json;
using System.Text.RegularExpressions;

namespace Aurix.Desktop.Services;

public sealed record AiDesktopInterpretation(bool IsPlan, string Message, DesktopTaskPlan? Plan);

/// <summary>
/// Strictly validates the JSON proposal returned by local Codex. Only the
/// native desktop planner's allowlisted actions and application names survive.
/// </summary>
public static class AiDesktopCommandParser
{
    private const int MaxSteps = 5;
    private static readonly Regex ExternalImpactButton = new(
        @"\b(send|submit|publish|post|share|pay|purchase|buy|transfer|checkout|order|subscribe|confirm)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static AiDesktopInterpretation Parse(string response, string userPrompt)
    {
        if (string.IsNullOrWhiteSpace(userPrompt) || userPrompt.Length > 4_000)
            throw new InvalidOperationException("The original user instruction is empty or oversized. No desktop action was taken.");

        if (string.IsNullOrWhiteSpace(response) || response.Length > 20_000)
            throw new InvalidOperationException("Codex returned an empty or oversized desktop proposal.");

        var normalizedResponse = response.Trim();
        if (normalizedResponse.StartsWith("```", StringComparison.Ordinal))
        {
            var firstLineEnd = normalizedResponse.IndexOf('\n');
            var closingFence = normalizedResponse.LastIndexOf("```", StringComparison.Ordinal);
            var language = firstLineEnd > 0 ? normalizedResponse[3..firstLineEnd].Trim() : string.Empty;
            if (firstLineEnd <= 0 || closingFence <= firstLineEnd ||
                (language.Length > 0 && !language.Equals("json", StringComparison.OrdinalIgnoreCase)) ||
                !string.IsNullOrWhiteSpace(normalizedResponse[(closingFence + 3)..]))
                throw new InvalidOperationException("The AI response contains an invalid JSON code fence. No desktop action was taken.");
            normalizedResponse = normalizedResponse[(firstLineEnd + 1)..closingFence].Trim();
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(normalizedResponse, new JsonDocumentOptions { MaxDepth = 12 });
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Codex did not return the required plain JSON proposal. No desktop action was taken.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var typeElement) ||
                typeElement.ValueKind != JsonValueKind.String)
                throw new InvalidOperationException("The Codex proposal has an invalid format. No desktop action was taken.");

            var type = typeElement.GetString();
            if (type == "answer")
            {
                RequireOnlyProperties(root, "type", "message");
                var message = RequiredString(root, "message", 1, 5_000).Trim();
                return new AiDesktopInterpretation(false, message, null);
            }

            if (type != "desktop_plan")
                throw new InvalidOperationException("Codex proposed an unsupported response type. No desktop action was taken.");

            RequireOnlyProperties(root, "type", "summary", "steps");
            var summary = RequiredString(root, "summary", 1, 500).Trim();
            if (summary.Length == 0)
                throw new InvalidOperationException("The desktop proposal summary cannot be blank.");
            if (!root.TryGetProperty("steps", out var stepsElement) ||
                stepsElement.ValueKind != JsonValueKind.Array ||
                stepsElement.GetArrayLength() is < 1 or > MaxSteps)
                throw new InvalidOperationException("A desktop proposal must contain between one and five supported steps.");

            var steps = new List<DesktopTaskStep>();
            foreach (var stepElement in stepsElement.EnumerateArray())
                steps.Add(ParseStep(stepElement, userPrompt));

            var planSummary = "AI proposal — " + summary + Environment.NewLine +
                string.Join(Environment.NewLine, steps.Select((step, index) => $"{index + 1}. {step.Description}")) +
                Environment.NewLine + Environment.NewLine +
                "Only these validated AURIX actions are eligible to run. Review and approve the complete plan first.";
            return new AiDesktopInterpretation(true, string.Empty, new DesktopTaskPlan(true, planSummary, steps));
        }
    }



    private static string[] GetApplicationAliases(string displayName)
        => displayName switch
        {
            "Notepad" => new[] { "Notepad" },
            "Calculator" => new[] { "Calculator", "Calc" },
            "Paint" => new[] { "Paint" },
            "File Explorer" => new[] { "File Explorer", "Explorer" },
            "Microsoft Edge" => new[] { "Microsoft Edge", "Edge" },
            "Google Chrome" => new[] { "Google Chrome", "Chrome" },
            "Windows Terminal" => new[] { "Windows Terminal", "Terminal" },
            "Discord" => new[] { "Discord" },
            "Spotify" => new[] { "Spotify" },
            _ => Array.Empty<string>()
        };

    private static bool HasNegationBeforeAction(string userPrompt, int actionIndex)
    {
        var clauseStart = userPrompt.LastIndexOfAny(new[] { '.', '!', '?', ';', '\r', '\n' },
            Math.Max(0, actionIndex - 1));
        var prefix = userPrompt[(clauseStart + 1)..actionIndex];
        return Regex.IsMatch(prefix,
            @"\b(?:don't|do not|never|avoid|shouldn't|should not|can't|cannot|must not|not)\b[\s\S]{0,40}$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static bool ExplicitlyRequestedAppClose(string displayName, string userPrompt)
    {
        if (displayName is not ("Notepad" or "Paint" or "Calculator"))
            return false;

        foreach (var alias in GetApplicationAliases(displayName))
        {
            var pattern = @"\bclose\b[^.!?;\r\n]{0,40}(?<![\p{L}\p{N}_])" +
                Regex.Escape(alias) + @"(?![\p{L}\p{N}_])";
            foreach (Match match in Regex.Matches(userPrompt, pattern,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                if (!HasNegationBeforeAction(userPrompt, match.Index))
                    return true;
            }
        }
        return false;
    }
    private static bool ExplicitlyRequestedAppLaunch(string displayName, string userPrompt)
    {
        foreach (var alias in GetApplicationAliases(displayName))
        {
            var escapedAlias = Regex.Escape(alias);
            var pattern = @"\b(?:open|launch|start)\b(?<between>[^.!?;\r\n]{0,72})(?<![\p{L}\p{N}_])" +
                escapedAlias + @"(?![\p{L}\p{N}_])";

            foreach (Match match in Regex.Matches(userPrompt, pattern,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                if (HasNegationBeforeAction(userPrompt, match.Index))
                    continue;
                if (Regex.IsMatch(match.Groups["between"].Value,
                    @"\b(?:don't|do not|never|avoid|shouldn't|should not|can't|cannot|must not|not)\b",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    continue;
                return true;
            }
        }

        return false;
    }

    private static bool ExplicitlyRequestedWebsite(string address, string browser, string userPrompt)
    {
        if (!BrowserLaunchPolicy.TryValidateUrl(address, out _, out _) ||
            address.IndexOf('"', StringComparison.Ordinal) >= 0)
            return false;

        var urlIndex = userPrompt.IndexOf(address, StringComparison.OrdinalIgnoreCase);
        if (urlIndex < 0)
            return false;

        var beforeUrl = userPrompt[..urlIndex];
        var actionMatches = Regex.Matches(beforeUrl,
            @"\\b(?:open|visit|navigate to|go to)\\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (actionMatches.Count == 0)
            return false;

        var action = actionMatches[^1];
        if (beforeUrl.Length - action.Index - action.Length > 80 ||
            HasNegationBeforeAction(userPrompt, action.Index))
            return false;

        var browserPattern = browser == "Google Chrome"
            ? @"(?:Google Chrome|Chrome)"
            : browser == "Microsoft Edge"
                ? @"(?:Microsoft Edge|Edge)"
                : string.Empty;
        if (browserPattern.Length == 0)
            return false;

        var afterUrl = userPrompt[(urlIndex + address.Length)..];
        return Regex.IsMatch(afterUrl,
            @"^\\s+in\\s+" + browserPattern + @"(?=$|[\\s.!?;])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static bool ExplicitlyRequestedSearch(string query, string browser, string userPrompt)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length > BrowserLaunchPolicy.MaxSearchQueryLength ||
            query.Contains('"') || !BrowserLaunchPolicy.IsSupportedBrowser(browser))
            return false;

        var quotedQuery = "\\\"" + query + "\\\"";
        var queryIndex = userPrompt.IndexOf(quotedQuery, StringComparison.OrdinalIgnoreCase);
        if (queryIndex < 0)
            return false;

        var beforeQuery = userPrompt[..queryIndex];
        var action = Regex.Match(beforeQuery,
            @"\\bsearch\\s+(?:the\\s+)?web\\s+for\\s*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!action.Success)
            return false;

        var actionIndex = beforeQuery.LastIndexOf("search", StringComparison.OrdinalIgnoreCase);
        if (actionIndex < 0 || HasNegationBeforeAction(userPrompt, actionIndex))
            return false;

        var browserPattern = browser == "Google Chrome"
            ? @"(?:Google Chrome|Chrome)"
            : @"(?:Microsoft Edge|Edge)";
        var afterQuery = userPrompt[(queryIndex + quotedQuery.Length)..];
        return Regex.IsMatch(afterQuery,
            @"^\\s+in\\s+" + browserPattern + @"(?=$|[\\s.!?;])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static bool ExplicitlyRequestedWindowInspection(string userPrompt)
    {
        var asked =
            Regex.IsMatch(userPrompt,
                @"\b(?:show|list|inspect)\b[^.!?;\r\n]{0,40}\b(?:open\s+)?(?:windows|apps|applications)\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
            Regex.IsMatch(userPrompt,
                @"\bwhat\s+(?:apps|windows|applications)\s+are\s+(?:currently\s+)?open\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        if (!asked)
            return false;

        var action = Regex.Match(userPrompt, @"\b(?:show|list|inspect|what)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return action.Success && !HasNegationBeforeAction(userPrompt, action.Index);
    }

    private static bool ExplicitlyRequestedControlInspection(string displayName, string userPrompt)
    {
        foreach (var alias in GetApplicationAliases(displayName))
        {
            var escapedAlias = Regex.Escape(alias);
            var pattern = @"\b(?:inspect|show|list)\b[^.!?;\r\n]{0,48}\b(?:accessible\s+)?(?:controls|buttons|fields)\b" +
                @"[^.!?;\r\n]{0,56}(?<![\p{L}\p{N}_])" + escapedAlias + @"(?![\p{L}\p{N}_])";

            foreach (Match match in Regex.Matches(userPrompt, pattern,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                var action = Regex.Match(match.Value, @"\b(?:inspect|show|list)\b",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (!action.Success || HasNegationBeforeAction(userPrompt, match.Index + action.Index))
                    continue;
                return true;
            }
        }

        return false;
    }

    private static bool ExplicitlyRequestedButton(string button, string displayName, string userPrompt)
    {
        if (displayName is not ("Notepad" or "Paint" or "Calculator"))
            return false;

        // Require an action verb followed by the exact button label and app.
        // Browser, messaging, terminal and file-management actions remain blocked.
        if (Regex.IsMatch(userPrompt,
            @"\b(?:don't|do not|never|avoid|shouldn't|should not|can't|cannot|must not)\b[\s\S]{0,40}\b(?:click|press|select|activate)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            return false;

        var escapedButton = Regex.Escape(button.Trim());
        foreach (var alias in GetApplicationAliases(displayName))
        {
            var escapedAlias = Regex.Escape(alias);
            var pattern = @"\b(?:click|press|select|activate)\b[\s\S]{0,48}(?<![\p{L}\p{N}_])" +
                escapedButton +
                @"(?:[""']?\s*button)?\s+(?:in|on|within|inside)\s+(?:the\s+)?" +
                escapedAlias + @"\b";
            if (Regex.IsMatch(userPrompt, pattern,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                return true;
        }

        return false;
    }


    private static bool ContainsExactTargetLabel(string label, string userPrompt, string allowedContinuation)
    {
        var escapedLabel = Regex.Escape(label.Trim());
        var pattern = @"(?<![\p{L}\p{N}_])" + escapedLabel +
            @"(?=(?:[""']?\s*(?:" + allowedContinuation + @")\b|[""']?\s*(?:[.,!?;:]|$)))";
        return Regex.IsMatch(userPrompt, pattern,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static bool ContainsExactTextValue(string text, string userPrompt)
    {
        // The full supplied value must end at a phrase boundary. This rejects
        // model-truncated values such as "Hello" when the user said "Hello World".
        var escapedText = Regex.Escape(text);
        var pattern = @"(?<![\p{L}\p{N}_])" + escapedText +
            @"(?=(?:[""']?\s*(?:into|in|to|inside|within|for|as)\b|[""']?\s*(?:[.,!?;:]|$)))";
        return Regex.IsMatch(userPrompt, pattern, RegexOptions.CultureInvariant);
    }

    private static bool ExplicitlyRequestedTextEntry(string control, string text, string userPrompt)
    {
        if (!userPrompt.Contains("Notepad", StringComparison.OrdinalIgnoreCase) ||
            !ContainsExactTextValue(text, userPrompt))
            return false;

        if (Regex.IsMatch(userPrompt,
            @"\b(?:don't|do not|never|avoid|shouldn't|should not|can't|cannot|must not)\b[\s\S]{0,40}\b(?:type|enter|write|paste|fill|put|insert|replace)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            return false;

        // Require one explicit instruction in which the requested value is
        // the thing being entered into the named Notepad field.
        var valueStart = userPrompt.IndexOf(text, StringComparison.Ordinal);
        if (valueStart < 0)
            return false;

        var beforeValue = userPrompt[..valueStart];
        if (!Regex.IsMatch(beforeValue,
            @"\b(?:type|enter|write|paste|fill|put|insert|replace)\b[\s\S]{0,80}$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            return false;

        var afterValue = userPrompt[(valueStart + text.Length)..];
        if (!Regex.IsMatch(afterValue,
            @"^\s*[""']?\s*(?:into|in|to|inside|within)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            return false;

        var escapedControl = Regex.Escape(control.Trim());
        var controlPattern = @"(?<![\p{L}\p{N}_])" + escapedControl +
            @"(?=(?:[""']?\s*(?:field|control|box|in|on|within|at)\b|[""']?\s*(?:[.,!?;:]|$)))";
        var controlMatch = Regex.Match(afterValue, controlPattern,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!controlMatch.Success || controlMatch.Index > 48)
            return false;

        var afterControl = afterValue[(controlMatch.Index + controlMatch.Length)..];
        return Regex.IsMatch(afterControl,
            @"^\s*[""']?\s*in\b[\s\S]{0,30}\bNotepad\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static bool ExplicitlyRequestedTextFile(string folder, string fileName, string content, string userPrompt)
    {
        var pattern = @"\bcreate\s+(?:a\s+)?text file named\s+""(?<filename>[^""]+)""\s+(?:on|in)\s+(?<folder>Desktop|Documents)\s+with content\s+""(?<content>[\s\S]{0,4000})""";
        foreach (Match match in Regex.Matches(userPrompt, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            if (HasNegationBeforeAction(userPrompt, match.Index))
                continue;
            if (!match.Groups["filename"].Value.Equals(fileName, StringComparison.OrdinalIgnoreCase) ||
                !match.Groups["folder"].Value.Equals(folder, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(match.Groups["content"].Value, content, StringComparison.Ordinal))
                continue;
            return true;
        }
        return false;
    }

    private static DesktopTaskStep ParseStep(JsonElement item, string userPrompt)
    {
        if (item.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("A proposed desktop step is not an object.");

        var kind = RequiredString(item, "kind", 1, 40);
        switch (kind)
        {
            case "close_application":
            {
                RequireOnlyProperties(item, "kind", "app");
                var app = ResolveApp(RequiredString(item, "app", 1, 80));
                if (!ExplicitlyRequestedAppClose(app.DisplayName, userPrompt))
                    throw new InvalidOperationException("AURIX refuses to close an app unless the user explicitly named that app in a close request.");
                return new DesktopTaskStep(
                    DesktopTaskStepKind.CloseApplication,
                    "Close " + app.DisplayName,
                    TargetApp: app.DisplayName);
            }
            case "launch_application":
            {
                RequireOnlyProperties(item, "kind", "app");
                var app = ResolveApp(RequiredString(item, "app", 1, 80));
                if (!ExplicitlyRequestedAppLaunch(app.DisplayName, userPrompt))
                    throw new InvalidOperationException("AURIX refuses to launch an app unless the user explicitly asked to open that app in the latest instruction.");
                return new DesktopTaskStep(
                    DesktopTaskStepKind.LaunchApplication,
                    "Open " + app.DisplayName,
                    app.Executable);
            }
            case "open_website":
            {
                RequireOnlyProperties(item, "kind", "browser", "url");
                var browser = ResolveBrowser(RequiredString(item, "browser", 1, 80));
                var address = RequiredString(item, "url", 1, BrowserLaunchPolicy.MaxUrlLength);
                if (!BrowserLaunchPolicy.TryValidateUrl(address, out var uri, out var urlError))
                    throw new InvalidOperationException("AURIX refused the proposed address: " + urlError);
                if (!ExplicitlyRequestedWebsite(address, browser.DisplayName, userPrompt))
                    throw new InvalidOperationException("AURIX will open a website only when the exact address and browser were named in the latest user request.");
                return new DesktopTaskStep(DesktopTaskStepKind.OpenWebsite,
                    "Open " + uri.AbsoluteUri + " in " + browser.DisplayName,
                    TargetApp: browser.DisplayName,
                    TargetName: uri.AbsoluteUri);
            }
            case "search_web":
            {
                RequireOnlyProperties(item, "kind", "browser", "query");
                var browser = ResolveBrowser(RequiredString(item, "browser", 1, 80));
                var query = RequiredString(item, "query", 1, BrowserLaunchPolicy.MaxSearchQueryLength).Trim();
                if (!BrowserLaunchPolicy.TryBuildSearchUrl(query, out _, out var searchError))
                    throw new InvalidOperationException("AURIX refused the search request: " + searchError);
                if (!ExplicitlyRequestedSearch(query, browser.DisplayName, userPrompt))
                    throw new InvalidOperationException("AURIX will search only for the exact phrase quoted in the latest user request and the browser named there.");
                return new DesktopTaskStep(DesktopTaskStepKind.SearchWeb,
                    "Search the web for \\"" + query + "\\" in " + browser.DisplayName,
                    TargetApp: browser.DisplayName,
                    InputText: query);
            }
            case "inspect_windows":
                RequireOnlyProperties(item, "kind");
                if (!ExplicitlyRequestedWindowInspection(userPrompt))
                    throw new InvalidOperationException("AURIX refuses to inspect open windows unless the user explicitly requested that inspection.");
                return new DesktopTaskStep(
                    DesktopTaskStepKind.InspectWindows,
                    "Inspect visible open windows");
            case "inspect_controls":
            {
                RequireOnlyProperties(item, "kind", "app");
                var app = ResolveApp(RequiredString(item, "app", 1, 80));
                if (!ExplicitlyRequestedControlInspection(app.DisplayName, userPrompt))
                    throw new InvalidOperationException("AURIX refuses to inspect controls unless the user explicitly requested controls in that app.");
                return new DesktopTaskStep(
                    DesktopTaskStepKind.InspectControls,
                    "Inspect controls in " + app.DisplayName,
                    TargetApp: app.DisplayName);
            }
            case "click_button":
            {
                RequireOnlyProperties(item, "kind", "app", "button");
                var app = ResolveUiApp(RequiredString(item, "app", 1, 80), "click buttons");
                var button = RequiredString(item, "button", 1, 100).Trim();
                if (button.Length == 0)
                    throw new InvalidOperationException("The proposed button name cannot be blank.");
                if (ExternalImpactButton.IsMatch(button))
                    throw new InvalidOperationException("AURIX refuses AI-proposed buttons that could send, publish, share, pay, purchase, transfer, order, subscribe or confirm an external action.");
                if (!ExplicitlyRequestedButton(button, app.DisplayName, userPrompt))
                    throw new InvalidOperationException("AURIX refuses to click a button unless the user explicitly named that button in the latest instruction.");
                return new DesktopTaskStep(
                    DesktopTaskStepKind.ClickButton,
                    "Click button “" + button + "” in " + app.DisplayName,
                    TargetApp: app.DisplayName,
                    TargetName: button);
            }
            case "create_text_file":
            {
                RequireOnlyProperties(item, "kind", "folder", "filename", "content");
                var folder = RequiredString(item, "folder", 1, 20);
                var fileName = RequiredString(item, "filename", 1, 84);
                var content = RequiredString(item, "content", 0, 4_000);
                if (!DesktopFileService.IsSupportedFolder(folder) || !DesktopFileService.IsAllowedFileName(fileName))
                    throw new InvalidOperationException("AURIX can create only simple .txt filenames in Desktop or Documents.");
                if (!ExplicitlyRequestedTextFile(folder, fileName, content, userPrompt))
                    throw new InvalidOperationException("AURIX refuses to create a file unless the user explicitly supplied the exact filename, folder and full contents in the latest instruction.");
                return new DesktopTaskStep(DesktopTaskStepKind.CreateTextFile,
                    "Create " + fileName + " in " + folder,
                    TargetApp: folder, TargetName: fileName, InputText: content);
            }
            case "type_text":
            {
                RequireOnlyProperties(item, "kind", "app", "control", "text");
                var app = ResolveUiApp(RequiredString(item, "app", 1, 80), "enter text");
                var control = RequiredString(item, "control", 1, 100).Trim();
                var text = RequiredString(item, "text", 1, 1_000);
                if (control.Length == 0)
                    throw new InvalidOperationException("The proposed editable field name cannot be blank.");
                if (!ExplicitlyRequestedTextEntry(control, text, userPrompt))
                    throw new InvalidOperationException("AURIX refuses to enter model-invented text or target an unnamed field. The exact text and field must appear in the latest user instruction.");
                return new DesktopTaskStep(
                    DesktopTaskStepKind.TypeText,
                    "Type approved text into “" + control + "” in " + app.DisplayName,
                    TargetApp: app.DisplayName,
                    TargetName: control,
                    InputText: text);
            }
            default:
                throw new InvalidOperationException("Codex proposed an unsupported desktop action: " + kind + ".");
        }
    }


    private static (string DisplayName, string Executable, string[] ProcessNames) ResolveBrowser(string name)
    {
        var app = ResolveApp(name);
        if (!BrowserLaunchPolicy.IsSupportedBrowser(app.DisplayName))
            throw new InvalidOperationException("AURIX can open websites only in Google Chrome or Microsoft Edge.");
        return app;
    }

    private static (string DisplayName, string Executable, string[] ProcessNames) ResolveUiApp(string name, string action)
    {
        var app = ResolveApp(name);
        // AI-proposed UI actions are limited to local apps with reviewable controls.
        // Text entry remains separately restricted to Notepad by policy.
        if (app.DisplayName is not ("Notepad" or "Paint" or "Calculator"))
            throw new InvalidOperationException("AI-proposed UI actions are currently limited to Notepad, Paint and Calculator. " +
                "AURIX will not " + action + " in browsers, messaging apps, terminals or file-management surfaces.");
        return app;
    }

    private static (string DisplayName, string Executable, string[] ProcessNames) ResolveApp(string name)
    {
        if (DesktopTaskPlanner.TryGetApplication(name, out var app))
            return app;
        throw new InvalidOperationException("Codex proposed an app that AURIX does not support: " + name + ".");
    }

    private static string RequiredString(JsonElement element, string name, int minLength, int maxLength)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            throw new InvalidOperationException("The Codex proposal is missing the required " + name + " field.");
        var text = value.GetString() ?? string.Empty;
        var hasForbiddenControl = text.Any(character =>
            char.IsControl(character) &&
            !((name == "text" || name == "content") && (character == '\r' || character == '\n' || character == '\t')));
        if (text.Length < minLength || text.Length > maxLength || hasForbiddenControl)
            throw new InvalidOperationException("The Codex proposal contains an invalid " + name + " field.");
        return text;
    }

    private static void RequireOnlyProperties(JsonElement element, params string[] allowed)
    {
        var set = new HashSet<string>(allowed, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!set.Contains(property.Name))
                throw new InvalidOperationException("The Codex proposal contains an unexpected field. No desktop action was taken.");
            if (!seen.Add(property.Name))
                throw new InvalidOperationException("The Codex proposal contains a duplicate field. No desktop action was taken.");
        }
        foreach (var name in allowed)
        {
            if (name != "type" && !element.TryGetProperty(name, out _))
                throw new InvalidOperationException("The Codex proposal is missing the required " + name + " field.");
        }
    }
}
