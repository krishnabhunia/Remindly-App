using System.Speech.Recognition;
using Remindly.Core;

namespace Remindly.App.Services;

/// <summary>What one listen gave: the words heard, or a plain message saying why nothing was heard.</summary>
internal sealed record VoiceHeard(string? Text, string? Problem);

/// <summary>
/// Speech recognition on this PC, offline (issue #51, decision 1 A). It uses the Windows speech recogniser that is
/// installed with a Windows speech language, English (India) first (decision 2 A). One sentence per listen. Nothing
/// that is spoken is recorded, written to disk, logged or sent anywhere: the words are handed back and forgotten.
/// </summary>
internal static class VoiceInput
{
    public const string NoRecogniser = "Speech recognition isn't installed on this PC. Add English (India) or another English " +
        "under Windows Settings → Time & language → Language & region, with its speech option, then try again.";
    public const string NoMicrophone = "No microphone was found. Connect one, or allow Remindly to use it in Windows Settings → " +
        "Privacy & security → Microphone, then try again.";
    public const string NothingHeard = "Nothing was heard. Press the mic and speak after “Listening” appears.";

    private static SpeechRecognitionEngine? _engine;
    private static TaskCompletionSource<VoiceHeard>? _pending;

    /// <summary>True while a listen is running; a second press stops it.</summary>
    public static bool Listening => _engine != null;

    public static Task<VoiceHeard> ListenOnceAsync()
    {
        var done = new TaskCompletionSource<VoiceHeard>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_engine != null) { Stop(); done.SetResult(new VoiceHeard(null, null)); return done.Task; }
        SpeechRecognitionEngine engine;
        try
        {
            var info = Pick();
            if (info == null) { done.SetResult(new VoiceHeard(null, NoRecogniser)); return done.Task; }
            engine = new SpeechRecognitionEngine(info);
            engine.LoadGrammar(new DictationGrammar());
        }
        catch (Exception) { done.SetResult(new VoiceHeard(null, NoRecogniser)); return done.Task; }
        try { engine.SetInputToDefaultAudioDevice(); }
        catch (Exception) { engine.Dispose(); done.SetResult(new VoiceHeard(null, NoMicrophone)); return done.Task; }

        engine.InitialSilenceTimeout = TimeSpan.FromSeconds(6);
        engine.BabbleTimeout = TimeSpan.FromSeconds(4);
        engine.EndSilenceTimeout = TimeSpan.FromSeconds(0.8);
        engine.RecognizeCompleted += (_, e) =>
        {
            var text = e.Cancelled || e.Error != null ? null : e.Result?.Text;
            var problem = e.Cancelled ? null
                : e.Error != null ? NoMicrophone
                : string.IsNullOrWhiteSpace(text) ? NothingHeard : null;
            Release(engine);
            done.TrySetResult(new VoiceHeard(e.Cancelled ? null : text, problem));
        };
        _engine = engine;
        _pending = done;
        try { engine.RecognizeAsync(RecognizeMode.Single); }
        catch (Exception)
        {
            Release(engine);
            done.TrySetResult(new VoiceHeard(null, NoMicrophone));
        }
        return done.Task;
    }

    /// <summary>Stops a listen that is running (Cancel, or the mic pressed again); it ends with no words.</summary>
    public static void Stop()
    {
        try { _engine?.RecognizeAsyncCancel(); }
        catch (Exception)
        {
            var pending = _pending;
            if (_engine is { } engine) Release(engine);
            pending?.TrySetResult(new VoiceHeard(null, null));
        }
    }

    private static void Release(SpeechRecognitionEngine engine)
    {
        if (ReferenceEquals(_engine, engine)) { _engine = null; _pending = null; }
        // Dispose off the recogniser's own callback thread.
        Task.Run(() => { try { engine.Dispose(); } catch (Exception) { } });
    }

    private static RecognizerInfo? Pick()
    {
        var installed = SpeechRecognitionEngine.InstalledRecognizers();
        var culture = VoiceCommands.PickCulture(installed.Select(r => r.Culture.Name).Where(n => n.StartsWith("en", StringComparison.OrdinalIgnoreCase)));
        return culture == null ? null
            : installed.FirstOrDefault(r => r.Culture.Name.Equals(culture, StringComparison.OrdinalIgnoreCase));
    }
}
