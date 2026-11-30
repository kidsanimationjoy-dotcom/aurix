using System.Speech.Recognition;

namespace Aurix.Desktop.Services;

/// <summary>
/// Keeps a narrow local wake-phrase grammar active, then opens a short
/// continuous-conversation window after the wake phrase. Multiple utterances
/// are accepted until silence; assistant speech pauses recognition so AURIX
/// does not listen to its own voice. No audio is written or sent to a service.
/// </summary>
public sealed class HandsFreeVoiceService : IDisposable
{
    private enum ListeningState
    {
        Stopped,
        WaitingForWakeWord,
        SwitchingToCommand,
        WaitingForGreeting,
        ListeningForCommand,
        SwitchingToAssistantResponse,
        WaitingForAssistantResponse,
        SwitchingToWakeWord
    }

    private readonly object _gate = new();
    private SpeechRecognitionEngine? _engine;
    private Grammar? _wakeGrammar;
    private Grammar? _dictationGrammar;
    private System.Threading.Timer? _conversationSilenceTimer;
    private DateTime _lastVoiceActivityAt = DateTime.MinValue;
    private static readonly TimeSpan ConversationSilenceTimeout = TimeSpan.FromSeconds(15);
    private bool _disposed;
    private DateTime _lastHypothesisStatusAt = DateTime.MinValue;
    private ListeningState _state = ListeningState.Stopped;

    public event Action<string>? StatusChanged;
    public event Action<string>? CommandRecognized;
    public event Action? WakePhraseAccepted;

    public bool IsRunning
    {
        get
        {
            lock (_gate)
                return _engine is not null && !_disposed;
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_engine is not null)
                return;

            var recognizer = SpeechRecognitionEngine.InstalledRecognizers()
                .Where(item => item.Culture.TwoLetterISOLanguageName.Equals("en", StringComparison.OrdinalIgnoreCase))
                .OrderBy(item => item.Culture.Name.Equals("en-US", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .FirstOrDefault();

            if (recognizer is null)
            {
                throw new InvalidOperationException(
                    "A local English Windows speech recognizer is not installed. Install an English speech recognition language in Windows Settings, then enable AURIX hands-free again.");
            }

            var engine = new SpeechRecognitionEngine(recognizer);
            try
            {

                var builder = new GrammarBuilder { Culture = recognizer.Culture };
                builder.Append(new Choices("AURIX", "Hey AURIX", "ORIX", "Hey ORIX", "AURICKS", "Hey AURICKS"));

                _wakeGrammar = new Grammar(builder) { Name = "AURIX wake phrase" };
                engine.LoadGrammar(_wakeGrammar);
                engine.SetInputToDefaultAudioDevice();

                // Wake mode accepts only the short wake grammar. It is not dictation.
                engine.InitialSilenceTimeout = TimeSpan.FromSeconds(30);
                engine.BabbleTimeout = TimeSpan.FromSeconds(5);
                engine.SpeechRecognized += OnSpeechRecognized;
                engine.SpeechHypothesized += OnSpeechHypothesized;
                engine.RecognizeCompleted += OnRecognizeCompleted;

                _engine = engine;
                _disposed = false;
                _state = ListeningState.WaitingForWakeWord;
                engine.RecognizeAsync(RecognizeMode.Multiple);
            }
            catch
            {
                engine.SpeechRecognized -= OnSpeechRecognized;
                engine.SpeechHypothesized -= OnSpeechHypothesized;
                engine.RecognizeCompleted -= OnRecognizeCompleted;
                try { engine.SetInputToNull(); } catch { }
                engine.Dispose();
                _engine = null;
                _wakeGrammar = null;
                _state = ListeningState.Stopped;
                throw;
            }
        }

        StatusChanged?.Invoke("HANDS-FREE ACTIVE — say “AURIX” or “Hey AURIX” to activate. Only a confirmed wake phrase starts command capture; microphone audio stays local.");
    }

    private void OnSpeechRecognized(object? sender, SpeechRecognizedEventArgs e)
    {
        SpeechRecognitionEngine? engine = null;
        string? command = null;
        var wakeAccepted = false;
        var phrase = e.Result?.Text?.Trim() ?? string.Empty;

        lock (_gate)
        {
            if (_disposed || e.Result is null)
                return;

            if (_state == ListeningState.WaitingForWakeWord)
            {
                // Only a confident match against the narrow wake grammar
                // can enter conversation mode. Ambient speech cannot start tasks.
                if (!WakePhrasePolicy.IsAccepted(phrase, e.Result.Confidence))
                    return;

                _state = ListeningState.SwitchingToCommand;
                engine = _engine;
                wakeAccepted = true;
            }
            else if (_state == ListeningState.ListeningForCommand)
            {
                if (e.Result.Confidence < 0.30 || string.IsNullOrWhiteSpace(phrase))
                    return;

                command = phrase;
                _lastVoiceActivityAt = DateTime.UtcNow;
                ResetConversationSilenceTimerLocked();
            }
            else
            {
                return;
            }
        }

        if (wakeAccepted)
        {
            try
            {
                engine?.RecognizeAsyncCancel();
            }
            catch (InvalidOperationException ex)
            {
                StopAfterRecognitionFailure(engine, $"AURIX could not switch into command mode: {ex.Message}");
            }
            return;
        }

        if (!string.IsNullOrWhiteSpace(command))
        {
            StatusChanged?.Invoke($"I heard: “{command}”.");
            CommandRecognized?.Invoke(command);
        }
    }

    private void OnSpeechHypothesized(object? sender, SpeechHypothesizedEventArgs e)
    {
        var hypothesis = e.Result?.Text?.Trim();
        if (string.IsNullOrWhiteSpace(hypothesis))
            return;

        string statusPrefix;
        lock (_gate)
        {
            if (_disposed)
                return;

            statusPrefix = _state switch
            {
                ListeningState.WaitingForWakeWord => "Checking wake phrase",
                ListeningState.ListeningForCommand => "Hearing",
                _ => string.Empty
            };
            if (string.IsNullOrEmpty(statusPrefix))
                return;

            if (_state == ListeningState.ListeningForCommand)
            {
                _lastVoiceActivityAt = DateTime.UtcNow;
                ResetConversationSilenceTimerLocked();
            }

            // Avoid flooding the UI while the recognizer revises its partial transcript.
            var now = DateTime.UtcNow;
            if (now - _lastHypothesisStatusAt < TimeSpan.FromMilliseconds(300))
                return;
            _lastHypothesisStatusAt = now;
        }

        StatusChanged?.Invoke($"{statusPrefix}: {hypothesis}");
    }

    private void OnRecognizeCompleted(object? sender, RecognizeCompletedEventArgs e)
    {
        string? status = null;
        var wakePhraseAccepted = false;
        SpeechRecognitionEngine? engineToDispose = null;

        lock (_gate)
        {
            if (_disposed || _engine is null)
                return;

            try
            {
                if (e.Error is not null)
                    throw new InvalidOperationException($"Windows speech recognition failed: {e.Error.Message}", e.Error);

                var expectedCancellation = _state is ListeningState.SwitchingToCommand
                    or ListeningState.SwitchingToAssistantResponse
                    or ListeningState.SwitchingToWakeWord;
                if (e.Cancelled && !expectedCancellation)
                    throw new InvalidOperationException("Windows speech recognition was interrupted. Check the microphone connection and enable hands-free again.");

                if (_state == ListeningState.SwitchingToCommand)
                {
                    _state = ListeningState.WaitingForGreeting;
                    status = "AURIX is ready for your instruction.";
                    wakePhraseAccepted = true;
                }
                else if (_state == ListeningState.SwitchingToAssistantResponse)
                {
                    _state = ListeningState.WaitingForAssistantResponse;
                    _conversationSilenceTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                    status = "AURIX is preparing your response.";
                }
                else if (_state == ListeningState.SwitchingToWakeWord)
                {
                    _engine.UnloadAllGrammars();
                    if (_wakeGrammar is null)
                        throw new InvalidOperationException("The AURIX wake phrase grammar is unavailable.");

                    _engine.LoadGrammar(_wakeGrammar);
                    _engine.InitialSilenceTimeout = TimeSpan.FromSeconds(30);
                    _state = ListeningState.WaitingForWakeWord;
                    _engine.RecognizeAsync(RecognizeMode.Multiple);
                    status = "Conversation ended after silence. Say “AURIX” or “Hey AURIX” to wake me again.";
                }
            }
            catch (Exception ex)
            {
                _state = ListeningState.Stopped;
                _disposed = true;
                _conversationSilenceTimer?.Dispose();
                _conversationSilenceTimer = null;
                engineToDispose = _engine;
                _engine = null;
                _wakeGrammar = null;
                _dictationGrammar = null;
                status = $"Hands-free voice stopped and the microphone was released: {ex.Message}";
            }
        }

        if (engineToDispose is not null)
            DisposeEngine(engineToDispose);

        if (!string.IsNullOrWhiteSpace(status))
            StatusChanged?.Invoke(status);

        if (wakePhraseAccepted)
            WakePhraseAccepted?.Invoke();
    }

    public void BeginCommandListeningAfterGreeting()
    {
        string? failure = null;
        lock (_gate)
        {
            if (_disposed || _engine is null || _state != ListeningState.WaitingForGreeting)
                return;

            try
            {
                StartContinuousDictationLocked();
            }
            catch (Exception ex)
            {
                failure = "AURIX could not start continuous conversation: " + ex.Message;
            }
        }

        if (failure is not null)
            StopAfterRecognitionFailure(_engine, failure);
        else
            StatusChanged?.Invoke("AURIX is listening. You can give follow-up instructions; it returns to wake mode after 15 seconds of silence.");
    }

    public void PauseForAssistantResponse()
    {
        SpeechRecognitionEngine? engine;
        lock (_gate)
        {
            if (_disposed || _engine is null || _state != ListeningState.ListeningForCommand)
                return;

            _state = ListeningState.SwitchingToAssistantResponse;
            _conversationSilenceTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            engine = _engine;
        }

        try
        {
            engine.RecognizeAsyncCancel();
        }
        catch (InvalidOperationException ex)
        {
            StopAfterRecognitionFailure(engine, "AURIX could not pause command listening before speaking: " + ex.Message);
        }
    }

    public void ResumeAfterAssistantResponse()
    {
        string? failure = null;
        lock (_gate)
        {
            if (_disposed || _engine is null || _state != ListeningState.WaitingForAssistantResponse)
                return;

            try
            {
                StartContinuousDictationLocked();
            }
            catch (Exception ex)
            {
                failure = "AURIX could not resume conversation listening: " + ex.Message;
            }
        }

        if (failure is not null)
            StopAfterRecognitionFailure(_engine, failure);
        else
            StatusChanged?.Invoke("AURIX is listening for your next instruction…");
    }

    private void StartContinuousDictationLocked()
    {
        if (_engine is null)
            throw new InvalidOperationException("The Windows speech engine is unavailable.");

        _engine.UnloadAllGrammars();
        _dictationGrammar ??= new DictationGrammar { Name = "AURIX continuous conversation" };
        _engine.LoadGrammar(_dictationGrammar);
        _engine.InitialSilenceTimeout = TimeSpan.FromSeconds(15);
        _engine.BabbleTimeout = TimeSpan.FromSeconds(5);
        _engine.EndSilenceTimeout = TimeSpan.FromMilliseconds(900);
        _engine.EndSilenceTimeoutAmbiguous = TimeSpan.FromMilliseconds(1_300);
        _engine.MaxAlternates = 3;
        _state = ListeningState.ListeningForCommand;
        _lastVoiceActivityAt = DateTime.UtcNow;
        _engine.RecognizeAsync(RecognizeMode.Multiple);
        ResetConversationSilenceTimerLocked();
    }

    private void ResetConversationSilenceTimerLocked()
    {
        _conversationSilenceTimer ??= new System.Threading.Timer(
            OnConversationSilence,
            null,
            Timeout.InfiniteTimeSpan,
            Timeout.InfiniteTimeSpan);
        _conversationSilenceTimer.Change(ConversationSilenceTimeout, Timeout.InfiniteTimeSpan);
    }

    private void OnConversationSilence(object? state)
    {
        SpeechRecognitionEngine? engine = null;
        lock (_gate)
        {
            if (_disposed || _state != ListeningState.ListeningForCommand || _engine is null)
                return;

            var remaining = ConversationSilenceTimeout - (DateTime.UtcNow - _lastVoiceActivityAt);
            if (remaining > TimeSpan.Zero)
            {
                _conversationSilenceTimer?.Change(remaining, Timeout.InfiniteTimeSpan);
                return;
            }

            _state = ListeningState.SwitchingToWakeWord;
            engine = _engine;
        }

        try
        {
            engine.RecognizeAsyncCancel();
        }
        catch (InvalidOperationException ex)
        {
            StopAfterRecognitionFailure(engine, "AURIX could not return to wake-word mode after silence: " + ex.Message);
        }
    }

    private void StopAfterRecognitionFailure(SpeechRecognitionEngine? expectedEngine, string message)
    {
        SpeechRecognitionEngine? engineToDispose = null;

        lock (_gate)
        {
            if (!_disposed && _engine is not null &&
                (expectedEngine is null || ReferenceEquals(_engine, expectedEngine)))
            {
                _disposed = true;
                _state = ListeningState.Stopped;
                _conversationSilenceTimer?.Dispose();
                _conversationSilenceTimer = null;
                engineToDispose = _engine;
                _engine = null;
                _wakeGrammar = null;
                _dictationGrammar = null;
            }
        }

        if (engineToDispose is not null)
            DisposeEngine(engineToDispose);

        StatusChanged?.Invoke(engineToDispose is null
            ? "AURIX voice state changed during a microphone transition. Check the listening indicator."
            : $"Hands-free voice stopped and the microphone was released: {message}");
    }

    private void DisposeEngine(SpeechRecognitionEngine engine)
    {
        engine.SpeechRecognized -= OnSpeechRecognized;
        engine.SpeechHypothesized -= OnSpeechHypothesized;
        engine.RecognizeCompleted -= OnRecognizeCompleted;
        try { engine.RecognizeAsyncCancel(); } catch { }
        try { engine.SetInputToNull(); } catch { }
        engine.Dispose();
    }

    public void Dispose()
    {
        SpeechRecognitionEngine? engine;

        lock (_gate)
        {
            if (_disposed && _engine is null)
                return;

            _disposed = true;
            _state = ListeningState.Stopped;
            _conversationSilenceTimer?.Dispose();
            _conversationSilenceTimer = null;
            engine = _engine;
            _engine = null;
            _wakeGrammar = null;
            _dictationGrammar = null;
        }

        if (engine is not null)
            DisposeEngine(engine);

        StatusChanged?.Invoke("AURIX wake-word listening is paused. The microphone is no longer in use.");
    }
}
