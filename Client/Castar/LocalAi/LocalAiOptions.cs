namespace Castar.LocalAi;

public sealed record LocalAiOptions(LocalAiProvider Provider, LocalAiMode Mode, string Endpoint, string Model,
    string? ExecutablePath, string? ModelDirectory, int IdleMinutes)
{
    public static LocalAiOptions Default { get; } = new();

    public LocalAiOptions() : this(LocalAiProvider.Ollama, LocalAiMode.External, "http://127.0.0.1:11434",
        "", null, null, 5)
    {
    }
}
