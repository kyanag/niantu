using Niantu.Abstractions;
using Niantu.Core;

namespace Niantu.Headless;

/// <summary>Real OS filesystem for native hosts. A web host would implement the same port differently.</summary>
public sealed class SystemFileSystem : IFileSystem
{
    public bool Exists(string path) => File.Exists(path);

    public string ReadAllText(string path) => File.ReadAllText(path);

    public byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);

    public void WriteAllText(string path, string text)
    {
        EnsureDirectory(path);
        File.WriteAllText(path, text);
    }

    public void WriteAllBytes(string path, byte[] data)
    {
        EnsureDirectory(path);
        File.WriteAllBytes(path, data);
    }

    private static void EnsureDirectory(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
    }
}

public sealed class NullInputSource : IInputSource
{
    private static readonly Dictionary<string, bool> Empty = new(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, bool> SampleActions() => Empty;
}

public sealed class NullAudio : IAudio
{
    public List<string> Played { get; } = new();
    /// <summary>Music channel trace: track names and "stop" markers.</summary>
    public List<string> Music { get; } = new();

    public void Play(string cue, float volume = 1f) => Played.Add(cue);

    public void PlayMusic(string track, float volume = 1f, bool loop = true) => Music.Add(track);

    public void StopMusic() => Music.Add("stop");

    public void Pump()
    {
    }

    public void StopAll()
    {
        Played.Clear();
        Music.Clear();
    }
}

/// <summary>Haptics that only records commands (headless hosts and tests).</summary>
public sealed class NullHaptics : IHaptics
{
    public List<RumbleCommand> Commands { get; } = new();

    public void Rumble(int player, float low, float high, int durationMs) =>
        Commands.Add(new RumbleCommand(player, low, high, durationMs, Stop: false));

    public void Stop(int player) => Commands.Add(new RumbleCommand(player, 0f, 0f, 0, Stop: true));
}

/// <summary>A complete platform with no window, no sound card and no OS input.</summary>
public sealed class NullPlatform : IPlatform
{
    public NullPlatform(IFileSystem? files = null)
    {
        Files = files ?? new SystemFileSystem();
    }

    public string Name => "headless";
    public IInputSource Input { get; } = new NullInputSource();
    public IAudio Audio { get; } = new NullAudio();
    public IHaptics Haptics { get; } = new NullHaptics();
    public IFileSystem Files { get; }
}
