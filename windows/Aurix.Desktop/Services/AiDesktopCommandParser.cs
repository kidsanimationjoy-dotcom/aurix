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
    private static readonly Regex DestructiveButton = new(
        @"\b(delete|remove|erase|format|wipe|uninstall|factory reset|reset device|disable protection)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static AiDesktopInterpretation Parse(string response, string userPrompt, DesktopEnvironmentSnapshot? environment = null)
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
                steps.Add(ParseStep(stepElement, userPrompt, environment));

            var planSummary = "AI proposal — " + summary + Environment.NewLine +
                string.Join(Environment.NewLine, steps.Select((step, index) => $"{index + 1}. {step.Description}")) +
                Environment.NewLine + Environment.NewLine +
                "Only these validated AURIX actions are eligible to run. Review and approve the complete plan first.";
            return new AiDesktopInterpretation(true, string.Empty, new DesktopTaskPlan(true, planSummary, steps));
        }
    }



    private static readonly Regex SensitiveFieldName = new(
        @"\b(password|passcode|pin|security code|cvv|cvc|card number|one[- ]time|otp|token|secret|recovery code|private key)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static bool IsObservedTarget(string displayName, DesktopEnvironmentSnapshot? environment)
        => environment is null || environment.ContainsWindow(displayName);

    private static bool HasDesktopActionIntent(string prompt, params string[] verbs)
    {
        if (string.IsNullOrWhiteSpace(prompt))
            return false;

        var escapedVerbs = string.Join("|", verbs.Select(Regex.Escape));
        var action = Regex.Match(prompt, @"\b(?:" + escapedVerbs + @")\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!action.Success)
            return false;

        return !Regex.IsMatch(prompt[..action.Index],
            @"\b(?:don't|do not|never|avoid|shouldn't|should not|can't|cannot|must not)\b[\s\S]{0,80}$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static bool HasShortcutIntent(string shortcut, string prompt)
    {
        var normalized = shortcut.Replace("CONTROL+", "CTRL+", StringComparison.OrdinalIgnoreCase)
            .Replace(" ", string.Empty).ToUpperInvariant();
        if (Regex.IsMatch(prompt, @"\b(?:press|use|send|trigger)\b[\s\S]{0,24}" +
            Regex.Escape(normalized).Replace("\\+", @"\s*\+\s*"),
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            return true;

        var intent = normalized switch
        {
            "CTRL+S" or "CTRL+SHIFT+S" => new[] { "save" },
            "CTRL+F" => new[] { "find", "search" },
            "CTRL+A" => new[] { "select all" },
            "CTRL+Z" => new[] { "undo" },
            "CTRL+Y" => new[] { "redo" },
            "CTRL+P" => new[] { "print" },
            "CTRL+L" => new[] { "address bar", "location bar", "focus the url" },
            "F5" or "CTRL+R" => new[] { "refresh", "reload" },
            "ESC" => new[] { "cancel", "dismiss this dialog" },
            "CTRL+C" => new[] { "copy" },
            "CTRL+V" => new[] { "paste" },
            "CTRL+X" => new[] { "cut" },
            "CTRL+W" => new[] { "close this tab", "close the tab" },
            "CTRL+T" => new[] { "new tab", "open a new tab" },
            "PAGEUP" => new[] { "scroll up", "page up" },
            "PAGEDOWN" => new[] { "scroll down", "page down" },
            "HOME" => new[] { "go to the top", "jump to top" },
            "END" => new[] { "go to the bottom", "jump to bottom" },
            "CTRL+HOME" => new[] { "go to the beginning", "go to the start of the document" },
            "CTRL+END" => new[] { "go to the end", "go to the bottom of the document" },
            _ => Array.Empty<string>()
        };
        return intent.Length > 0 && HasDesktopActionIntent(prompt, intent);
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
            "Settings" => new[] { "Settings", "Windows Settings" },
            "Task Manager" => new[] { "Task Manager" },
            "Snipping Tool" => new[] { "Snipping Tool" },
            "Visual Studio Code" => new[] { "Visual Studio Code", "VS Code", "Code" },
            "Microsoft Word" => new[] { "Microsoft Word", "Word" },
            "Microsoft Excel" => new[] { "Microsoft Excel", "Excel" },
            "PowerPoint" => new[] { "PowerPoint", "Microsoft PowerPoint" },
            "Firefox" => new[] { "Firefox" },
            "Brave" => new[] { "Brave" },
            "VLC" => new[] { "VLC" },
            "OBS Studio" => new[] { "OBS Studio", "OBS" },
            "Zoom" => new[] { "Zoom" },
            "Microsoft Teams" => new[] { "Microsoft Teams", "Teams" },
            "Photos" => new[] { "Photos" },
            _ when displayName.StartsWith("window:", StringComparison.OrdinalIgnoreCase) =>
                new[] { displayName["window:".Length..].Trim() },
            _ => new[] { displayName }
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

    private static bool ExplicitlyRequestedControlInspection(
        string displayName, string userPrompt, DesktopEnvironmentSnapshot? environment)
    {
        if (environment is not null)
            return environment.ContainsWindow(displayName) &&
                   HasDesktopActionIntent(userPrompt, "inspect", "show", "list", "examine");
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

    private static bool ExplicitlyRequestedButton(
        string button, string displayName, string userPrompt, DesktopEnvironmentSnapshot? environment)
    {
        if (environment is not null)
            return environment.ContainsControl(displayName, button, "Button") &&
                   HasDesktopActionIntent(userPrompt, "click", "press", "activate", "select", "open");

        var isExactWindow = displayName.StartsWith("window:", StringComparison.OrdinalIgnoreCase);
        if (!isExactWindow && displayName is not ("Notepad" or "Paint" or "Calculator"))
            return false;

        // Generic windows are allowed only by exact visible title. The user must
        // name the target window and exact control in the same instruction.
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
                escapedAlias + @"(?=$|[\s""'.,!?;:])";
            if (Regex.IsMatch(userPrompt, pattern,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                return true;
        }

        return false;
    }


    private static bool ExplicitlyRequestedShortcut(
        string shortcut, string displayName, string userPrompt, DesktopEnvironmentSnapshot? environment)
    {
        if (environment is not null)
            return environment.ContainsWindow(displayName) &&
                   HasShortcutIntent(shortcut, userPrompt);

        if (displayName.StartsWith("window:", StringComparison.OrdinalIgnoreCase))
        {
            if (!ExplicitlyNamedWindowTarget(displayName, userPrompt))
                return false;
        }
        else if (!GetApplicationAliases(displayName).Any(alias =>
                     userPrompt.Contains(alias, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var normalizedPrompt = Regex.Replace(userPrompt, @"\s+", string.Empty)
            .Replace("CONTROL+", "CTRL+", StringComparison.OrdinalIgnoreCase)
            .ToUpperInvariant();
        var normalizedShortcut = Regex.Replace(shortcut, @"\s+", string.Empty)
            .Replace("CONTROL+", "CTRL+", StringComparison.OrdinalIgnoreCase)
            .ToUpperInvariant();
        return normalizedPrompt.Contains(normalizedShortcut, StringComparison.Ordinal) &&
            Regex.IsMatch(userPrompt, @"\b(?:press|use|send|trigger)\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
    private static bool ExplicitlyRequestedControl(
        string control, string displayName, string userPrompt, DesktopEnvironmentSnapshot? environment)
    {
        if (environment is not null)
            return environment.ContainsControl(displayName, control,
                       "Button", "MenuItem", "Hyperlink", "TabItem", "ListItem", "CheckBox", "RadioButton") &&
                   HasDesktopActionIntent(userPrompt, "open", "go to", "navigate", "activate", "click",
                       "press", "select", "choose", "toggle", "check", "uncheck", "turn on", "turn off",
                       "enable", "disable", "change", "adjust", "use");

        var isExactWindow = displayName.StartsWith("window:", StringComparison.OrdinalIgnoreCase);
        if (!isExactWindow && displayName is not ("Notepad" or "Paint" or "Calculator"))
            return false;
        if (isExactWindow && !ExplicitlyNamedWindowTarget(displayName, userPrompt))
            return false;
        if (Regex.IsMatch(userPrompt,
            @"\b(?:don't|do not|never|avoid|shouldn't|should not|can't|cannot|must not)\b[\s\S]{0,40}\b(?:activate|open|click|press|select|choose)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            return false;

        var escapedControl = Regex.Escape(control.Trim());
        foreach (var alias in GetApplicationAliases(displayName))
        {
            var escapedAlias = Regex.Escape(alias);
            var pattern = @"\b(?:activate|open|click|press|select|choose)\b[\s\S]{0,60}(?<![\p{L}\p{N}_])" +
                escapedControl +
                @"(?![\p{L}\p{N}_])(?:[\""']?\s*(?:tab|menu item|link|checkbox|radio button|item|control))?\s+(?:in|on|within|inside)\s+(?:the\s+)?" +
                escapedAlias + @"(?=$|[\s\""'.,!?;:])";
            if (Regex.IsMatch(userPrompt, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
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

    private static bool ExplicitlyRequestedTextEntry(
        string control, string text, string displayName, string userPrompt, DesktopEnvironmentSnapshot? environment)
    {
        if (environment is not null)
        {
            if (SensitiveFieldName.IsMatch(control) ||
                !environment.ContainsControl(displayName, control, "Edit") ||
                !HasDesktopActionIntent(userPrompt, "type", "enter", "write", "paste", "fill",
                    "put", "insert", "replace", "search", "find", "look up", "draft", "compose"))
                return false;

            // Search terms must come from the user. Longer text may be drafted by
            // the model only when the user explicitly requested writing/composition;
            // the complete text is previewed before it is entered and is never submitted.
            var isComposition = HasDesktopActionIntent(userPrompt, "write", "draft", "compose");
            var isSearch = HasDesktopActionIntent(userPrompt, "search", "find", "look up");
            var containsUserText = userPrompt.Contains(text, StringComparison.OrdinalIgnoreCase);
            if (isSearch && !containsUserText)
                return false;
            if (!isComposition && !containsUserText)
                return false;
            if (Regex.IsMatch(userPrompt,
                @"\b(?:don't|do not|never|avoid|shouldn't|should not|can't|cannot|must not)\b[\s\S]{0,60}\b(?:type|enter|write|paste|fill|search|draft|compose)\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                return false;

            return text.Length > 0 && text.Length <= 1_000;
        }

        if (!ContainsExactTextValue(text, userPrompt))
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
        if (displayName.StartsWith("window:", StringComparison.OrdinalIgnoreCase))
            return ExplicitlyNamedWindowTarget(displayName, userPrompt) &&
                Regex.IsMatch(afterControl, @"^\s*[""']?\s*in\b[\s\S]{0,80}$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        return displayName.Equals("Notepad", StringComparison.OrdinalIgnoreCase) &&
            Regex.IsMatch(afterControl,
                @"^\s*[""']?\s*in\b[\s\S]{0,30}\bNotepad\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static bool ExplicitlyRequestedFileList(string folder, string userPrompt)
    {
        if (!DesktopFileService.IsSupportedFolder(folder)) return false;
        var pattern = @"\b(?:list|show|find|display)\b[^.!?;\r\n]{0,48}\b(?:text files|\.txt files)\b[^.!?;\r\n]{0,32}\b(?:in|from)\s+(?<folder>Desktop|Documents)\b";
        return Regex.Matches(userPrompt, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Cast<Match>().Any(match =>
                !HasNegationBeforeAction(userPrompt, match.Index) &&
                match.Groups["folder"].Value.Equals(folder, StringComparison.OrdinalIgnoreCase));
    }

    private static bool ExplicitlyRequestedFileRead(string folder, string fileName, string userPrompt)
    {
        if (!DesktopFileService.IsSupportedFolder(folder) || !DesktopFileService.IsAllowedFileName(fileName))
            return false;
        var quotedPattern = @"\b(?:read|open|show|display)\b[^.!?;\r\n]{0,40}[\""'](?<filename>[^\""']+\.txt)[\""']\s+(?:in|from)\s+(?<folder>Desktop|Documents)\b";
        foreach (Match match in Regex.Matches(userPrompt, quotedPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            if (HasNegationBeforeAction(userPrompt, match.Index)) continue;
            if (match.Groups["filename"].Value.Equals(fileName, StringComparison.OrdinalIgnoreCase) &&
                match.Groups["folder"].Value.Equals(folder, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        var unquotedPattern = @"\b(?:read|open|show|display)\s+(?<filename>[A-Za-z0-9][A-Za-z0-9 _().-]{0,79}\.txt)\s+(?:in|from)\s+(?<folder>Desktop|Documents)\b";
        foreach (Match match in Regex.Matches(userPrompt, unquotedPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            if (HasNegationBeforeAction(userPrompt, match.Index)) continue;
            if (match.Groups["filename"].Value.Trim().Equals(fileName, StringComparison.OrdinalIgnoreCase) &&
                match.Groups["folder"].Value.Equals(folder, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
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

    private static DesktopTaskStep ParseStep(JsonElement item, string userPrompt, DesktopEnvironmentSnapshot? environment)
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
                if (string.IsNullOrWhiteSpace(app.Executable))
                    throw new InvalidOperationException("AURIX cannot launch a window title. Ask it to inspect or interact with an already visible window instead.");
                if (!ExplicitlyRequestedAppLaunch(app.DisplayName, userPrompt))
                    throw new InvalidOperationException("AURIX refuses to launch an app unless the user explicitly asked to open that app in the latest instruction.");
                return new DesktopTaskStep(
                    DesktopTaskStepKind.LaunchApplication,
                    "Open " + app.DisplayName,
                    app.Executable);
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
                if (!ExplicitlyRequestedControlInspection(app.DisplayName, userPrompt, environment))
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
                if (!IsObservedTarget(app.DisplayName, environment) || !ExplicitlyRequestedButton(button, app.DisplayName, userPrompt, environment))
                    throw new InvalidOperationException("AURIX could not match that button to one unique visible control in the observed window, or the request did not clearly ask for an interaction.");
                return new DesktopTaskStep(
                    DesktopTaskStepKind.ClickButton,
                    "Click button “" + button + "” in " + app.DisplayName,
                    TargetApp: app.DisplayName,
                    TargetName: button);
            }
            case "activate_control":
            {
                RequireOnlyProperties(item, "kind", "app", "control");
                var app = ResolveUiApp(RequiredString(item, "app", 1, 80), "activate controls");
                var control = RequiredString(item, "control", 1, 120).Trim();
                if (control.Length == 0)
                    throw new InvalidOperationException("Name the exact control to activate.");
                if (DestructiveButton.IsMatch(control) || ExternalImpactButton.IsMatch(control) ||
                    Regex.IsMatch(control, @"\b(password|passcode|pin|security code|otp|token|secret|recovery code)\b",
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    throw new InvalidOperationException("AURIX refuses controls that may be destructive, external-impact or sensitive.");
                if (!IsObservedTarget(app.DisplayName, environment) || !ExplicitlyRequestedControl(control, app.DisplayName, userPrompt, environment))
                    throw new InvalidOperationException("AURIX could not match that control to one unique visible control in the observed window, or the request did not clearly ask for an interaction.");
                return new DesktopTaskStep(
                    DesktopTaskStepKind.ActivateControl,
                    "Activate " + control + " in " + app.DisplayName,
                    TargetApp: app.DisplayName,
                    TargetName: control);
            }
            case "list_text_files":
            {
                RequireOnlyProperties(item, "kind", "folder");
                var folder = RequiredString(item, "folder", 1, 20);
                if (!DesktopFileService.IsSupportedFolder(folder) || !ExplicitlyRequestedFileList(folder, userPrompt))
                    throw new InvalidOperationException("AURIX can list text files only when the user explicitly names Desktop or Documents.");
                return new DesktopTaskStep(
                    DesktopTaskStepKind.ListTextFiles,
                    "List .txt files in " + folder,
                    TargetApp: folder);
            }
            case "read_text_file":
            {
                RequireOnlyProperties(item, "kind", "folder", "filename");
                var folder = RequiredString(item, "folder", 1, 20);
                var fileName = RequiredString(item, "filename", 1, 84);
                if (DesktopFileService.IsCredentialLikeFileName(fileName))
                    throw new InvalidOperationException("AURIX refuses to read text files whose names suggest credentials or secrets.");
                if (!ExplicitlyRequestedFileRead(folder, fileName, userPrompt))
                    throw new InvalidOperationException("AURIX requires the exact .txt filename and Desktop/Documents folder in an explicit read request.");
                return new DesktopTaskStep(
                    DesktopTaskStepKind.ReadTextFile,
                    "Read " + fileName + " in " + folder,
                    TargetApp: folder,
                    TargetName: fileName);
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
            case "press_shortcut":
            {
                RequireOnlyProperties(item, "kind", "app", "shortcut");
                var app = ResolveUiApp(RequiredString(item, "app", 1, 80), "send keyboard shortcuts");
                var shortcut = RequiredString(item, "shortcut", 1, 32).Trim().ToUpperInvariant();
                if (!DesktopInteractionService.IsApprovedShortcut(shortcut))
                    throw new InvalidOperationException("AURIX allows only its documented, low-risk keyboard shortcut list.");
                if (!IsObservedTarget(app.DisplayName, environment) || !ExplicitlyRequestedShortcut(shortcut, app.DisplayName, userPrompt, environment))
                    throw new InvalidOperationException("AURIX could not map your request to a supported shortcut for the observed window.");
                return new DesktopTaskStep(
                    DesktopTaskStepKind.PressShortcut,
                    "Press " + shortcut + " in " + app.DisplayName,
                    TargetApp: app.DisplayName,
                    TargetName: shortcut);
            }
            case "navigate_browser":
            {
                RequireOnlyProperties(item, "kind", "app", "url");
                var app = ResolveApp(RequiredString(item, "app", 1, 80));
                if (app.DisplayName is not ("Microsoft Edge" or "Google Chrome" or "Firefox" or "Brave"))
                    throw new InvalidOperationException("AURIX can navigate only in Microsoft Edge, Google Chrome, Firefox or Brave.");
                var urlText = RequiredString(item, "url", 8, 2_048).Trim();
                if (!TryValidateUserSuppliedWebUrl(urlText, userPrompt, out var safeUrl))
                    throw new InvalidOperationException("AURIX can open only an HTTP or HTTPS address or domain that appears in your latest instruction. It cannot invent a destination or use embedded credentials.");
                if (!HasDesktopActionIntent(userPrompt, "open", "navigate", "go to", "visit", "browse"))
                    throw new InvalidOperationException("AURIX requires a clear request to open or visit the supplied website.");
                return new DesktopTaskStep(
                    DesktopTaskStepKind.NavigateBrowser,
                    "Open " + safeUrl.Host + " in " + app.DisplayName,
                    TargetApp: app.DisplayName,
                    InputText: safeUrl.AbsoluteUri);
            }
            case "type_text":
            {
                RequireOnlyProperties(item, "kind", "app", "control", "text");
                var app = ResolveUiApp(RequiredString(item, "app", 1, 80), "enter text");
                if (environment is null ? !ExplicitlyNamedWindowTarget(app.DisplayName, userPrompt) : !environment.ContainsWindow(app.DisplayName))
                    throw new InvalidOperationException("AURIX requires the exact visible window title to appear in the latest instruction.");
                var control = RequiredString(item, "control", 1, 100).Trim();
                var text = RequiredString(item, "text", 1, 1_000);
                if (control.Length == 0)
                    throw new InvalidOperationException("The proposed editable field name cannot be blank.");
                if (!ExplicitlyRequestedTextEntry(control, text, app.DisplayName, userPrompt, environment))
                    throw new InvalidOperationException("AURIX could not match the text to a visible non-sensitive edit field or the request did not clearly ask for text entry. Search terms must come from you; drafted text is previewed for approval.");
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


    private static bool TryValidateUserSuppliedWebUrl(string value, string userPrompt, out Uri safeUri)
    {
        safeUri = new Uri("https://invalid.invalid");
        if (value.Length > 2_048 ||
            !Uri.TryCreate(value, UriKind.Absolute, out var parsed) ||
            (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(parsed.Host) ||
            !string.IsNullOrEmpty(parsed.UserInfo) ||
            parsed.IsLoopback)
            return false;

        var host = parsed.IdnHost;
        var hostWithoutWww = host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
            ? host[4..]
            : host;
        var exactUrlWasSupplied =
            userPrompt.Contains(value, StringComparison.OrdinalIgnoreCase) ||
            userPrompt.Contains(parsed.AbsoluteUri, StringComparison.OrdinalIgnoreCase) ||
            userPrompt.Contains(host + parsed.PathAndQuery, StringComparison.OrdinalIgnoreCase);
        var domainOnlyWasSupplied =
            parsed.AbsolutePath == "/" && parsed.Query.Length == 0 && parsed.Fragment.Length == 0 &&
            (userPrompt.Contains(host, StringComparison.OrdinalIgnoreCase) ||
             userPrompt.Contains(hostWithoutWww, StringComparison.OrdinalIgnoreCase));

        if (!exactUrlWasSupplied && !domainOnlyWasSupplied)
            return false;

        safeUri = parsed;
        return true;
    }

    private static bool ExplicitlyNamedWindowTarget(string displayName, string userPrompt)
    {
        if (!displayName.StartsWith("window:", StringComparison.OrdinalIgnoreCase))
            return true;

        var title = displayName["window:".Length..].Trim();
        return title.Length > 0 &&
            userPrompt.Contains(title, StringComparison.OrdinalIgnoreCase);
    }

    private static (string DisplayName, string Executable, string[] ProcessNames) ResolveUiApp(string name, string action)
    {
        var app = ResolveApp(name);
        if (app.DisplayName.StartsWith("window:", StringComparison.OrdinalIgnoreCase))
            return app;

        // Known applications retain their existing narrow action policy.
        if (app.DisplayName is not ("Notepad" or "Paint" or "Calculator"))
            throw new InvalidOperationException("For other applications, AURIX requires the exact visible window title using window:<title>. " +
                "It will only use named, accessible UI controls and will ask before changing anything.");
        return app;
    }

    private static (string DisplayName, string Executable, string[] ProcessNames) ResolveApp(string name)
    {
        if (name.StartsWith("window:", StringComparison.OrdinalIgnoreCase))
        {
            var title = name["window:".Length..].Trim();
            if (title.Length is < 1 or > 72 || title.Any(char.IsControl))
                throw new InvalidOperationException("AURIX requires a valid exact window title after window:.");
            return ("window:" + title, string.Empty, Array.Empty<string>());
        }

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
