using System.Speech.Recognition;

namespace Remindly.App.Services;

internal sealed record VoiceHeard(string? Text, string? Problem);

/// <summary>One-shot, in-process Windows speech recognition. No recorder, network fallback, transcript log or wake word.</summary>
internal static class VoiceInput
{
    public const string NoRecogniser = "No offline English speech recogniser is installed. Add an English speech language in Windows Settings. English (India) is preferred; Remindly never falls back to an online recogniser.";
    public const string NoMicrophone = "The microphone could not be opened. Check the input device and Windows microphone permission for desktop apps, then try again.";
    public const string NothingHeard = "No clear words were heard. Try again and say one command at a time.";
    private sealed class Session
    {
        public required SpeechRecognitionEngine Engine;
        public readonly TaskCompletionSource<VoiceHeard> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Finished;
    }
    private static Session? _active;
    public static bool Listening => Volatile.Read(ref _active) != null;

    public static Task<VoiceHeard> ListenOnceAsync()
    {
        if (Listening) { Stop(); return Task.FromResult(new VoiceHeard(null, null)); }
        SpeechRecognitionEngine? engine = null;
        try
        {
            var installed = SpeechRecognitionEngine.InstalledRecognizers().Where(r => r.Culture.TwoLetterISOLanguageName == "en").ToList();
            var recognizer = installed.FirstOrDefault(r => r.Culture.Name.Equals("en-IN", StringComparison.OrdinalIgnoreCase))
                ?? installed.FirstOrDefault(r => r.Culture.Name.Equals("en-GB", StringComparison.OrdinalIgnoreCase))
                ?? installed.FirstOrDefault(r => r.Culture.Name.Equals("en-US", StringComparison.OrdinalIgnoreCase))
                ?? installed.FirstOrDefault();
            if (recognizer == null) return Task.FromResult(new VoiceHeard(null, NoRecogniser));
            engine = new SpeechRecognitionEngine(recognizer);
            engine.LoadGrammar(new DictationGrammar());
        }
        catch { engine?.Dispose(); return Task.FromResult(new VoiceHeard(null, NoRecogniser)); }
        var session = new Session { Engine = engine };
        if (Interlocked.CompareExchange(ref _active, session, null) != null)
        { engine.Dispose(); return Task.FromResult(new VoiceHeard(null, "Another listen is already in progress.")); }
        engine.RecognizeCompleted += (_, e) =>
        {
            if (e.Cancelled) Finish(session, new VoiceHeard(null, null));
            else if (e.Error != null) Finish(session, new VoiceHeard(null, NoMicrophone));
            else if (e.Result == null || e.Result.Confidence < 0.35f || string.IsNullOrWhiteSpace(e.Result.Text))
                Finish(session, new VoiceHeard(null, NothingHeard));
            else Finish(session, new VoiceHeard(e.Result.Text, null));
        };
        try
        {
            engine.InitialSilenceTimeout = TimeSpan.FromSeconds(6);
            engine.BabbleTimeout = TimeSpan.FromSeconds(4);
            engine.EndSilenceTimeout = TimeSpan.FromMilliseconds(800);
            engine.SetInputToDefaultAudioDevice();
            engine.RecognizeAsync(RecognizeMode.Single);
        }
        catch { Finish(session, new VoiceHeard(null, NoMicrophone)); }
        return session.Completion.Task;
    }

    public static void Stop()
    {
        var session = Volatile.Read(ref _active);
        if (session == null) return;
        try { session.Engine.RecognizeAsyncCancel(); } catch { }
        // Do not depend on a device driver raising RecognizeCompleted after cancellation.
        Finish(session, new VoiceHeard(null, null));
    }

    private static void Finish(Session session, VoiceHeard result)
    {
        if (Interlocked.Exchange(ref session.Finished, 1) != 0) return;
        Interlocked.CompareExchange(ref _active, null, session);
        session.Completion.TrySetResult(result);
        // Dispose off the recognition callback thread; some SAPI providers join that thread in Dispose.
        _ = Task.Run(() => { try { session.Engine.Dispose(); } catch { } });
    }
}
