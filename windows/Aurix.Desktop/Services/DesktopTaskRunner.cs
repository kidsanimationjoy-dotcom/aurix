using System.Diagnostics;

namespace Aurix.Desktop.Services;

public sealed record DesktopTaskResult(bool Success, bool Cancelled, string Output);

public static class DesktopTaskRunner
{
    public static DesktopTaskResult Execute(
        DesktopTaskPlan plan,
        CancellationToken cancellationToken,
        Action<string>? progress = null,
        Func<string, bool>? requestApproval = null)
    {
        var output = new List<string>();
        var hasFailure = false;

        foreach (var step in plan.Steps)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                AuditLogService.TryRecord(step, "cancelled");
                return new DesktopTaskResult(false, true, Join(output, "Stopped before the next step."));
            }

            if (!AuditLogService.TryRecord(step, "started"))
            {
                output.Add("AURIX could not write its local task audit log, so it stopped before executing this action.");
                return new DesktopTaskResult(false, false, Join(output, "Task stopped because the audit log was unavailable."));
            }

            var stepSucceeded = true;
            try
            {
                switch (step.Kind)
                {
                    case DesktopTaskStepKind.CloseApplication:
                        progress?.Invoke($"Requesting normal close of {step.TargetApp}…");
                        var close = DesktopInteractionService.CloseApplication(
                            step.TargetApp ?? string.Empty,
                            requestApproval,
                            cancellationToken);
                        output.Add(close.Message);
                        stepSucceeded = close.Success;
                        hasFailure |= !close.Success;
                        break;
                    case DesktopTaskStepKind.InspectWindows:
                        progress?.Invoke("Inspecting visible windows…");
                        var windows = DesktopWindowInspector.GetVisibleWindows();
                        if (windows.Count == 0)
                            output.Add("No visible application windows were found.");
                        else
                        {
                            output.Add("Visible open windows:");
                            output.AddRange(windows.Select((window, index) =>
                                $"{index + 1}. {window.Title} — {window.ProcessName}"));
                        }
                        break;

                    case DesktopTaskStepKind.InspectControls:
                        progress?.Invoke(step.Description + "…");
                        var inspection = DesktopInteractionService.InspectControls(
                            step.TargetApp ?? string.Empty, cancellationToken);
                        output.Add(inspection.Message);
                        stepSucceeded = inspection.Success;
                        hasFailure |= !inspection.Success;
                        break;

                    case DesktopTaskStepKind.ClickButton:
                        progress?.Invoke("Locating the requested button…");
                        var click = DesktopInteractionService.ClickButton(
                            step.TargetApp ?? string.Empty,
                            step.TargetName ?? string.Empty,
                            requestApproval,
                            cancellationToken);
                        output.Add(click.Message);
                        stepSucceeded = click.Success;
                        hasFailure |= !click.Success;
                        break;

                    case DesktopTaskStepKind.ActivateControl:
                        progress?.Invoke("Locating the requested application control…");
                        var activation = DesktopInteractionService.ActivateControl(
                            step.TargetApp ?? string.Empty,
                            step.TargetName ?? string.Empty,
                            requestApproval,
                            cancellationToken);
                        output.Add(activation.Message);
                        stepSucceeded = activation.Success;
                        hasFailure |= !activation.Success;
                        break;

                    case DesktopTaskStepKind.PressShortcut:
                        progress?.Invoke("Verifying the target window before sending a keyboard shortcut…");
                        var shortcut = DesktopInteractionService.PressShortcut(
                            step.TargetApp ?? string.Empty,
                            step.TargetName ?? string.Empty,
                            requestApproval,
                            cancellationToken);
                        output.Add(shortcut.Message);
                        stepSucceeded = shortcut.Success;
                        hasFailure |= !shortcut.Success;
                        break;

                    case DesktopTaskStepKind.NavigateBrowser:
                        progress?.Invoke("Preparing the approved website navigation…");
                        var navigation = DesktopInteractionService.NavigateBrowser(
                            step.TargetApp ?? string.Empty,
                            step.InputText ?? string.Empty,
                            requestApproval,
                            cancellationToken);
                        output.Add(navigation.Message);
                        stepSucceeded = navigation.Success;
                        hasFailure |= !navigation.Success;
                        break;

                    case DesktopTaskStepKind.TypeText:
                        progress?.Invoke("Locating the requested text field…");
                        var type = DesktopInteractionService.TypeText(
                            step.TargetApp ?? string.Empty,
                            step.TargetName ?? string.Empty,
                            step.InputText ?? string.Empty,
                            requestApproval,
                            cancellationToken);
                        output.Add(type.Message);
                        stepSucceeded = type.Success;
                        hasFailure |= !type.Success;
                        break;

                    case DesktopTaskStepKind.ListTextFiles:
                        progress?.Invoke($"Listing .txt files in {step.TargetApp}…");
                        var listing = DesktopFileService.ListTextFiles(
                            step.TargetApp ?? string.Empty, cancellationToken);
                        output.Add(listing.Message);
                        stepSucceeded = listing.Success;
                        hasFailure |= !listing.Success;
                        break;

                    case DesktopTaskStepKind.ReadTextFile:
                        progress?.Invoke($"Preparing to read {step.TargetName}…");
                        var read = DesktopFileService.ReadTextFile(
                            step.TargetApp ?? string.Empty,
                            step.TargetName ?? string.Empty,
                            requestApproval,
                            cancellationToken);
                        output.Add(read.Message);
                        stepSucceeded = read.Success;
                        hasFailure |= !read.Success;
                        break;

                    case DesktopTaskStepKind.CreateTextFile:
                        progress?.Invoke($"Preparing a new text file in {step.TargetApp}…");
                        var file = DesktopFileService.CreateTextFile(
                            step.TargetApp ?? string.Empty, step.TargetName ?? string.Empty,
                            step.InputText ?? string.Empty, requestApproval, cancellationToken);
                        output.Add(file.Message);
                        stepSucceeded = file.Success;
                        hasFailure |= !file.Success;
                        break;

                    case DesktopTaskStepKind.LaunchApplication:
                        cancellationToken.ThrowIfCancellationRequested();
                        if (string.IsNullOrWhiteSpace(step.Executable))
                        {
                            output.Add($"Skipped {step.Description}: no executable was configured.");
                            hasFailure = true;
                            stepSucceeded = false;
                            break;
                        }

                        progress?.Invoke(step.Description + "…");
                        var process = Process.Start(new ProcessStartInfo
                        {
                            FileName = step.Executable,
                            UseShellExecute = true
                        });

                        if (process is null)
                        {
                            output.Add($"{step.Description}: Windows did not return a process handle.");
                            hasFailure = true;
                            stepSucceeded = false;
                        }
                        else
                        {
                            output.Add($"{step.Description}: launch request sent to Windows.");
                            process.Dispose();
                        }
                        break;
                }

                if (!AuditLogService.TryRecord(step, stepSucceeded ? "succeeded" : "not_completed"))
                {
                    output.Add("AURIX could not record this action's outcome in its local audit log.");
                    hasFailure = true;
                }
            }
            catch (OperationCanceledException)
            {
                AuditLogService.TryRecord(step, "cancelled");
                return new DesktopTaskResult(false, true, Join(output, "Task stopped."));
            }
            catch (Exception ex)
            {
                AuditLogService.TryRecord(step, "failed");
                output.Add($"{step.Description}: failed — {ex.Message}");
                hasFailure = true;
            }
        }

        return new DesktopTaskResult(!hasFailure, false, Join(output, "Task finished."));
    }

    private static string Join(IEnumerable<string> lines, string fallback)
    {
        var result = string.Join(Environment.NewLine, lines);
        return string.IsNullOrWhiteSpace(result) ? fallback : result;
    }
}
