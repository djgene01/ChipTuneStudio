using ChipTuneStudio.Core;

namespace ChipTuneStudio.App.Scripting
{
    static class SongValidator { public const double MaxSeconds = 3600; }
}

namespace ChipTuneStudio.App
{
    // Supply just the existing window's playback contract. No WPF or sound device needed.
    public partial class MainWindow(AudioPlayer player)
    {
        readonly AudioPlayer _audio = player;
        int _playGeneration;
        bool _rendering;
        (int from, int to, bool? loop)? _playArgs = (4, 5, true);
        ConsoleTemplate Console = Consoles.Get("nes");
        public Song Song = new()
        {
            Loop = false, LengthSteps = 8,
            Channels = [new Channel { Muted = true, Notes = [new Note { Step = 4, Pitch = 60 }] }]
        };
        public bool Mute;
        public int Prepared;
        void PreparePlayback(Song copy)
        {
            Prepared++;
            copy.Channels[0].Muted = Mute;
        }
        public void Begin() { _playGeneration++; _audio.Stop(); _rendering = true; }
        public void Start()
        {
            _rendering = false;
            _audio.PlayRendered(new float[8820], Song, 4, true, 5);
            LivePlaybackStarted();
        }
        public void Edit() => RefreshLiveAudio();
        public Task Drain() => (_liveWorker ?? Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(10));

        public void BlockRender(ManualResetEventSlim entered, ManualResetEventSlim release)
        {
            var nes = Consoles.Get("nes");
            Console = new ConsoleTemplate
            {
                Channels = nes.Channels,
                VoiceFactory = (c, sr) =>
                {
                    entered.Set();
                    if (!release.Wait(5000)) throw new TimeoutException();
                    return nes.CreateVoice(c, sr);
                }
            };
        }
    }
}