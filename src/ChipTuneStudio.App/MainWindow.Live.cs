using System.Diagnostics;
using ChipTuneStudio.App.Scripting;
using ChipTuneStudio.Core;

namespace ChipTuneStudio.App;

public partial class MainWindow
{
    // Dispatcher-owned. A generation doubles as the pending flag: even a failed or
    // cancelled initial render cannot leave a dirty flag for the next playback.
    int? _pendingLiveGeneration;
    Task? _liveWorker;

    private void RefreshLiveAudio()
    {
        if (_playArgs == null || (!_rendering && !_audio.IsPlaying)) return;
        _pendingLiveGeneration = _playGeneration;
        if (!_rendering && _liveWorker?.IsCompleted != false)
            _liveWorker = RenderLiveEditsAsync();
    }

    private void LivePlaybackStarted()
    {
        if (_pendingLiveGeneration == _playGeneration) RefreshLiveAudio();
        else _pendingLiveGeneration = null;
    }

    async Task RenderLiveEditsAsync()
    {
        while (_pendingLiveGeneration.HasValue && !_rendering)
        {
            // Batch a burst before cloning. While rendering, edits only mark one
            // follow-up; never queue a separate snapshot/task for each keystroke.
            await Task.Delay(20);
            if (_rendering) return; // the initial render owns the pending flag now
            var generation = _pendingLiveGeneration;
            _pendingLiveGeneration = null;
            if (generation != _playGeneration || _playArgs is not { } args || !_audio.IsPlaying) return;
            try
            {
                if (Song.DurationSeconds > SongValidator.MaxSeconds) return;
                var session = _audio.Session;
                var copy = ProjectIO.Clone(Song);
                PreparePlayback(copy);
                var con = Console;
                bool loop = args.loop ?? copy.Loop;
                var audio = await Task.Run(() => AudioPlayer.Render(copy, con, args.from, loop, args.to));
                // Back on the dispatcher. Any pending edit supersedes this result.
                if (generation == _playGeneration && !_pendingLiveGeneration.HasValue && !_rendering)
                    _audio.TrySwapRendered(session, audio, copy, args.from, loop, args.to);
            }
            catch (Exception e)
            {
                // Keep the last good buffer. A later edit can retry normally.
                Trace.TraceWarning("Live audio refresh: {0}", e.Message);
            }
        }
    }
}