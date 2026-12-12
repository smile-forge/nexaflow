using System.Runtime.CompilerServices;
using System.Threading.Channels;

using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Media.Audio;
using Nexaflow.Providers.Common;

namespace Nexaflow.Tests.Runtimes;

/// <summary>A voice that "speaks" 10 ms of audio per character, and keeps what it was given to say.</summary>
internal sealed class FakeSpeaker : ITextToSpeechProvider
{
    public const int SamplesPerChar = 240;

    public readonly List<(string Text, string? Language)> Said = [];

    public string Name => "voice";
    public DataResidency Residency => DataResidency.StaysOnMachine;
    public bool Speaks(string language) => true;

    public Task<IReadOnlyList<string>> GetAvailableModelsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);

    public Task<ITextToSpeechSession> StartSessionAsync(TextToSpeechOptions options, CancellationToken ct = default)
        => Task.FromResult<ITextToSpeechSession>(new Session(this));

    public string[] Texts { get { lock (Said) return [.. Said.Select(s => s.Text)]; } }

    private sealed class Session(FakeSpeaker speaker) : ITextToSpeechSession
    {
        private readonly Channel<TextToSpeechEvent> _audio = Channel.CreateUnbounded<TextToSpeechEvent>();
        private int _segments;

        public ValueTask<int> SpeakAsync(string text, string? language = null, CancellationToken ct = default)
        {
            lock (speaker.Said) speaker.Said.Add((text, language));
            int segment = _segments++;
            _audio.Writer.TryWrite(new SpeechAudioChunk(segment, new byte[text.Length * SamplesPerChar * 2]));
            _audio.Writer.TryWrite(new SpeechSegmentEnd(segment));
            return ValueTask.FromResult(segment);
        }

        public ValueTask CompleteAsync(CancellationToken ct = default)
        {
            _audio.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }

        public IAsyncEnumerable<TextToSpeechEvent> ReadAudioAsync(CancellationToken ct = default) => _audio.Reader.ReadAllAsync(ct);

        public ValueTask DisposeAsync()
        {
            _audio.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }
    }
}
