using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace Aurix.Desktop.Services;

public sealed record DesktopUiActionResult(bool Success, string Message);

public sealed record DesktopUiControlInfo(
    string Name,
    string ControlType,
    string AutomationId,
    bool Enabled);

public static class DesktopInteractionService
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private static readonly IReadOnlyDictionary<string, string> ApprovedShortcuts =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["CTRL+S"] = "^s",
            ["CTRL+SHIFT+S"] = "^+s",
            ["CTRL+F"] = "^f",
            ["CTRL+A"] = "^a",
            ["CTRL+C"] = "^c",
            ["CTRL+V"] = "^v",
            ["CTRL+X"] = "^x",
            ["CTRL+Z"] = "^z",
            ["CTRL+Y"] = "^y",
            ["CTRL+P"] = "^p",
            ["CTRL+T"] = "^t",
            ["CTRL+W"] = "^w",
            ["CTRL+R"] = "^r",
            ["CTRL+L"] = "^l",
            ["F5"] = "{F5}",
            ["ESC"] = "{ESC}",
            ["PAGEUP"] = "{PGUP}",
            ["PAGEDOWN"] = "{PGDN}",
            ["HOME"] = "{HOME}",
            ["END"] = "{END}",
            ["CTRL+HOME"] = "^{HOME}",
            ["CTRL+END"] = "^{END}"
        };
    private sealed record TargetWindow(AutomationElement Element, string Title, string ProcessName, int ProcessId);

    private static readonly Dictionary<string, string[]> ProcessNames =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Notepad"] = new[] { "notepad" },
            ["Calculator"] = new[] { "CalculatorApp", "calc" },
            ["Paint"] = new[] { "mspaint" },
            ["File Explorer"] = new[] { "explorer" },
            ["Microsoft Edge"] = new[] { "msedge" },
            ["Google Chrome"] = new[] { "chrome" },
            ["Windows Terminal"] = new[] { "WindowsTerminal", "wt" },
            ["Discord"] = new[] { "Discord" },
            ["Spotify"] = new[] { "Spotify" }
        };

    private static readonly Regex DestructiveButton = new(
        @"\b(delete|remove|erase|format|wipe|uninstall|factory reset|reset device|disable protection)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ExternalImpactButton = new(
        @"\b(send|submit|publish|post|share|pay|purchase|buy|transfer|checkout|order|subscribe|confirm)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex SensitiveField = new(
        @"\b(password|passcode|pin|security code|cvv|cvc|card number|one[- ]time|otp|token|secret|recovery code)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static DesktopUiActionResult InspectControls(string appName, CancellationToken cancellationToken)
    {
        var targetResult = FindTargetWindow(appName);
        if (!targetResult.Success || targetResult.Window is null)
            return new(false, targetResult.Message);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var descendants = targetResult.Window.Element.FindAll(TreeScope.Descendants, Condition.TrueCondition);
            var lines = new List<string>();
            var skippedPasswordFields = 0;

            for (var index = 0; index < descendants.Count && lines.Count < 100; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    var element = descendants[index];
                    var current = element.Current;
                    if (!current.IsControlElement || current.IsOffscreen)
                        continue;

                    if (current.IsPassword)
                    {
                        skippedPasswordFields++;
                        continue;
                    }

                    var name = current.Name?.Trim();
                    if (string.IsNullOrWhiteSpace(name))
                        continue;

                    var controlType = current.ControlType.ProgrammaticName.Replace("ControlType.", string.Empty);
                    if (!IsUsefulControlType(current.ControlType))
                        continue;

                    var enabled = current.IsEnabled ? "enabled" : "disabled";
                    var automationId = string.IsNullOrWhiteSpace(current.AutomationId)
                        ? string.Empty
                        : $" [id: {current.AutomationId}]";

                    lines.Add($"• {controlType}: {name} ({enabled}){automationId}");
                }
                catch (ElementNotAvailableException)
                {
                    // Ignore controls that disappeared while the tree was inspected.
                }
                catch (InvalidOperationException)
                {
                    // Ignore inaccessible controls and continue with the rest.
                }
            }

            if (lines.Count == 0)
                return new(true, $"AURIX found no named, visible controls in {targetResult.Window.Title}. No field values were read.");

            var summary = $"Accessible controls in {targetResult.Window.Title} ({targetResult.Window.ProcessName}):\n" +
                          string.Join("\n", lines);
            if (skippedPasswordFields > 0)
                summary += $"\n\n{skippedPasswordFields} password field(s) were skipped.";
            if (lines.Count == 100)
                summary += "\n\nShowing the first 100 controls only.";

            return new(true, summary);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new(false, $"AURIX could not inspect controls in {appName}: {ex.Message}");
        }
    }

    public static DesktopUiActionResult CloseApplication(
        string appName,
        Func<string, bool>? requestApproval,
        CancellationToken cancellationToken)
    {
        if (appName is not ("Notepad" or "Paint" or "Calculator"))
            return new(false, "AURIX can only request a graceful close of Notepad, Paint or Calculator in this preview.");

        var targetResult = FindTargetWindow(appName);
        if (!targetResult.Success || targetResult.Window is null)
            return new(false, targetResult.Message);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var prompt = $"Approve a normal close request?\n\nApplication: {appName}\nWindow: {targetResult.Window.Title}\n\nAURIX will ask Windows to close the app normally. The app may show its own save prompt. AURIX will not force-terminate it.";
            if (requestApproval is null || !requestApproval(prompt))
                return new(false, $"Close cancelled. {appName} remains open.");

            cancellationToken.ThrowIfCancellationRequested();
            var refreshedTarget = FindTargetWindow(appName);
            if (!refreshedTarget.Success || refreshedTarget.Window is null ||
                refreshedTarget.Window.ProcessId != targetResult.Window.ProcessId ||
                !string.Equals(refreshedTarget.Window.Title, targetResult.Window.Title, StringComparison.Ordinal))
                return new(false, "The approved app window changed before AURIX could close it. No close request was sent.");

            using var process = Process.GetProcessById(refreshedTarget.Window.ProcessId);
            if (process.HasExited || process.MainWindowHandle == IntPtr.Zero)
                return new(false, "The approved app no longer has an open main window. No close request was sent.");

            var accepted = process.CloseMainWindow();
            return accepted
                ? new(true, $"Windows accepted a normal close request for {appName}. The app may still ask you to save changes; AURIX did not force-close it.")
                : new(false, $"Windows did not accept a normal close request for {appName}. The app was not force-terminated.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ArgumentException)
        {
            return new(false, $"The {appName} process ended before AURIX could send the close request.");
        }
        catch (InvalidOperationException ex)
        {
            return new(false, $"AURIX could not request a normal close for {appName}: {ex.Message}");
        }
    }
    public static DesktopUiActionResult ClickButton(
        string appName,
        string buttonName,
        Func<string, bool>? requestApproval,
        CancellationToken cancellationToken)
    {
        var targetResult = FindTargetWindow(appName);
        if (!targetResult.Success || targetResult.Window is null)
            return new(false, targetResult.Message);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var matches = FindNamedControls(
                targetResult.Window.Element,
                ControlType.Button,
                buttonName,
                cancellationToken);

            if (matches.Count == 0)
                return new(false, $"No visible enabled button named “{buttonName}” was found in {targetResult.Window.Title}.");

            if (matches.Count > 1)
                return new(false, $"More than one button named “{buttonName}” exists in {targetResult.Window.Title}. AURIX will not guess which one to click.");

            var button = matches[0];
            if (DestructiveButton.IsMatch(button.Current.Name))
            {
                return new(false, $"AURIX blocked the “{button.Current.Name}” control because it appears destructive. This build does not activate delete, remove, erase, format, uninstall or reset controls.");
            }

            var isExternalImpact = ExternalImpactButton.IsMatch(button.Current.Name);
            var warning = isExternalImpact
                ? "\n\nThis button name suggests an external action (such as sending, sharing, purchasing or publishing). Check the target and consequences carefully."
                : string.Empty;

            var prompt = $"Approve this AURIX action?\n\nApplication: {targetResult.Window.ProcessName}\nWindow: {targetResult.Window.Title}\nAction: Click the exact button “{button.Current.Name}”.{warning}\n\nAURIX will not click if you choose No.";
            if (requestApproval is null || !requestApproval(prompt))
                return new(false, $"Click cancelled. The “{buttonName}” button was not activated.");

            cancellationToken.ThrowIfCancellationRequested();

            // Re-resolve the exact window and control after the approval dialog. UI Automation
            // elements can become stale, or the user can switch/replace the target while deciding.
            var refreshedTarget = FindTargetWindow(appName);
            if (!refreshedTarget.Success || refreshedTarget.Window is null ||
                refreshedTarget.Window.ProcessId != targetResult.Window.ProcessId ||
                !string.Equals(refreshedTarget.Window.Title, targetResult.Window.Title, StringComparison.Ordinal))
            {
                return new(false, "The approved target window changed before AURIX could click. No action was taken.");
            }

            var refreshedMatches = FindNamedControls(
                refreshedTarget.Window.Element, ControlType.Button, buttonName, cancellationToken);
            if (refreshedMatches.Count != 1)
                return new(false, "The approved button is no longer a unique visible target. No action was taken.");

            var refreshedButton = refreshedMatches[0];
            if (DestructiveButton.IsMatch(refreshedButton.Current.Name))
                return new(false, "The refreshed button now matches a blocked destructive action. No action was taken.");

            if (!TryInvokeControl(refreshedButton))
                return new(false, $"The “{buttonName}” control exposes neither a supported Invoke nor legacy accessibility action. No coordinate click was attempted.");
            return new(true, $"Windows accepted the click request for “{buttonName}” in {refreshedTarget.Window.Title}. AURIX has not independently verified the resulting application state.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ElementNotAvailableException)
        {
            return new(false, $"The “{buttonName}” button or its window changed before AURIX could activate it.");
        }
        catch (InvalidOperationException ex)
        {
            return new(false, $"AURIX could not safely activate “{buttonName}”: {ex.Message}");
        }
    }

    public static DesktopUiActionResult NavigateBrowser(
        string browserName,
        string url,
        Func<string, bool>? requestApproval,
        CancellationToken cancellationToken)
    {
        if (!DesktopTaskPlanner.TryGetApplication(browserName, out var browser) ||
            browser.DisplayName is not ("Microsoft Edge" or "Google Chrome" or "Firefox" or "Brave"))
            return new(false, "Choose Microsoft Edge, Google Chrome, Firefox or Brave.");

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            uri.IsLoopback ||
            uri.AbsoluteUri.Length > 2_048)
            return new(false, "AURIX accepts only a normal HTTP or HTTPS website address without embedded credentials or local loopback destinations.");

        cancellationToken.ThrowIfCancellationRequested();
        var prompt = $"Approve opening this website?\n\nBrowser: {browser.DisplayName}\nDestination: {uri.AbsoluteUri}\n\nAURIX will open the address only. It will not enter credentials, submit forms, download files or make purchases.";
        if (requestApproval is null || !requestApproval(prompt))
            return new(false, "Website navigation was declined. No address was opened.");

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = browser.Executable,
                UseShellExecute = true
            };
            startInfo.ArgumentList.Add(uri.AbsoluteUri);
            using var process = Process.Start(startInfo);
            return new(true, $"Windows accepted the request to open {uri.Host} in {browser.DisplayName}. AURIX has not assumed that the page finished loading.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            return new(false, $"AURIX could not open {uri.Host} in {browser.DisplayName}: {ex.Message}");
        }
    }

    public static bool IsApprovedShortcut(string? shortcut)
        => !string.IsNullOrWhiteSpace(shortcut) && ApprovedShortcuts.ContainsKey(NormalizeShortcut(shortcut));

    public static DesktopUiActionResult PressShortcut(
        string appName, string shortcut, Func<string, bool>? requestApproval, CancellationToken cancellationToken)
    {
        var normalized = NormalizeShortcut(shortcut);
        if (!ApprovedShortcuts.TryGetValue(normalized, out var sendKeysSequence))
            return new(false, "That keyboard shortcut is not in AURIX's approved shortcut list.");

        var targetResult = FindTargetWindow(appName);
        if (!targetResult.Success || targetResult.Window is null)
            return new(false, targetResult.Message);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var prompt = $"Approve sending the keyboard shortcut {normalized}?\n\nApplication: {targetResult.Window.ProcessName}\nWindow: {targetResult.Window.Title}\nShortcut: {normalized}\n\nAURIX will send it only if that exact window is in the foreground. This shortcut list excludes system security keys and arbitrary key sequences.";
            if (requestApproval is null || !requestApproval(prompt))
                return new(false, "Keyboard shortcut was declined. No keys were sent.");

            cancellationToken.ThrowIfCancellationRequested();
            var refreshedTarget = FindTargetWindow(appName);
            if (!refreshedTarget.Success || refreshedTarget.Window is null ||
                refreshedTarget.Window.ProcessId != targetResult.Window.ProcessId ||
                !string.Equals(refreshedTarget.Window.Title, targetResult.Window.Title, StringComparison.Ordinal))
                return new(false, "The approved application window changed. No keys were sent.");

            refreshedTarget.Window.Element.SetFocus();
            var expectedHandle = new IntPtr(refreshedTarget.Window.Element.Current.NativeWindowHandle);
            if (expectedHandle == IntPtr.Zero || GetForegroundWindow() != expectedHandle)
                return new(false, "Windows did not give the requested application focus. No keys were sent; activate that window and try again.");

            System.Windows.Forms.SendKeys.SendWait(sendKeysSequence);
            return new(true, $"Windows received {normalized} in {refreshedTarget.Window.Title}. AURIX has not assumed any save, send or other follow-up succeeded.");
        }
        catch (OperationCanceledException) { throw; }
        catch (ElementNotAvailableException)
        {
            return new(false, "The application window changed before AURIX could send the shortcut.");
        }
        catch (InvalidOperationException ex)
        {
            return new(false, "AURIX could not safely send the shortcut: " + ex.Message);
        }
        catch (Exception ex)
        {
            return new(false, "AURIX could not send the keyboard shortcut: " + ex.Message);
        }
    }

    private static string NormalizeShortcut(string shortcut)
        => Regex.Replace(shortcut ?? string.Empty, @"\s+", string.Empty)
            .Replace("CONTROL+", "CTRL+", StringComparison.OrdinalIgnoreCase)
            .ToUpperInvariant();
    public static DesktopUiActionResult ActivateControl(
        string appName, string controlName, Func<string, bool>? requestApproval, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(controlName) || controlName.Length > 120)
            return new(false, "Name one exact control to activate.");
        if (SensitiveField.IsMatch(controlName))
            return new(false, "AURIX will not activate a control whose name suggests a password, PIN, payment code, token or secret.");

        var targetResult = FindTargetWindow(appName);
        if (!targetResult.Success || targetResult.Window is null)
            return new(false, targetResult.Message);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var matches = FindNamedActivatableControls(targetResult.Window.Element, controlName, cancellationToken);
            if (matches.Count == 0)
                return new(false, $"No supported visible control named “{controlName}” was found in {targetResult.Window.Title}.");
            if (matches.Count > 1)
                return new(false, $"More than one activatable control named “{controlName}” exists in {targetResult.Window.Title}. AURIX will not guess which one to use.");

            var control = matches[0];
            var controlType = control.Current.ControlType;
            var controlTypeName = controlType.ProgrammaticName.Replace("ControlType.", string.Empty);
            if (DestructiveButton.IsMatch(control.Current.Name) || ExternalImpactButton.IsMatch(control.Current.Name))
                return new(false, $"AURIX blocked “{control.Current.Name}” because it may be destructive or affect another person or service.");

            var prompt = $"Approve this AURIX control action?\n\nApplication: {targetResult.Window.ProcessName}\nWindow: {targetResult.Window.Title}\nControl: {control.Current.Name} ({controlTypeName})\n\nAURIX will use the control's exposed Windows accessibility action. It will not send, publish, purchase, delete or submit anything.";
            if (requestApproval is null || !requestApproval(prompt))
                return new(false, $"Activation of “{controlName}” was cancelled.");

            cancellationToken.ThrowIfCancellationRequested();
            var refreshedTarget = FindTargetWindow(appName);
            if (!refreshedTarget.Success || refreshedTarget.Window is null ||
                refreshedTarget.Window.ProcessId != targetResult.Window.ProcessId ||
                !string.Equals(refreshedTarget.Window.Title, targetResult.Window.Title, StringComparison.Ordinal))
                return new(false, "The approved target window changed before AURIX could activate the control. No action was taken.");

            var refreshedMatches = FindNamedActivatableControls(refreshedTarget.Window.Element, controlName, cancellationToken);
            if (refreshedMatches.Count != 1)
                return new(false, "The approved control is no longer a unique visible target. No action was taken.");

            var refreshedControl = refreshedMatches[0];
            if (DestructiveButton.IsMatch(refreshedControl.Current.Name) || ExternalImpactButton.IsMatch(refreshedControl.Current.Name))
                return new(false, "The refreshed control is blocked by AURIX's action policy. No action was taken.");

            if (refreshedControl.Current.ControlType == ControlType.CheckBox)
            {
                if (!refreshedControl.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle) || toggle is not TogglePattern togglePattern)
                    return new(false, "The checkbox does not expose a supported toggle action. No action was taken.");
                togglePattern.Toggle();
            }
            else if (refreshedControl.Current.ControlType == ControlType.TabItem ||
                     refreshedControl.Current.ControlType == ControlType.ListItem ||
                     refreshedControl.Current.ControlType == ControlType.RadioButton)
            {
                if (!refreshedControl.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selection) || selection is not SelectionItemPattern selectionPattern)
                    return new(false, "The control does not expose a supported selection action. No action was taken.");
                selectionPattern.Select();
            }
            else
            {
                if (!TryInvokeControl(refreshedControl))
                    return new(false, "The control exposes neither a supported Invoke nor legacy accessibility action. No action was taken.");
            }

            return new(true, $"Windows accepted the approved {controlTypeName} action for “{controlName}” in {refreshedTarget.Window.Title}. Check the application to confirm its resulting state.");
        }
        catch (OperationCanceledException) { throw; }
        catch (ElementNotAvailableException)
        {
            return new(false, $"The “{controlName}” control or its window changed before AURIX could activate it.");
        }
        catch (InvalidOperationException ex)
        {
            return new(false, $"AURIX could not safely activate “{controlName}”: {ex.Message}");
        }
    }

    private static bool TryInvokeControl(AutomationElement control)
    {
        if (!control.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke) ||
            invoke is not InvokePattern invokePattern)
            return false;

        invokePattern.Invoke();
        return true;
    }

    private static DesktopUiActionResult SendTextWithKeyboard(
        TargetWindow target,
        AutomationElement field,
        string controlName,
        string inputText)
    {
        var handle = new IntPtr(target.Element.Current.NativeWindowHandle);
        if (handle == IntPtr.Zero)
            return new(false, "Windows did not expose a usable handle for the target window. No text was entered.");

        target.Element.SetFocus();
        _ = SetForegroundWindow(handle);
        field.SetFocus();
        if (GetForegroundWindow() != handle)
            return new(false, "AURIX could not bring the approved window to the foreground. No text was entered.");

        System.Windows.Forms.SendKeys.SendWait("^a");
        System.Windows.Forms.SendKeys.SendWait(EscapeForSendKeys(inputText));
        return new(true,
            $"AURIX sent the approved text to “{controlName}” in {target.Title} using keyboard input. " +
            "This application does not expose a readable value for independent verification; check the field. Nothing was submitted or sent.");
    }

    private static string EscapeForSendKeys(string value)
    {
        var result = new System.Text.StringBuilder(value.Length + 16);
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (character == '\r')
            {
                if (index + 1 < value.Length && value[index + 1] == '\n')
                    index++;
                result.Append("{ENTER}");
                continue;
            }
            if (character == '\n')
            {
                result.Append("{ENTER}");
                continue;
            }
            if (character == '\t')
            {
                result.Append("{TAB}");
                continue;
            }

            result.Append(character switch
            {
                '+' => "{+}",
                '^' => "{^}",
                '%' => "{%}",
                '~' => "{~}",
                '(' => "{(}",
                ')' => "{)}",
                '{' => "{{}",
                '}' => "{}}",
                _ => character.ToString()
            });
        }
        return result.ToString();
    }

    private static List<AutomationElement> FindNamedActivatableControls(
        AutomationElement window, string requestedName, CancellationToken cancellationToken)
    {
        var elements = window.FindAll(TreeScope.Descendants, Condition.TrueCondition);
        var matches = new List<AutomationElement>();
        for (var index = 0; index < elements.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var element = elements[index];
                var current = element.Current;
                if (!current.IsControlElement || !current.IsEnabled || current.IsOffscreen || current.IsPassword ||
                    !string.Equals(current.Name?.Trim(), requestedName.Trim(), StringComparison.OrdinalIgnoreCase))
                    continue;
                var type = current.ControlType;
                if (type == ControlType.Button || type == ControlType.MenuItem || type == ControlType.Hyperlink ||
                    type == ControlType.TabItem || type == ControlType.ListItem || type == ControlType.CheckBox ||
                    type == ControlType.RadioButton)
                    matches.Add(element);
            }
            catch (ElementNotAvailableException) { }
            catch (InvalidOperationException) { }
        }
        return matches;
    }

    public static DesktopUiActionResult TypeText(
        string appName,
        string controlName,
        string inputText,
        Func<string, bool>? requestApproval,
        CancellationToken cancellationToken)
    {
        if (inputText.Length > 4000)
            return new(false, "AURIX limits one text-entry action to 4,000 characters.");

        if (SensitiveField.IsMatch(controlName))
            return new(false, "AURIX will not enter text into a field whose name suggests a password, PIN, payment code, token or secret.");

        var targetResult = FindTargetWindow(appName);
        if (!targetResult.Success || targetResult.Window is null)
            return new(false, targetResult.Message);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var candidates = FindNamedControls(
                targetResult.Window.Element,
                ControlType.Edit,
                controlName,
                cancellationToken);

            if (candidates.Count == 0)
                return new(false, $"No visible editable field named “{controlName}” was found in {targetResult.Window.Title}. Password fields are never included.");

            if (candidates.Count > 1)
                return new(false, $"More than one editable field named “{controlName}” exists in {targetResult.Window.Title}. AURIX will not guess which one to change.");

            var field = candidates[0];
            if (field.Current.IsPassword)
                return new(false, "AURIX will not enter text into a password field.");

            if (field.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) &&
                pattern is ValuePattern valuePattern && valuePattern.Current.IsReadOnly)
            {
                return new(false, $"The “{controlName}” field is read-only. No text was entered.");
            }

            var preview = inputText.Length > 300 ? inputText[..300] + "…" : inputText;
            var prompt = $"Approve text entry?\n\nApplication: {targetResult.Window.ProcessName}\nWindow: {targetResult.Window.Title}\nField: {controlName}\n\nAURIX will replace the field's current value with:\n\n“{preview}”\n\nNo message or form will be submitted by this action.";
            if (requestApproval is null || !requestApproval(prompt))
                return new(false, $"Text entry into “{controlName}” was cancelled.");

            cancellationToken.ThrowIfCancellationRequested();

            // Re-resolve after approval so a changed window or field cannot receive the text.
            var refreshedTarget = FindTargetWindow(appName);
            if (!refreshedTarget.Success || refreshedTarget.Window is null ||
                refreshedTarget.Window.ProcessId != targetResult.Window.ProcessId ||
                !string.Equals(refreshedTarget.Window.Title, targetResult.Window.Title, StringComparison.Ordinal))
            {
                return new(false, "The approved target window changed before AURIX could enter text. No text was entered.");
            }

            var refreshedFields = FindNamedControls(
                refreshedTarget.Window.Element, ControlType.Edit, controlName, cancellationToken);
            if (refreshedFields.Count != 1)
                return new(false, "The approved text field is no longer a unique visible target. No text was entered.");

            var refreshedField = refreshedFields[0];
            if (refreshedField.Current.IsPassword)
                return new(false, "The approved field changed to a password field. No text was entered.");

            if (refreshedField.TryGetCurrentPattern(ValuePattern.Pattern, out var refreshedPattern) &&
                refreshedPattern is ValuePattern refreshedValuePattern)
            {
                if (refreshedValuePattern.Current.IsReadOnly)
                    return new(false, "The approved field is now read-only. No text was entered.");

                refreshedValuePattern.SetValue(inputText);
                var confirmedValue = refreshedValuePattern.Current.Value;
                if (!string.Equals(confirmedValue, inputText, StringComparison.Ordinal))
                    return new(false, "Windows did not confirm that the requested field value was applied. The field was not submitted.");

                return new(true, $"Windows confirmed the approved text in “{controlName}” in {refreshedTarget.Window.Title}. The field was not submitted.");
            }

            return SendTextWithKeyboard(refreshedTarget.Window, refreshedField, controlName, inputText);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ElementNotAvailableException)
        {
            return new(false, $"The “{controlName}” field or its window changed before AURIX could update it.");
        }
        catch (InvalidOperationException ex)
        {
            return new(false, $"AURIX could not safely update “{controlName}”: {ex.Message}");
        }
    }

    private static (bool Success, string Message, TargetWindow? Window) FindTargetWindow(string appName)
    {
        var isExactWindow = appName.StartsWith("window:", StringComparison.OrdinalIgnoreCase);
        var exactTitle = isExactWindow ? appName["window:".Length..].Trim() : string.Empty;
        if (isExactWindow && exactTitle.Length == 0)
            return (false, "AURIX needs the exact visible window title after window:.", null);

        if (!isExactWindow && !ProcessNames.TryGetValue(appName, out _))
            return (false, $"“{appName}” is not in AURIX's supported application list.", null);

        ProcessNames.TryGetValue(appName, out var allowedProcesses);

        try
        {
            var windows = AutomationElement.RootElement.FindAll(
                TreeScope.Children,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window));

            var matches = new List<TargetWindow>();
            foreach (AutomationElement element in windows)
            {
                try
                {
                    var current = element.Current;
                    if (current.IsOffscreen)
                        continue;

                    using var process = Process.GetProcessById(current.ProcessId);
                    var processName = process.ProcessName;
                    if (isExactWindow)
                    {
                        if (processName.Equals("Aurix.Desktop", StringComparison.OrdinalIgnoreCase) ||
                            !string.Equals(current.Name, exactTitle, StringComparison.OrdinalIgnoreCase))
                            continue;
                    }
                    else if (allowedProcesses is null ||
                             !allowedProcesses.Contains(processName, StringComparer.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    matches.Add(new TargetWindow(element, current.Name ?? processName, processName, current.ProcessId));
                }
                catch (ArgumentException)
                {
                    // The window's process ended during enumeration.
                }
                catch (InvalidOperationException)
                {
                    // Ignore windows that became inaccessible.
                }
                catch (ElementNotAvailableException)
                {
                    // Ignore windows that closed during enumeration.
                }
            }

            if (matches.Count == 0)
                return (false, $"AURIX could not find an open, visible {appName} window. Open the app first and try again.", null);

            if (matches.Count > 1)
            {
                var titles = string.Join(", ", matches.Take(5).Select(item => $"“{item.Title}”"));
                return (false, $"AURIX found multiple visible {appName} windows ({titles}). Close or minimise the extras so it can target one window safely.", null);
            }

            return (true, string.Empty, matches[0]);
        }
        catch (Exception ex)
        {
            return (false, $"AURIX could not locate the {appName} window: {ex.Message}", null);
        }
    }

    private static List<AutomationElement> FindNamedControls(
        AutomationElement window,
        ControlType controlType,
        string requestedName,
        CancellationToken cancellationToken)
    {
        var condition = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, controlType),
            new PropertyCondition(AutomationElement.NameProperty, requestedName),
            new PropertyCondition(AutomationElement.IsEnabledProperty, true),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false));

        var elements = window.FindAll(TreeScope.Descendants, condition);
        var matches = new List<AutomationElement>();

        for (var index = 0; index < elements.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var element = elements[index];
                if (element.Current.IsPassword)
                    continue;
                matches.Add(element);
            }
            catch (ElementNotAvailableException)
            {
                // Ignore controls that disappeared during the search.
            }
        }

        return matches;
    }

    private static bool IsUsefulControlType(ControlType type)
        => type == ControlType.Button
           || type == ControlType.Edit
           || type == ControlType.ComboBox
           || type == ControlType.CheckBox
           || type == ControlType.RadioButton
           || type == ControlType.Hyperlink
           || type == ControlType.MenuItem
           || type == ControlType.TabItem
           || type == ControlType.ListItem
           || type == ControlType.Document
           || type == ControlType.Group;
}
