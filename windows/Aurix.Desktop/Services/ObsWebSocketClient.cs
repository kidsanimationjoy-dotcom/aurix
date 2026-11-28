using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Aurix.Desktop.Services;

public sealed record ObsInputInfo(string Name, string Kind);
public sealed record ObsSceneItem(int Id, string Name, bool Enabled);
public sealed record ObsTransitionInfo(string Name, string Kind);
public sealed record ObsTransitionState(string Name, int? DurationMilliseconds, bool IsConfigurable);
public sealed record ObsPerformanceStats(double CpuUsagePercent, double MemoryUsageMb, double AvailableDiskSpaceGb, double ActiveFps, double AverageFrameRenderTimeMs, long RenderSkippedFrames, long RenderTotalFrames, long OutputSkippedFrames, long OutputTotalFrames);

/// <summary>
/// Small, local OBS WebSocket v5 client. It only exposes named OBS operations;
/// credentials are held in memory for this connection and are never logged or persisted.
/// </summary>
public sealed class ObsWebSocketClient : IAsyncDisposable
{
    private const int RpcVersion = 1;
    private const int MaximumMessageBytes = 1024 * 1024;
    private readonly SemaphoreSlim _requestGate = new(1, 1);
    private ClientWebSocket? _socket;

    public bool IsConnected => _socket?.State == WebSocketState.Open;

    public async Task ConnectAsync(Uri endpoint, string password, CancellationToken cancellationToken = default)
    {
        if (endpoint is null || (endpoint.Scheme != "ws" && endpoint.Scheme != "wss"))
            throw new ArgumentException("Use a ws:// or wss:// OBS WebSocket address.", nameof(endpoint));

        if (endpoint.Scheme == "ws")
        {
            var isLocalhost = endpoint.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
            var isLoopbackIp = IPAddress.TryParse(endpoint.Host, out var address) && IPAddress.IsLoopback(address);
            if (!isLocalhost && !isLoopbackIp)
                throw new InvalidOperationException("For safety, an unencrypted OBS connection must use localhost or a loopback IP. Use wss:// for a remote endpoint.");
        }

        if (password.Length > 512)
            throw new ArgumentException("OBS password is too long.", nameof(password));

        await DisconnectAsync();
        var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            await socket.ConnectAsync(endpoint, timeout.Token);

            using var hello = await ReceiveJsonAsync(socket, timeout.Token);
            var root = hello.RootElement;
            if (GetInt(root, "op") != 0 || !root.TryGetProperty("d", out var helloData))
                throw new InvalidOperationException("OBS did not send a valid WebSocket Hello message.");

            string? authentication = null;
            if (helloData.TryGetProperty("authentication", out var authData))
            {
                if (string.IsNullOrEmpty(password))
                    throw new InvalidOperationException("OBS requires a WebSocket password. Enter the password configured in OBS.");
                var salt = GetRequiredString(authData, "salt");
                var challenge = GetRequiredString(authData, "challenge");
                authentication = ComputeAuthenticationResponse(password, salt, challenge);
            }

            var identifyData = new Dictionary<string, object?>
            {
                ["rpcVersion"] = RpcVersion,
                ["eventSubscriptions"] = 0
            };
            if (authentication is not null)
                identifyData["authentication"] = authentication;

            await SendJsonAsync(socket, new { op = 1, d = identifyData }, timeout.Token);
            using var identified = await ReceiveJsonAsync(socket, timeout.Token);
            if (GetInt(identified.RootElement, "op") != 2)
                throw new InvalidOperationException("OBS did not confirm the WebSocket session. Check the password and OBS WebSocket settings.");

            _socket = socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public async Task<ObsPerformanceStats> GetPerformanceStatsAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendRequestAsync("GetStats", null, cancellationToken);
        var data = GetResponseData(response.RootElement);
        return new ObsPerformanceStats(
            ReadNumber(data, "cpuUsage"),
            ReadNumber(data, "memoryUsage"),
            ReadNumber(data, "availableDiskSpace"),
            ReadNumber(data, "activeFps"),
            ReadNumber(data, "averageFrameRenderTime"),
            ReadInteger(data, "renderSkippedFrames"),
            ReadInteger(data, "renderTotalFrames"),
            ReadInteger(data, "outputSkippedFrames"),
            ReadInteger(data, "outputTotalFrames"));
    }

    private static double ReadNumber(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
           value.TryGetDouble(out var number) && double.IsFinite(number)
            ? number
            : 0;

    private static long ReadInteger(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
           value.TryGetInt64(out var number) && number >= 0
            ? number
            : 0;
    public async Task<IReadOnlyList<string>> GetSceneNamesAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendRequestAsync("GetSceneList", null, cancellationToken);
        var names = new List<string>();
        if (TryGetResponseData(response.RootElement, out var data) &&
            data.TryGetProperty("scenes", out var scenes) &&
            scenes.ValueKind == JsonValueKind.Array)
        {
            foreach (var scene in scenes.EnumerateArray())
            {
                if (scene.TryGetProperty("sceneName", out var name) && name.ValueKind == JsonValueKind.String)
                {
                    var value = name.GetString();
                    if (!string.IsNullOrWhiteSpace(value))
                        names.Add(value);
                }
            }
        }
        return names;
    }

    public async Task<string> GetCurrentProgramSceneAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendRequestAsync("GetCurrentProgramScene", null, cancellationToken);
        var data = GetResponseData(response.RootElement);
        return data.TryGetProperty("currentProgramSceneName", out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    public async Task<string> GetStreamStatusAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendRequestAsync("GetStreamStatus", null, cancellationToken);
        var data = GetResponseData(response.RootElement);
        var active = data.TryGetProperty("outputActive", out var value) && value.ValueKind == JsonValueKind.True;
        return active ? "Streaming" : "Not streaming";
    }

    public async Task<string> GetRecordStatusAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendRequestAsync("GetRecordStatus", null, cancellationToken);
        var data = GetResponseData(response.RootElement);
        var active = data.TryGetProperty("outputActive", out var value) && value.ValueKind == JsonValueKind.True;
        return active ? "Recording" : "Not recording";
    }

    public async Task<IReadOnlyList<ObsInputInfo>> GetAudioInputsAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendRequestAsync("GetInputList", null, cancellationToken);
        var data = GetResponseData(response.RootElement);
        var inputs = new List<ObsInputInfo>();

        if (data.TryGetProperty("inputs", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var input in list.EnumerateArray())
            {
                var name = TryReadString(input, "inputName");
                var kind = TryReadString(input, "inputKind");
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                // Restrict the audio controls to known audio capture/output source kinds.
                if (kind.Contains("audio", StringComparison.OrdinalIgnoreCase) ||
                    kind.Contains("wasapi", StringComparison.OrdinalIgnoreCase) ||
                    kind.Contains("coreaudio", StringComparison.OrdinalIgnoreCase) ||
                    kind.Contains("pulse", StringComparison.OrdinalIgnoreCase) ||
                    kind.Contains("alsa", StringComparison.OrdinalIgnoreCase))
                    inputs.Add(new ObsInputInfo(name, kind));
            }
        }

        return inputs.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<bool> GetInputMuteAsync(string inputName, CancellationToken cancellationToken = default)
    {
        ValidateInputName(inputName);
        using var response = await SendRequestAsync("GetInputMute", new { inputName }, cancellationToken);
        var data = GetResponseData(response.RootElement);
        return data.TryGetProperty("inputMuted", out var value) && value.ValueKind == JsonValueKind.True;
    }

    public async Task SetInputMuteAsync(string inputName, bool muted, CancellationToken cancellationToken = default)
    {
        ValidateInputName(inputName);
        using var _ = await SendRequestAsync("SetInputMute", new { inputName, inputMuted = muted }, cancellationToken);
    }

    public async Task<double> GetInputVolumeAsync(string inputName, CancellationToken cancellationToken = default)
    {
        ValidateInputName(inputName);
        using var response = await SendRequestAsync("GetInputVolume", new { inputName }, cancellationToken);
        var data = GetResponseData(response.RootElement);
        if (!data.TryGetProperty("inputVolumeMul", out var value) ||
            value.ValueKind != JsonValueKind.Number ||
            !value.TryGetDouble(out var volume) ||
            !double.IsFinite(volume))
            throw new InvalidOperationException("OBS did not return a valid audio input volume.");
        return volume;
    }

    public async Task SetInputVolumeAsync(string inputName, double volumeMultiplier, CancellationToken cancellationToken = default)
    {
        ValidateInputName(inputName);
        // AURIX deliberately exposes a conservative 0.0–2.0 multiplier range.
        if (!double.IsFinite(volumeMultiplier) || volumeMultiplier is < 0 or > 2)
            throw new ArgumentOutOfRangeException(nameof(volumeMultiplier), "Choose an audio multiplier between 0.0 and 2.0.");
        using var _ = await SendRequestAsync("SetInputVolume",
            new { inputName, inputVolumeMul = volumeMultiplier }, cancellationToken);
    }

    public async Task<int> CreateLocalBrowserSourceAsync(
        string sceneName, string inputName, string htmlFilePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sceneName) || sceneName.Length > 256)
            throw new ArgumentException("Choose a valid OBS scene.", nameof(sceneName));
        if (string.IsNullOrWhiteSpace(inputName) || inputName.Length > 100)
            throw new ArgumentException("Choose a valid OBS source name.", nameof(inputName));
        if (string.IsNullOrWhiteSpace(htmlFilePath) || !Path.IsPathRooted(htmlFilePath))
            throw new ArgumentException("AURIX requires an absolute path to its local overlay HTML file.", nameof(htmlFilePath));

        var overlayRoot = Path.GetFullPath(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AURIX", "Studio", "Overlays"));
        var fullPath = Path.GetFullPath(htmlFilePath);
        var rootPrefix = overlayRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetExtension(fullPath), ".html", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(fullPath))
            throw new InvalidOperationException("AURIX can only add HTML overlays generated in its own Studio overlay folder.");

        var settings = new
        {
            is_local_file = true,
            local_file = fullPath,
            width = 1920,
            height = 1080,
            fps = 30,
            shutdown = false,
            restart_when_active = true
        };
        using var response = await SendRequestAsync("CreateInput", new
        {
            sceneName,
            inputName,
            inputKind = "browser_source",
            inputSettings = settings,
            sceneItemEnabled = true
        }, cancellationToken);
        var data = GetResponseData(response.RootElement);
        return data.TryGetProperty("sceneItemId", out var idValue) && idValue.TryGetInt32(out var id) && id >= 0
            ? id
            : throw new InvalidOperationException("OBS created the browser source but did not return a scene item ID.");
    }
    public async Task<IReadOnlyList<ObsSceneItem>> GetSceneItemsAsync(string sceneName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sceneName) || sceneName.Length > 256)
            throw new ArgumentException("Choose a valid OBS scene name.", nameof(sceneName));

        using var response = await SendRequestAsync("GetSceneItemList", new { sceneName }, cancellationToken);
        var data = GetResponseData(response.RootElement);
        var items = new List<ObsSceneItem>();

        if (data.TryGetProperty("sceneItems", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                var id = item.TryGetProperty("sceneItemId", out var idValue) && idValue.TryGetInt32(out var parsedId)
                    ? parsedId : -1;
                var name = TryReadString(item, "sourceName");
                var enabled = !item.TryGetProperty("sceneItemEnabled", out var enabledValue) ||
                              enabledValue.ValueKind == JsonValueKind.True;
                if (id >= 0 && !string.IsNullOrWhiteSpace(name))
                    items.Add(new ObsSceneItem(id, name, enabled));
            }
        }

        return items.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task SetSceneItemEnabledAsync(
        string sceneName, int sceneItemId, bool enabled, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sceneName) || sceneName.Length > 256 || sceneItemId < 0)
            throw new ArgumentException("Choose a valid scene and source.");
        using var _ = await SendRequestAsync("SetSceneItemEnabled",
            new { sceneName, sceneItemId, sceneItemEnabled = enabled }, cancellationToken);
    }

    public async Task<bool> GetStudioModeEnabledAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendRequestAsync("GetStudioModeEnabled", null, cancellationToken);
        var data = GetResponseData(response.RootElement);
        return data.TryGetProperty("studioModeEnabled", out var value) && value.ValueKind == JsonValueKind.True;
    }

    public async Task SetStudioModeEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        using var _ = await SendRequestAsync("SetStudioModeEnabled", new { studioModeEnabled = enabled }, cancellationToken);
    }

    public async Task<IReadOnlyList<ObsTransitionInfo>> GetSceneTransitionsAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendRequestAsync("GetSceneTransitionList", null, cancellationToken);
        var data = GetResponseData(response.RootElement);
        var transitions = new List<ObsTransitionInfo>();
        if (data.TryGetProperty("transitions", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var transition in list.EnumerateArray())
            {
                var name = TryReadString(transition, "transitionName");
                var kind = TryReadString(transition, "transitionKind");
                if (!string.IsNullOrWhiteSpace(name))
                    transitions.Add(new ObsTransitionInfo(name, kind));
            }
        }
        return transitions.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<ObsTransitionState> GetCurrentSceneTransitionAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendRequestAsync("GetCurrentSceneTransition", null, cancellationToken);
        var data = GetResponseData(response.RootElement);
        var name = TryReadString(data, "transitionName");
        var configurable = data.TryGetProperty("transitionConfigurable", out var configurableValue) &&
                           configurableValue.ValueKind == JsonValueKind.True;
        int? duration = data.TryGetProperty("transitionDuration", out var durationValue) &&
                        durationValue.ValueKind == JsonValueKind.Number &&
                        durationValue.TryGetInt32(out var parsedDuration)
            ? parsedDuration
            : null;
        return new ObsTransitionState(name, duration, configurable);
    }

    public async Task SetCurrentSceneTransitionAsync(string transitionName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(transitionName) || transitionName.Length > 256)
            throw new ArgumentException("Choose a valid OBS transition.", nameof(transitionName));
        using var _ = await SendRequestAsync("SetCurrentSceneTransition", new { transitionName }, cancellationToken);
    }

    public async Task SetCurrentSceneTransitionDurationAsync(int durationMilliseconds, CancellationToken cancellationToken = default)
    {
        if (durationMilliseconds is < 50 or > 20_000)
            throw new ArgumentOutOfRangeException(nameof(durationMilliseconds), "OBS transition duration must be between 50 and 20,000 milliseconds.");
        using var _ = await SendRequestAsync("SetCurrentSceneTransitionDuration",
            new { transitionDuration = durationMilliseconds }, cancellationToken);
    }

    public async Task TriggerStudioModeTransitionAsync(CancellationToken cancellationToken = default)
        => await SendRequestAndDisposeAsync("TriggerStudioModeTransition", null, cancellationToken);

    private static string TryReadString(JsonElement element, string propertyName)
        => element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static void ValidateInputName(string inputName)
    {
        if (string.IsNullOrWhiteSpace(inputName) || inputName.Length > 256)
            throw new ArgumentException("Choose a valid OBS input name.", nameof(inputName));
    }

    public async Task SwitchSceneAsync(string sceneName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sceneName) || sceneName.Length > 256)
            throw new ArgumentException("Choose a valid scene name.", nameof(sceneName));
        using var _ = await SendRequestAsync("SetCurrentProgramScene", new { sceneName }, cancellationToken);
    }

    public async Task StartRecordingAsync(CancellationToken cancellationToken = default)
        => await SendRequestAndDisposeAsync("StartRecord", null, cancellationToken);

    public async Task StopRecordingAsync(CancellationToken cancellationToken = default)
        => await SendRequestAndDisposeAsync("StopRecord", null, cancellationToken);

    public async Task StartStreamingAsync(CancellationToken cancellationToken = default)
        => await SendRequestAndDisposeAsync("StartStream", null, cancellationToken);

    public async Task StopStreamingAsync(CancellationToken cancellationToken = default)
        => await SendRequestAndDisposeAsync("StopStream", null, cancellationToken);

    public static string ComputeAuthenticationResponse(string password, string salt, string challenge)
    {
        var secretBytes = SHA256.HashData(Encoding.UTF8.GetBytes(password + salt));
        var secret = Convert.ToBase64String(secretBytes);
        var authBytes = SHA256.HashData(Encoding.UTF8.GetBytes(secret + challenge));
        CryptographicOperations.ZeroMemory(secretBytes);
        return Convert.ToBase64String(authBytes);
    }

    private async Task SendRequestAndDisposeAsync(string requestType, object? requestData, CancellationToken cancellationToken)
    {
        using var _ = await SendRequestAsync(requestType, requestData, cancellationToken);
    }

    private async Task<JsonDocument> SendRequestAsync(string requestType, object? requestData, CancellationToken cancellationToken)
    {
        await _requestGate.WaitAsync(cancellationToken);
        try
        {
            var socket = _socket;
            if (socket?.State != WebSocketState.Open)
                throw new InvalidOperationException("AURIX is not connected to OBS. Connect OBS first.");

            var requestId = Guid.NewGuid().ToString("N");
            var data = new Dictionary<string, object?>
            {
                ["requestType"] = requestType,
                ["requestId"] = requestId
            };
            if (requestData is not null)
                data["requestData"] = requestData;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            await SendJsonAsync(socket, new { op = 6, d = data }, timeout.Token);

            while (true)
            {
                using var message = await ReceiveJsonAsync(socket, timeout.Token);
                var root = message.RootElement;
                if (GetInt(root, "op") != 7 || !root.TryGetProperty("d", out var responseData))
                    continue;

                if (!responseData.TryGetProperty("requestId", out var id) ||
                    !string.Equals(id.GetString(), requestId, StringComparison.Ordinal))
                    continue;

                if (!responseData.TryGetProperty("requestStatus", out var status) ||
                    !status.TryGetProperty("result", out var result) ||
                    result.ValueKind != JsonValueKind.True)
                {
                    var comment = status.ValueKind == JsonValueKind.Object &&
                                  status.TryGetProperty("comment", out var reason)
                        ? reason.GetString()
                        : null;
                    throw new InvalidOperationException(string.IsNullOrWhiteSpace(comment)
                        ? $"OBS rejected {requestType}."
                        : $"OBS rejected {requestType}: {comment}");
                }

                return JsonDocument.Parse(responseData.GetRawText());
            }
        }
        finally
        {
            _requestGate.Release();
        }
    }

    private static async Task SendJsonAsync(ClientWebSocket socket, object payload, CancellationToken cancellationToken)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cancellationToken);
    }

    private static async Task<JsonDocument> ReceiveJsonAsync(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream();
        var buffer = new byte[8192];
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
                throw new InvalidOperationException("OBS closed the WebSocket connection.");
            if (result.MessageType != WebSocketMessageType.Text)
                throw new InvalidOperationException("OBS sent an unsupported WebSocket message type.");
            if (stream.Length + result.Count > MaximumMessageBytes)
                throw new InvalidOperationException("OBS sent an oversized WebSocket message.");
            stream.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);

        return JsonDocument.Parse(stream.ToArray());
    }

    private static bool TryGetResponseData(JsonElement root, out JsonElement data)
    {
        data = default;
        return root.TryGetProperty("responseData", out data) && data.ValueKind == JsonValueKind.Object;
    }

    private static JsonElement GetResponseData(JsonElement root)
        => TryGetResponseData(root, out var data)
            ? data
            : throw new InvalidOperationException("OBS returned an empty response.");

    private static int GetInt(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.TryGetInt32(out var number)
            ? number
            : -1;

    private static string GetRequiredString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
           !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!
            : throw new InvalidOperationException($"OBS Hello message did not include {name}.");

    public async Task DisconnectAsync()
    {
        var socket = _socket;
        _socket = null;
        if (socket is null)
            return;

        try
        {
            if (socket.State == WebSocketState.Open)
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "AURIX disconnect", CancellationToken.None);
        }
        catch (WebSocketException) { }
        finally
        {
            socket.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync();
        _requestGate.Dispose();
    }
}
