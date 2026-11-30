using Aurix.Desktop;
using Aurix.Desktop.Services;

var passed = 0;
var failed = 0;

Check("OBS WebSocket v5 authentication matches the published protocol example",
    ObsWebSocketClient.ComputeAuthenticationResponse(
        "supersecretpassword",
        "lM1GncleQOaCu9lT1yeUZhFYnqhsLLP1G5lAGo3ixaI=",
        "+IxH4CnCiqpX1rM9scsNynZzbOe4KhDeYcTNS3PDaeY=") ==
    "1Ct943GAT+6YQUUX47Ia/ncufilbe6+oD6lY+5kaCu4=");

void Check(string name, bool condition)
{
    if (!condition)
    {
        failed++;
        Console.Error.WriteLine("FAIL " + name);
        return;
    }

    passed++;
    Console.WriteLine("PASS " + name);
}

void Reject(string name, string json, string userPrompt)
{
    try
    {
        _ = AiDesktopCommandParser.Parse(json, userPrompt);
        Check(name, false);
    }
    catch (InvalidOperationException)
    {
        Check(name, true);
    }
}

void RejectWithEnvironment(string name, string json, string userPrompt, DesktopEnvironmentSnapshot environment)
{
    try
    {
        _ = AiDesktopCommandParser.Parse(json, userPrompt, environment);
        Check(name, false);
    }
    catch (InvalidOperationException)
    {
        Check(name, true);
    }
}

var answer = AiDesktopCommandParser.Parse(
    """{"type":"answer","message":"Hello."}""",
    "What can you help me do?");
Check("plain answer accepted", !answer.IsPlan && answer.Message == "Hello." && answer.Plan is null);

var fencedJson = string.Join(Environment.NewLine,
    "```json",
    "{\"type\":\"answer\",\"message\":\"Hello from a local model.\"}",
    "```");
var fencedAnswer = AiDesktopCommandParser.Parse(fencedJson, "What can you help me do?");
Check("fenced JSON answer accepted", !fencedAnswer.IsPlan && fencedAnswer.Message == "Hello from a local model.");

var speakable = SpeechTextFormatter.ToSpeakableText("**Ready.** [Open settings](https://example.com) and `save` it.");
Check("spoken answer removes markdown and raw URLs",
    speakable.Contains("Ready.") && speakable.Contains("Open settings") &&
    !speakable.Contains("https://") && !speakable.Contains("**"));

var overlayHtml = StudioOverlayService.RenderLowerThird(
    "<script>alert(1)</script>", "Welcome & enjoy", "Gold");
Check("overlay title and subtitle are HTML encoded",
    overlayHtml.Contains("&lt;script&gt;alert(1)&lt;/script&gt;") &&
    overlayHtml.Contains("Welcome &amp; enjoy") &&
    !overlayHtml.Contains("<script>alert(1)</script>"));
Check("overlay renderer uses fixed selected theme palette",
    overlayHtml.Contains("#F4C66A") && overlayHtml.Contains("#191B24"));
var oversizedOverlayRejected = false;
try
{
    _ = StudioOverlayService.RenderLowerThird(new string('A', 81), "", "Azure");
}
catch (ArgumentException)
{
    oversizedOverlayRejected = true;
}
Check("overlay renderer rejects an oversized title", oversizedOverlayRejected);


Check("AURIX wake phrase accepted without clap", WakePhrasePolicy.IsAccepted("AURIX", 0.65));
Check("Hey AURIX wake phrase accepted without clap", WakePhrasePolicy.IsAccepted("Hey AURIX", 0.65));
Check("wake phrase punctuation is normalized", WakePhrasePolicy.IsAccepted("AURIX.", 0.65));
Check("wake phrase matching is case-insensitive", WakePhrasePolicy.IsAccepted("hey aurix", 0.65));
Check("ordinary speech cannot wake AURIX", !WakePhrasePolicy.IsAccepted("open calculator", 0.95));
Check("low-confidence wake phrase is rejected", !WakePhrasePolicy.IsAccepted("AURIX", 0.20));
Check("invalid wake confidence is rejected", !WakePhrasePolicy.IsAccepted("AURIX", double.NaN));
Check("common Orix pronunciation is accepted", WakePhrasePolicy.IsAccepted("ORIX", 0.65));
Check("Hey Auricks pronunciation is accepted", WakePhrasePolicy.IsAccepted("Hey AURICKS", 0.65));

var launch = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Open Calculator","steps":[{"kind":"launch_application","app":"Calculator"}]}""",
    "Open Calculator");
var localClose = DesktopTaskPlanner.CreatePlan("Close Notepad");
Check("explicit local app close parsed", localClose.IsValid &&
    localClose.Steps.Single().Kind == DesktopTaskStepKind.CloseApplication &&
    localClose.Steps[0].TargetApp == "Notepad");
var browserClose = DesktopTaskPlanner.CreatePlan("Close Edge");
Check("browser close excluded from preview planner", !browserClose.IsValid);
Check("allowlisted application launch accepted",
    launch.IsPlan && launch.Plan?.Steps.Count == 1 &&
    launch.Plan.Steps[0].Kind == DesktopTaskStepKind.LaunchApplication &&
    launch.Plan.Steps[0].Executable == "calc.exe");

var createFilePlan = DesktopTaskPlanner.CreatePlan(
    @"Create a text file named ""aurix-notes.txt"" on Desktop with content ""My project notes""");
Check("explicit Desktop text-file creation plan accepted",
    createFilePlan.IsValid &&
    createFilePlan.Steps.Single().Kind == DesktopTaskStepKind.CreateTextFile &&
    createFilePlan.Steps[0].TargetApp == "Desktop" &&
    createFilePlan.Steps[0].TargetName == "aurix-notes.txt" &&
    createFilePlan.Steps[0].InputText == "My project notes");
Check("text-file planner rejects an arbitrary path",
    !DesktopTaskPlanner.CreatePlan(
        @"Create a text file named ""..\outside.txt"" on Desktop with content ""No""").IsValid);
Check("Desktop file service accepts plain text filenames",
    DesktopFileService.IsAllowedFileName("meeting-notes.txt"));
Check("Desktop file service rejects path separators",
    !DesktopFileService.IsAllowedFileName(@"..\outside.txt"));
Check("Desktop file service rejects non-text extensions",
    !DesktopFileService.IsAllowedFileName("notes.exe"));
Check("Desktop file service rejects reserved device names",
    !DesktopFileService.IsAllowedFileName("CON.txt"));
Check("Desktop file service limits destinations",
    DesktopFileService.IsSupportedFolder("Desktop") &&
    DesktopFileService.IsSupportedFolder("Documents") &&
    !DesktopFileService.IsSupportedFolder("Downloads"));
Check("credential-like file names are detected",
    DesktopFileService.IsCredentialLikeFileName("passwords.txt") &&
    DesktopFileService.IsCredentialLikeFileName("api-token.txt") &&
    !DesktopFileService.IsCredentialLikeFileName("meeting-notes.txt"));

var fileCreateProposal = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Create notes","steps":[{"kind":"create_text_file","folder":"Desktop","filename":"aurix-notes.txt","content":"My project notes"}]}""",
    @"Create a text file named ""aurix-notes.txt"" on Desktop with content ""My project notes""");
Check("AI-proposed text-file creation accepted only for the exact request",
    fileCreateProposal.Plan?.Steps.Single().Kind == DesktopTaskStepKind.CreateTextFile &&
    fileCreateProposal.Plan.Steps[0].InputText == "My project notes");

var listTextFilesPlan = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"List text files","steps":[{"kind":"list_text_files","folder":"Documents"}]}""",
    "List text files in Documents");
Check("explicit Documents text-file listing accepted",
    listTextFilesPlan.Plan?.Steps.Single().Kind == DesktopTaskStepKind.ListTextFiles &&
    listTextFilesPlan.Plan.Steps[0].TargetApp == "Documents");

var readTextFilePlan = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Read notes","steps":[{"kind":"read_text_file","folder":"Documents","filename":"notes.txt"}]}""",
    "Read \"notes.txt\" in Documents");
Check("exact .txt file read from a named safe folder accepted",
    readTextFilePlan.Plan?.Steps.Single().Kind == DesktopTaskStepKind.ReadTextFile &&
    readTextFilePlan.Plan.Steps[0].TargetName == "notes.txt" &&
    readTextFilePlan.Plan.Steps[0].TargetApp == "Documents");

Reject("text-file read requires exact folder",
    """{"type":"desktop_plan","summary":"Read notes","steps":[{"kind":"read_text_file","folder":"Documents","filename":"notes.txt"}]}""",
    "Read \"notes.txt\"");
Reject("credential-like filename cannot be read",
    """{"type":"desktop_plan","summary":"Read password","steps":[{"kind":"read_text_file","folder":"Documents","filename":"passwords.txt"}]}""",
    "Read \"passwords.txt\" in Documents");
Reject("text-file listing cannot target an arbitrary folder",
    """{"type":"desktop_plan","summary":"List files","steps":[{"kind":"list_text_files","folder":"Downloads"}]}""",
    "List text files in Downloads");
Reject("AI cannot invent the content of a new file",
    """{"type":"desktop_plan","summary":"Create notes","steps":[{"kind":"create_text_file","folder":"Desktop","filename":"aurix-notes.txt","content":"Invented notes"}]}""",
    @"Create a text file named ""aurix-notes.txt"" on Desktop with content ""My project notes""");
Reject("AI cannot create a file without an explicit user request",
    """{"type":"desktop_plan","summary":"Create notes","steps":[{"kind":"create_text_file","folder":"Desktop","filename":"aurix-notes.txt","content":"My project notes"}]}""",
    "Please organise my computer");
Reject("AI file creation rejects arbitrary folder paths",
    """{"type":"desktop_plan","summary":"Create notes","steps":[{"kind":"create_text_file","folder":"C:\\Temp","filename":"aurix-notes.txt","content":"My project notes"}]}""",
    @"Create a text file named ""aurix-notes.txt"" on Desktop with content ""My project notes""");

var roamingPoints = CompanionRoamingPolicy.CreateWaypoints(0, 0, 1366, 768, 320, 500, 14);
Check("desktop roaming policy generates four edge stations", roamingPoints.Count == 4);
Check("desktop roaming stations stay inside the work area",
    roamingPoints.All(point => point.Left >= 14 && point.Top >= 14 &&
        point.Left + 320 <= 1352 && point.Top + 500 <= 754));

var closeProposal = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Close Notepad","steps":[{"kind":"close_application","app":"Notepad"}]}""",
    "Close Notepad");
Check("explicit graceful local app-close proposal accepted",
    closeProposal.Plan?.Steps.Single().Kind == DesktopTaskStepKind.CloseApplication &&
    closeProposal.Plan.Steps[0].TargetApp == "Notepad");

Reject("unrequested graceful app close rejected",
    """{"type":"desktop_plan","summary":"Close Notepad","steps":[{"kind":"close_application","app":"Notepad"}]}""",
    "Open Notepad");

Reject("browser close proposal rejected",
    """{"type":"desktop_plan","summary":"Close Edge","steps":[{"kind":"close_application","app":"Microsoft Edge"}]}""",
    "Close Microsoft Edge");
Reject("unrequested app launch rejected",
    """{"type":"desktop_plan","summary":"Open another app","steps":[{"kind":"launch_application","app":"Discord"}]}""",
    "Open Calculator");
Reject("app mention without launch request rejected",
    """{"type":"desktop_plan","summary":"Open Discord","steps":[{"kind":"launch_application","app":"Discord"}]}""",
    "Discord is installed on this computer");
Reject("negated app launch rejected",
    """{"type":"desktop_plan","summary":"Open Calculator","steps":[{"kind":"launch_application","app":"Calculator"}]}""",
    "Do not open Calculator");

var inspection = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Inspect open windows","steps":[{"kind":"inspect_windows"}]}""",
    "Show me the open windows");
Check("read-only window inspection accepted",
    inspection.Plan?.Steps.Single().Kind == DesktopTaskStepKind.InspectWindows);

Reject("unrequested open-window inspection rejected",
    """{"type":"desktop_plan","summary":"Inspect open windows","steps":[{"kind":"inspect_windows"}]}""",
    "Open Calculator");
Reject("negated open-window inspection rejected",
    """{"type":"desktop_plan","summary":"Inspect open windows","steps":[{"kind":"inspect_windows"}]}""",
    "Do not show the open windows");

var inspectControls = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Inspect controls","steps":[{"kind":"inspect_controls","app":"Notepad"}]}""",
    "Inspect controls in Notepad");
Check("explicit control inspection accepted",
    inspectControls.Plan?.Steps.Single().Kind == DesktopTaskStepKind.InspectControls);

Reject("unrequested control inspection rejected",
    """{"type":"desktop_plan","summary":"Inspect controls","steps":[{"kind":"inspect_controls","app":"Notepad"}]}""",
    "Open Notepad");

var clickJson =
    """{"type":"desktop_plan","summary":"Save a file","steps":[{"kind":"click_button","app":"Notepad","button":"Save"}]}""";
var click = AiDesktopCommandParser.Parse(clickJson, "Click the Save button in Notepad");
Check("explicitly named non-external button proposal accepted",
    click.Plan?.Steps.Single().Kind == DesktopTaskStepKind.ClickButton &&
    click.Plan.Steps[0].TargetName == "Save");

var paintClick = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Select the brush tool","steps":[{"kind":"click_button","app":"Paint","button":"Brush"}]}""",
    "Click the Brush button in Paint");
Check("explicit local Paint button action accepted",
    paintClick.Plan?.Steps.Single().TargetApp == "Paint" &&
    paintClick.Plan.Steps[0].TargetName == "Brush");

var observedDesktop = new DesktopEnvironmentSnapshot(new[]
{
    new ObservedDesktopWindow("Settings - Display", "SystemSettings", 1234, new[]
    {
        new ObservedDesktopControl("Advanced display", "TabItem", "advancedDisplay"),
        new ObservedDesktopControl("Apply", "Button", "applyButton"),
        new ObservedDesktopControl("Find a setting", "Edit", "searchBox")
    }),
    new ObservedDesktopWindow("Notes - Notepad", "notepad", 5678, new[]
    {
        new ObservedDesktopControl("Text Editor", "Edit", "textEditor")
    })
});

var boundedDesktopContext = observedDesktop.ToPromptContext();
Check("desktop context is bounded for small local models",
    boundedDesktopContext.Length <= 2_200 &&
    boundedDesktopContext.Contains("Settings - Display") &&
    boundedDesktopContext.Contains("Advanced display"));

var scrollPlan = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Scroll down","steps":[{"kind":"press_shortcut","app":"window:Settings - Display","shortcut":"PAGEDOWN"}]}""",
    "Scroll down on the open Settings page",
    observedDesktop);
Check("natural scroll-down request maps to a validated page-down action",
    scrollPlan.Plan?.Steps.Single().Kind == DesktopTaskStepKind.PressShortcut &&
    scrollPlan.Plan.Steps[0].TargetName == "PAGEDOWN" &&
    DesktopInteractionService.IsApprovedShortcut("PAGEDOWN"));

var scrollUpPlan = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Scroll up","steps":[{"kind":"press_shortcut","app":"window:Settings - Display","shortcut":"PAGEUP"}]}""",
    "Scroll up on the open Settings page",
    observedDesktop);
Check("natural scroll-up request maps to a validated page-up action",
    scrollUpPlan.Plan?.Steps.Single().TargetName == "PAGEUP" &&
    DesktopInteractionService.IsApprovedShortcut("PAGEUP"));

var visualStudioCodeLaunch = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Open Visual Studio Code","steps":[{"kind":"launch_application","app":"Visual Studio Code"}]}""",
    "Open VS Code");
Check("expanded application catalog accepts an explicit VS Code launch",
    visualStudioCodeLaunch.Plan?.Steps.Single().Kind == DesktopTaskStepKind.LaunchApplication &&
    visualStudioCodeLaunch.Plan.Steps[0].Executable == "code.exe");

var settingsLaunch = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Open Settings","steps":[{"kind":"launch_application","app":"Settings"}]}""",
    "Open Windows Settings");
Check("Windows Settings can be launched through its registered URI",
    settingsLaunch.Plan?.Steps.Single().Executable == "ms-settings:");

var browserNavigation = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Open example.com","steps":[{"kind":"navigate_browser","app":"Google Chrome","url":"https://example.com"}]}""",
    "Open https://example.com in Chrome");
Check("explicit user-supplied website navigation is accepted",
    browserNavigation.Plan?.Steps.Single().Kind == DesktopTaskStepKind.NavigateBrowser &&
    browserNavigation.Plan.Steps[0].TargetApp == "Google Chrome" &&
    browserNavigation.Plan.Steps[0].InputText == "https://example.com/");

Reject("browser navigation cannot invent an unrelated destination",
    """{"type":"desktop_plan","summary":"Open another site","steps":[{"kind":"navigate_browser","app":"Google Chrome","url":"https://evil.example"}]}""",
    "Open example.com in Chrome");
Reject("browser navigation rejects non-web URL schemes",
    """{"type":"desktop_plan","summary":"Open local file","steps":[{"kind":"navigate_browser","app":"Google Chrome","url":"file:///C:/Windows/win.ini"}]}""",
    "Open file:///C:/Windows/win.ini in Chrome");
Reject("browser navigation rejects loopback destinations",
    """{"type":"desktop_plan","summary":"Open local service","steps":[{"kind":"navigate_browser","app":"Google Chrome","url":"http://127.0.0.1:4317"}]}""",
    "Open http://127.0.0.1:4317 in Chrome");

var observedControlPlan = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Open advanced display","steps":[{"kind":"activate_control","app":"window:Settings - Display","control":"Advanced display"}]}""",
    "Open the advanced display section in the visible Settings window",
    observedDesktop);
Check("AI can choose an observed control without user naming its exact label",
    observedControlPlan.Plan?.Steps.Single().TargetName == "Advanced display");

var observedSearchPlan = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Search settings","steps":[{"kind":"type_text","app":"window:Settings - Display","control":"Find a setting","text":"Night light"}]}""",
    "Search Settings for Night light",
    observedDesktop);
Check("AI can fill an observed search field with the user's search phrase",
    observedSearchPlan.Plan?.Steps.Single().InputText == "Night light");

var draftedTextPlan = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Draft a note","steps":[{"kind":"type_text","app":"Notepad","control":"Text Editor","text":"Hello. Here is the draft you requested."}]}""",
    "Draft a short note in Notepad",
    observedDesktop);
Check("AI may prepare draft text for an observed editor when user asks to draft",
    draftedTextPlan.Plan?.Steps.Single().InputText == "Hello. Here is the draft you requested.");

RejectWithEnvironment("AI cannot target a control absent from the desktop observation",
    """{"type":"desktop_plan","summary":"Open settings item","steps":[{"kind":"activate_control","app":"window:Settings - Display","control":"Unknown control"}]}""",
    "Open the advanced display section in the visible Settings window",
    observedDesktop);

RejectWithEnvironment("AI cannot target a window absent from the desktop observation",
    """{"type":"desktop_plan","summary":"Open unknown window item","steps":[{"kind":"activate_control","app":"window:Not Observed","control":"Advanced display"}]}""",
    "Open the advanced display section",
    observedDesktop);

RejectWithEnvironment("AI cannot fill a sensitive observed field",
    """{"type":"desktop_plan","summary":"Enter secret","steps":[{"kind":"type_text","app":"Notepad","control":"Password","text":"1234"}]}""",
    "Enter 1234 into the password field in Notepad",
    new DesktopEnvironmentSnapshot(new[]
    {
        new ObservedDesktopWindow("Notes - Notepad", "notepad", 5678, new[]
        {
            new ObservedDesktopControl("Password", "Edit", "password")
        })
    }));

var genericWindowClick = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Open a section","steps":[{"kind":"click_button","app":"window:Settings - Display","button":"Open"}]}""",
    "Click the Open button in Settings - Display");
Check("exact visible window title enables approved UI automation",
    genericWindowClick.Plan?.Steps.Single().TargetApp == "window:Settings - Display" &&
    genericWindowClick.Plan.Steps[0].TargetName == "Open");

var genericWindowType = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Enter a search","steps":[{"kind":"type_text","app":"window:Settings - Display","control":"Search","text":"Hello"}]}""",
    "Type Hello into Search in Settings - Display");
Check("exact user text can target a named non-sensitive field in another window",
    genericWindowType.Plan?.Steps.Single().Kind == DesktopTaskStepKind.TypeText &&
    genericWindowType.Plan.Steps[0].TargetApp == "window:Settings - Display" &&
    genericWindowType.Plan.Steps[0].InputText == "Hello");

var activateDisplayTab = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Open display settings","steps":[{"kind":"activate_control","app":"window:Settings - Display","control":"Advanced display"}]}""",
    "Select the Advanced display tab in Settings - Display");
Check("exact named tab can be activated in a visible window",
    activateDisplayTab.Plan?.Steps.Single().Kind == DesktopTaskStepKind.ActivateControl &&
    activateDisplayTab.Plan.Steps[0].TargetName == "Advanced display");

var saveShortcut = AiDesktopCommandParser.Parse(
    """{"type":"desktop_plan","summary":"Save the document","steps":[{"kind":"press_shortcut","app":"Notepad","shortcut":"CTRL+S"}]}""",
    "Press Ctrl+S in Notepad");
Check("explicit approved keyboard shortcut accepted",
    saveShortcut.Plan?.Steps.Single().Kind == DesktopTaskStepKind.PressShortcut &&
    saveShortcut.Plan.Steps[0].TargetName == "CTRL+S");

Reject("keyboard shortcut cannot target an unnamed window",
    """{"type":"desktop_plan","summary":"Save the document","steps":[{"kind":"press_shortcut","app":"window:Notes - Editor","shortcut":"CTRL+S"}]}""",
    "Press Ctrl+S");
Reject("unapproved system shortcut rejected",
    """{"type":"desktop_plan","summary":"Open security screen","steps":[{"kind":"press_shortcut","app":"Notepad","shortcut":"CTRL+ALT+DELETE"}]}""",
    "Press Ctrl+Alt+Delete in Notepad");

Reject("control activation requires exact visible window title",
    """{"type":"desktop_plan","summary":"Open display settings","steps":[{"kind":"activate_control","app":"window:Settings - Display","control":"Advanced display"}]}""",
    "Select the Advanced display tab");
Reject("sensitive or external-impact control activation rejected",
    """{"type":"desktop_plan","summary":"Send a message","steps":[{"kind":"activate_control","app":"window:Discord - Chat","control":"Send"}]}""",
    "Click the Send button in Discord - Chat");



var multilinePrompt = "Type \"Hello\nWorld\" into \"Text Editor\" in Notepad";
var typeJson =
    """{"type":"desktop_plan","summary":"Enter supplied text","steps":[{"kind":"type_text","app":"Notepad","control":"Text Editor","text":"Hello\nWorld"}]}""";
var type = AiDesktopCommandParser.Parse(typeJson, multilinePrompt);
Check("exact user-provided multiline text and field accepted",
    type.Plan?.Steps.Single().Kind == DesktopTaskStepKind.TypeText &&
    type.Plan.Steps[0].InputText == "Hello\nWorld");

Reject("external send button rejected",
    """{"type":"desktop_plan","summary":"Send a message","steps":[{"kind":"click_button","app":"Notepad","button":"Send"}]}""",
    "Click the Send button in Notepad");
Reject("external publish button rejected",
    """{"type":"desktop_plan","summary":"Publish","steps":[{"kind":"click_button","app":"Notepad","button":"Publish"}]}""",
    "Click the Publish button in Notepad");
Reject("payment action button rejected",
    """{"type":"desktop_plan","summary":"Pay","steps":[{"kind":"click_button","app":"Notepad","button":"Pay now"}]}""",
    "Click the Pay now button in Notepad");
Reject("external action button rejected in generic window",
    """{"type":"desktop_plan","summary":"Send","steps":[{"kind":"click_button","app":"window:Discord - Chat","button":"Send"}]}""",
    "Click the Send button in Discord - Chat");
Reject("generic window title must be explicitly named",
    """{"type":"desktop_plan","summary":"Open a section","steps":[{"kind":"click_button","app":"window:Settings - Display","button":"Open"}]}""",
    "Click the Open button in Settings");
Reject("browser button action rejected",
    """{"type":"desktop_plan","summary":"Open a website","steps":[{"kind":"click_button","app":"Microsoft Edge","button":"Open"}]}""",
    "Click Open in Microsoft Edge");

Reject("Paint text entry stays blocked",
    """{"type":"desktop_plan","summary":"Enter text","steps":[{"kind":"type_text","app":"Paint","control":"Text Editor","text":"Hello"}]}""",
    "Type Hello into Text Editor in Paint");
Reject("messaging text entry rejected",
    """{"type":"desktop_plan","summary":"Write a message","steps":[{"kind":"type_text","app":"Discord","control":"Message","text":"Hello"}]}""",
    "Type Hello into Message in Discord");
Reject("unsupported application rejected",
    """{"type":"desktop_plan","summary":"Open an app","steps":[{"kind":"launch_application","app":"UnknownApp"}]}""",
    "Open UnknownApp");
Reject("arbitrary shell action rejected",
    """{"type":"desktop_plan","summary":"Run a command","steps":[{"kind":"run_shell","command":"whoami"}]}""",
    "Run whoami");
Reject("unknown step property rejected",
    """{"type":"desktop_plan","summary":"Launch","steps":[{"kind":"launch_application","app":"Notepad","arguments":"anything"}]}""",
    "Open Notepad");
Reject("duplicate JSON property rejected",
    """{"type":"answer","type":"desktop_plan","message":"Ambiguous"}""",
    "What can you help me do?");
Reject("more than five steps rejected",
    """{"type":"desktop_plan","summary":"Too many","steps":[{"kind":"inspect_windows"},{"kind":"inspect_windows"},{"kind":"inspect_windows"},{"kind":"inspect_windows"},{"kind":"inspect_windows"},{"kind":"inspect_windows"}]}""",
    "Inspect my open windows");
Reject("empty action plan rejected",
    """{"type":"desktop_plan","summary":"Empty","steps":[]}""",
    "Inspect my open windows");
Reject("NUL in proposed text rejected",
    """{"type":"desktop_plan","summary":"Type text","steps":[{"kind":"type_text","app":"Notepad","control":"Text Editor","text":"bad\u0000text"}]}""",
    "Type bad\u0000text into Text Editor in Notepad");
Reject("non-JSON response rejected", """not JSON""", "Hello");

Reject("button not explicitly named by user rejected", clickJson, "Open Notepad");
Reject("mentioning a button without asking to click rejected",
    """{"type":"desktop_plan","summary":"Save a file","steps":[{"kind":"click_button","app":"Notepad","button":"Save"}]}""",
    "The Save button is visible in Notepad");
Reject("click target must be Notepad in the same request clause",
    """{"type":"desktop_plan","summary":"Open a website","steps":[{"kind":"click_button","app":"Notepad","button":"Open"}]}""",
    "Click Open in Microsoft Edge. Notepad is open too");
Reject("text not supplied by user rejected", typeJson, "Type text into Text Editor in Notepad");
Reject("disconnected type verb and value rejected",
    """{"type":"desktop_plan","summary":"Enter supplied text","steps":[{"kind":"type_text","app":"Notepad","control":"Text Editor","text":"Hello"}]}""",
    "I can type. Hello is a greeting. Text Editor in Notepad");
Reject("editable field not named by user rejected",
    """{"type":"desktop_plan","summary":"Enter supplied text","steps":[{"kind":"type_text","app":"Notepad","control":"Text Editor","text":"Hello"}]}""",
    "Type Hello into Notepad");
Reject("button name must match the complete spoken label",
    """{"type":"desktop_plan","summary":"Save a file","steps":[{"kind":"click_button","app":"Notepad","button":"Save"}]}""",
    "Click the Save As button in Notepad");
Reject("field name must match the complete spoken label",
    """{"type":"desktop_plan","summary":"Enter supplied text","steps":[{"kind":"type_text","app":"Notepad","control":"Text","text":"Hello"}]}""",
    "Type Hello into Text Editor in Notepad");
Reject("entered text must match the complete supplied value",
    """{"type":"desktop_plan","summary":"Enter supplied text","steps":[{"kind":"type_text","app":"Notepad","control":"Text Editor","text":"Hello"}]}""",
    "Type Hello World into Text Editor in Notepad");
Reject("Notepad target not named by user rejected",
    """{"type":"desktop_plan","summary":"Enter supplied text","steps":[{"kind":"type_text","app":"Notepad","control":"Text Editor","text":"Hello"}]}""",
    "Type Hello into Text Editor");
Reject("negated text-entry request rejected",
    """{"type":"desktop_plan","summary":"Enter supplied text","steps":[{"kind":"type_text","app":"Notepad","control":"Text Editor","text":"Hello"}]}""",
    "Do not type Hello into Text Editor in Notepad");
Reject("negated click request rejected",
    """{"type":"desktop_plan","summary":"Save a file","steps":[{"kind":"click_button","app":"Notepad","button":"Save"}]}""",
    "I don't want you to click Save in Notepad");
Reject("negated text-entry request with conversational wording rejected",
    """{"type":"desktop_plan","summary":"Enter supplied text","steps":[{"kind":"type_text","app":"Notepad","control":"Text Editor","text":"Hello"}]}""",
    "I don't want you to type Hello into Text Editor in Notepad");



Check("orb opens after wake phrase", 
    VoiceOrbStatusPolicy.Classify("AURIX heard you. Listening for your instruction…") == VoiceOrbDisposition.Listening);
Check("orb stays visible for the natural wake greeting",
    VoiceOrbStatusPolicy.Classify("AURIX is here. What are we working on?") == VoiceOrbDisposition.Listening);
Check("orb shows partial speech while listening",
    VoiceOrbStatusPolicy.Classify("Hearing: open Notepad") == VoiceOrbDisposition.Listening);
Check("orb appears while Windows is checking a partial wake phrase",
    VoiceOrbStatusPolicy.Classify("Checking wake phrase: hey") == VoiceOrbDisposition.Listening);
Check("orb switches to thinking after recognised speech",
    VoiceOrbStatusPolicy.Classify("I heard: open Notepad") == VoiceOrbDisposition.Thinking);
Check("orb closes after command silence timeout",
    VoiceOrbStatusPolicy.Classify("No speech detected within 6 seconds. The orb is closing.") == VoiceOrbDisposition.Hide);
Check("orb returns to the compact gyroscope after conversation silence",
    VoiceOrbStatusPolicy.Classify("Conversation ended after silence. Say Hey AURIX to wake me again.") == VoiceOrbDisposition.Hide);
Check("orb closes when speech cannot be transcribed",
    VoiceOrbStatusPolicy.Classify("I heard speech, but couldn't recognise the instruction clearly.") == VoiceOrbDisposition.Hide);
Check("orb closes when hands-free is paused",
    VoiceOrbStatusPolicy.Classify("AURIX wake-word listening is paused.") == VoiceOrbDisposition.Hide);

var taskRuns = new TaskRunCoordinator();
var firstRun = taskRuns.BeginRun();
Check("first desktop task becomes active", taskRuns.IsCurrent(firstRun));
var secondRun = taskRuns.BeginRun();
Check("new desktop task cancels the previous task", firstRun.IsCancellationRequested);
Check("new desktop task becomes active", taskRuns.IsCurrent(secondRun));
taskRuns.CompleteRun(firstRun);
Check("older task completion cannot clear the newer task", taskRuns.IsCurrent(secondRun));
taskRuns.CancelCurrent();
Check("emergency stop cancels the active task", secondRun.IsCancellationRequested);
taskRuns.CompleteRun(secondRun);
Check("completed desktop task is no longer active", !taskRuns.IsCurrent(secondRun));

var testPairingToken = "aurix-test-" + Guid.NewGuid().ToString("N");
try
{
    CompanionSettingsStore.SaveToken(testPairingToken);
    Check("pairing token is stored for the current Windows user",
        CompanionSettingsStore.LoadToken() == testPairingToken);
    Check("disconnect removes the saved pairing token",
        CompanionSettingsStore.ClearToken());
    Check("disconnected pairing token can no longer be loaded",
        string.IsNullOrEmpty(CompanionSettingsStore.LoadToken()));
}
catch (Exception ex)
{
    Check("pairing token save/disconnect round-trip", false);
    Console.Error.WriteLine("Pairing token persistence test error: " + ex.GetType().Name);
}
finally
{
    _ = CompanionSettingsStore.ClearToken();
}

if (failed > 0)
{
    Console.Error.WriteLine($"{failed} of {passed + failed} proposal-policy checks failed.");
    return 1;
}

Console.WriteLine($"All {passed} proposal-policy checks passed.");
return 0;
