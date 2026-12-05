using System.Media;

namespace VoiceTransmute;

internal static class MicSounds
{
    private static readonly SoundPlayer open = Load("MicOpen");
    private static readonly SoundPlayer closed = Load("MicClosed");

    private static SoundPlayer Load(string name)
    {
        var stream = typeof(MicSounds).Assembly.GetManifestResourceStream($"VoiceTransmute.sounds.{name}.wav");
        var player = new SoundPlayer(stream);
        player.Load();
        return player;
    }

    public static void Play(bool micOpen) => (micOpen ? open : closed).Play();
}
