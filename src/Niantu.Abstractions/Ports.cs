namespace Niantu.Abstractions;

/// <summary>
/// The host platform (window, input, audio, files). The simulation only sees
/// this through small ports so it can also run headless or on another backend.
/// </summary>
public interface IPlatform
{
    string Name { get; }
    IInputSource Input { get; }
    IAudio Audio { get; }
    IHaptics Haptics { get; }
    IFileSystem Files { get; }
}

public interface IInputSource
{
    /// <summary>Current held actions, e.g. "move.left" -> true.</summary>
    IReadOnlyDictionary<string, bool> SampleActions();
}

public interface IAudio
{
    void Play(string cue, float volume = 1f);

    /// <summary>Starts or restarts a music track on the music channel.</summary>
    void PlayMusic(string track, float volume = 1f, bool loop = true);

    void StopMusic();

    /// <summary>Called once per frame: keeps looping music fed.</summary>
    void Pump();

    void StopAll();
}

/// <summary>
/// Gamepad haptics. A rumble targets one player slot (0 = shared, 1..7 =
/// gamepads) or every connected pad when the player is -1.
/// </summary>
public interface IHaptics
{
    void Rumble(int player, float low, float high, int durationMs);

    void Stop(int player);
}

public interface IFileSystem
{
    bool Exists(string path);
    string ReadAllText(string path);
    byte[] ReadAllBytes(string path);
    void WriteAllText(string path, string text);
    void WriteAllBytes(string path, byte[] data);
}

public interface IRenderer
{
    /// <summary>Consumes one immutable frame description (the "draw list").</summary>
    void Submit(DrawList frame);
}
