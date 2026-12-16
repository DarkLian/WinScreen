using static WinScreen.Localization.UiText;
using WinScreen.Tray;

namespace WinScreen.Pip;

// Keep the last seconds (30 unless Settings says otherwise): the view records itself all the time in short parts, keeps the newest few in a folder of
// its own and lets the rest go; Save joins them into one video in the recordings folder. A recording made with Record
// takes the capture's frames meanwhile, so the replay waits until it is done; a minimized view has no capture and
// keeps what it had.
public sealed partial class PipWindow
{
    internal const int ReplayPartSeconds = 10;

    private bool _replayOn, _replaySoftware;
    private ViewRecording? _replayPart;
    private readonly FrameBuffers _replayBuffers = new();
    // Finished parts in the order they were started (a part can finish after the next has started), and parts still
    // being written or finished.
    private readonly List<(long Order, string File, double Seconds)> _replayParts = [];
    private readonly Dictionary<ViewRecording, long> _replayOpen = [];
    private long _replayOrder;
    // Parts in a row that failed (a full drive, a blocked file): after a few the replay turns itself off.
    private int _replayFailures;
    private readonly System.Windows.Forms.Timer _replayTurn = new() { Interval = ReplayPartSeconds * 1000 };
    private string? _replayFolder;
    private ToolStripMenuItem _replayItem = null!, _keepReplayItem = null!, _saveReplayItem = null!;
    private NoteRow _replayNote = null!;
    private bool _savingReplay;
    // Let go of while a save was joining them; deleted once it is done.
    private readonly List<string> _replayLater = [];
    private Task? _replayJoin;
    // Saves of every view still joining, waited for at exit and sign-out before the parts go.
    private static readonly List<Task> Joining = [];

    internal static int JoinsInFlight { get { lock (Joining) return Joining.Count; } }

    private static void TrackJoin(Task join)
    {
        lock (Joining) Joining.Add(join);
        join.ContinueWith(done => { lock (Joining) Joining.Remove(done); }, TaskScheduler.Default);
    }

    internal bool KeepsReplay => _replayOn;

    // Seconds kept and finished, not counting the part being written.
    internal double ReplayKept => _replayParts.Sum(part => part.Seconds);

    internal void SetReplay(bool on)
    {
        if (on == _replayOn) return;
        if (on && RecordingRefusedBecause() is { } reason)
        {
            Problem?.Invoke(reason);
            return;
        }
        if (on)
        {
            string folder = Path.Combine(Path.GetTempPath(), $"WinScreen replay {Environment.ProcessId} {Handle}");
            try { Directory.CreateDirectory(folder); }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                Problem?.Invoke(string.Format(T("errors.pip.recordFailed"), failure.Message));
                return;
            }
            _replayFolder = folder;
        }
        _replayOn = on;
        if (on)
        {
            ClearOldReplays();
            _replayFailures = 0;
            _replayBuffers.Open();
            // Parts from two encoders can't be joined without encoding again, so the encoder changes at most once: from
            // Windows' own to the hardware one when the check, still running on the first replay of a run, passes.
            VideoFileWriter.CheckHardware();
            _replaySoftware = !VideoFileWriter.HardwareProven;
            if (_replaySoftware && !VideoFileWriter.HardwareCheck.IsCompleted) UseHardwareOnceProven();
            _replayTurn.Start();
            StartReplayPart();
        }
        else
        {
            _replayTurn.Stop();
            EndReplayPart();
            _replayBuffers.Close();
            foreach ((_, string file, _) in _replayParts) LetGo(file);
            _replayParts.Clear();
            _replayOpen.Clear();
            _thumbnail?.Configure(BackendPreferences());
        }
        Diagnostics.Log.Event("view.replay", ("on", on));
    }

    // Windows' own encoder costs several times what a hardware one does at a view's size and rate. The parts before the
    // change drop out of saves (VideoJoin.Joinable) and go as the newer ones fill the length.
    private async void UseHardwareOnceProven()
    {
        try
        {
            bool proven = await VideoFileWriter.HardwareCheck;
            await UiThread.Back(this);
            if (!proven || !_replayOn || !_replaySoftware || _cleaned || IsDisposed) return;
            _replaySoftware = false;
            Diagnostics.Log.Event("view.replayHardware");
            TurnReplayPart();
        }
        catch (Exception failure) { Unexpected(failure); }
    }

    // A new part, which ends the one before: the capture takes one recording at a time.
    private void TurnReplayPart()
    {
        if (_replayOn && _recording is null && !_suspended && !_cleaned) StartReplayPart();
    }

    private void StartReplayPart()
    {
        if (!_replayOn || _recording is not null || _thumbnail is null || _suspended || _cleaned || _replayFolder is null) return;
        if (RecordingRefusedBecause() is not null) { EndReplayPart(); return; }
        long order = ++_replayOrder;
        string path = Path.Combine(_replayFolder, $"{order:D6}.mp4");
        uint sound = _origin.IsWindow && Pictures.RecordsSound() ? AppSoundCapture.ProcessOf(_source) : 0;
        var part = new ViewRecording(path, sound, _replaySoftware, Pictures.RecordingRate(), _replayBuffers)
            { Muted = sound != 0 && SoundState?.Invoke() == true };
        _replayPart = part;
        _replayOpen[part] = order;
        _thumbnail.Configure(BackendPreferences());
        _thumbnail.Record(part);
        FollowReplayPart(part);
    }

    private void EndReplayPart()
    {
        if (_replayPart is not { } part) return;
        _replayPart = null;
        part.Finish();
        if (_recording is null) _thumbnail?.Record(null);
    }

    // Kept once finished, while the replay is on; the oldest go once the rest are long enough.
    private async void FollowReplayPart(ViewRecording part)
    {
        try
        {
            RecordingResult result = await part.Completion;
            await UiThread.Back(this);
            bool failed = result.Problem != 0;
            // Ended by the capture starting again (another display, a fallback): the next part starts now, not at the
            // next turn. One that failed waits for the next turn.
            if (_replayPart == part)
            {
                _replayPart = null;
                if (!failed) StartReplayPart();
            }
            if (!_replayOn || _cleaned || IsDisposed)
            {
                if (result.File is { } gone) LetGo(gone);
                return;
            }
            Keep(part, result);
            if (failed)
            {
                if (++_replayFailures >= 3)
                {
                    SetReplay(false);
                    Problem?.Invoke(string.Format(T("errors.pip.recordFailed"), $"0x{result.Problem:X8}"));
                }
                return;
            }
            _replayFailures = 0;
            int length = Pictures.ReplaySeconds();
            while (_replayParts.Count > 1 && ReplayKept - _replayParts[0].Seconds >= length)
            {
                LetGo(_replayParts[0].File);
                _replayParts.RemoveAt(0);
            }
        }
        catch (Exception failure) { Unexpected(failure); }
    }

    // In the order the parts were started.
    private void Keep(ViewRecording part, RecordingResult result)
    {
        if (!_replayOpen.Remove(part, out long order) || result.File is not { } file) return;
        int at = _replayParts.FindIndex(kept => kept.Order > order);
        _replayParts.Insert(at < 0 ? _replayParts.Count : at, (order, file, result.Frames / (double)Math.Max(1, result.Rate)));
    }

    private void LetGo(string file)
    {
        if (_savingReplay) _replayLater.Add(file);
        else Forget(file);
    }

    private static void Forget(string file)
    {
        try { if (File.Exists(file)) File.Delete(file); }
        catch (Exception held) when (held is IOException or UnauthorizedAccessException) { Diagnostics.Log.Swallowed(held); }
    }

    // Folders left by a WinScreen that didn't close properly; at exit and sign-out, this one's own too.
    internal static void ClearOldReplays(bool ownToo = false)
    {
        if (ownToo)
        {
            Task[] joining;
            lock (Joining) joining = [.. Joining];
            if (joining.Length > 0 && !Task.WhenAll(joining).ContinueWith(static _ => { }, TaskScheduler.Default).Wait(TimeSpan.FromSeconds(5)))
                Diagnostics.Log.Event("view.replaySaveUnfinishedAtExit", ("saves", joining.Length));
        }
        IEnumerable<string> folders;
        try { folders = [.. Directory.EnumerateDirectories(Path.GetTempPath(), "WinScreen replay *")]; }
        catch (Exception held) when (held is IOException or UnauthorizedAccessException) { Diagnostics.Log.Swallowed(held); return; }
        foreach (string folder in folders)
        {
            string[] words = Path.GetFileName(folder).Split(' ');
            if (words.Length < 3 || !int.TryParse(words[2], out int process)) continue;
            if (process == Environment.ProcessId ? !ownToo : Running(process)) continue;
            try { Directory.Delete(folder, true); }
            catch (Exception held) when (held is IOException or UnauthorizedAccessException) { Diagnostics.Log.Swallowed(held); }
        }
    }

    private static bool Running(int process)
    {
        try
        {
            using var running = System.Diagnostics.Process.GetProcessById(process);
            return true;
        }
        catch (ArgumentException gone)
        {
            Diagnostics.Log.Swallowed(gone);
            return false;
        }
    }

    private void LetGoOfReplay()
    {
        _replayTurn.Stop();
        _replayTurn.Dispose();
        _replayOn = false;
        _replayPart?.Finish();
        _replayPart = null;
        _replayBuffers.Close();
        foreach ((_, string file, _) in _replayParts) LetGo(file);
        _replayParts.Clear();
        _replayOpen.Clear();
        // Once a save still reading the parts is done.
        if (_replayFolder is { } folder)
            _ = Task.WhenAll(Task.Delay(TimeSpan.FromSeconds(10)), _replayJoin ?? Task.CompletedTask).ContinueWith(_ =>
            {
                try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
                catch (Exception held) when (held is IOException or UnauthorizedAccessException) { Diagnostics.Log.Swallowed(held); }
            }, TaskScheduler.Default);
    }

    internal async void SaveReplay()
    {
        try { await SaveReplayAsync(); }
        catch (Exception failure) { Unexpected(failure); }
    }

    // The saved file, or null when there was nothing or it failed (said on the view).
    internal async Task<string?> SaveReplayAsync()
    {
        if (!_replayOn || _savingReplay) return null;
        _savingReplay = true;
        try
        {
            // What is being written now goes in too: it ends here, and the next part starts at once.
            if (_replayPart is { } current)
            {
                _replayPart = null;
                current.Finish();
                StartReplayPart();
            }
            // Every part that has ended, this one and any still finishing; their own followers may not have kept them yet.
            ViewRecording[] ending = [.. _replayOpen.Keys.Where(part => part != _replayPart)];
            await Task.WhenAny(Task.WhenAll(ending.Select(part => part.Completion)), Task.Delay(TimeSpan.FromSeconds(10)));
            await UiThread.Back(this);
            if (_cleaned || IsDisposed || !_replayOn) return null;
            foreach (ViewRecording part in ending)
                if (part.Completion.IsCompletedSuccessfully) Keep(part, part.Completion.Result);
            var chosen = new List<(long Order, string File, double Seconds)>();
            int length = Pictures.ReplaySeconds();
            for (int i = _replayParts.Count - 1; i >= 0 && chosen.Sum(part => part.Seconds) < length; i--)
                chosen.Insert(0, _replayParts[i]);
            if (chosen.Count == 0) { Say(T("pip.state.nothingRecorded")); return null; }
            // Settings are read here; the file is named and placed off the UI thread, once it is whole.
            string recordings = Pictures.RecordingFolderInUse;
            DateTime at = Pictures.Now();
            var shelf = new PictureShelf { RecordingFolder = () => recordings, Now = () => at };
            string temp = Path.Combine(_replayFolder!, $"save {++_replayOrder:D6}.mp4");
            string[] files = [.. chosen.Select(part => part.File)];
            int joined = 0;
            string? path = null;
            bool placing = false;
            Task<Exception?> join = Task.Run(() =>
            {
                try
                {
                    // Only the newest parts that match: a crop, a turn or another display in between changes the picture's shape.
                    IReadOnlyList<string> matching = VideoJoin.Joinable(files);
                    joined = matching.Count;
                    if (joined == 0) return null;
                    VideoJoin.Join(matching, temp);
                    // Joined beside the parts and moved once whole: WinScreen closing meanwhile leaves nothing broken in
                    // the recordings folder.
                    placing = true;
                    path = shelf.NewRecordingPath();
                    File.Move(temp, path, overwrite: true);
                    return null;
                }
                catch (Exception failure) when (failure is SharpGen.Runtime.SharpGenException or System.Runtime.InteropServices.COMException or
                    InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    Forget(temp);
                    if (path is not null) Forget(path);
                    return failure;
                }
            });
            TrackJoin(join);
            _replayJoin = join;
            Exception? failed = await join;
            await UiThread.Back(this);
            if (failed is null && joined == 0)
            {
                if (!_cleaned && !IsDisposed) Say(T("pip.state.nothingRecorded"));
                return null;
            }
            double seconds = chosen.TakeLast(joined).Sum(part => part.Seconds);
            if (failed is not null)
            {
                Diagnostics.Log.Error("view.replayFailed", failed);
                if (!_cleaned && !IsDisposed)
                    Problem?.Invoke(string.Format(T("errors.pip.recordFailed"), placing ? failed.Message : $"0x{failed.HResult:X8}"));
                return null;
            }
            Diagnostics.Log.Event("view.replaySaved", ("parts", joined), ("left", files.Length - joined), ("seconds", (int)Math.Round(seconds)));
            if (!_cleaned && !IsDisposed) Say(T("pip.state.recordingSaved"), path!);
            return path;
        }
        finally
        {
            _savingReplay = false;
            foreach (string file in _replayLater) Forget(file);
            _replayLater.Clear();
        }
    }

    private ToolStripMenuItem BuildReplayItem()
    {
        _replayItem = new ToolStripMenuItem(ReplayText(T("pip.replay"))).WithIcon(MenuParts.History);
        _keepReplayItem = StayingOpen.Keep(new ToolStripMenuItem(ReplayText(T("pip.replay.keep")), MenuParts.Icon(MenuParts.Record), (_, _) =>
        {
            SetReplay(!_replayOn);
            RefreshReplayItems();
        }));
        _saveReplayItem = new ToolStripMenuItem(ReplayText(T("pip.replay.save")), MenuParts.Icon(MenuParts.Save), (_, _) => SaveReplay());
        _replayNote = new NoteRow(T("pip.replay.recording"));
        _replayItem.DropDownItems.AddRange([_keepReplayItem, _saveReplayItem, _replayNote]);
        _replayItem.DropDownOpening += (_, _) => RefreshReplayItems();
        _replayTurn.Tick += (_, _) => TurnReplayPart();
        return _replayItem;
    }

    private string ReplayText(string text) => string.Format(System.Globalization.CultureInfo.CurrentCulture, text, TimeText.Of(Pictures.ReplaySeconds()));

    private void RefreshReplayItems()
    {
        _keepReplayItem.Text = ReplayText(T("pip.replay.keep"));
        _saveReplayItem.Text = ReplayText(T("pip.replay.save"));
        bool can = _thumbnail is not null && RecordingRefusedBecause() is null;
        _keepReplayItem.Checked = _replayOn;
        _keepReplayItem.Enabled = can || _replayOn;
        _saveReplayItem.Enabled = _replayOn && !_savingReplay && (_replayParts.Count > 0 || _replayPart is not null);
        _replayNote.Available = _replayOn && _recording is not null;
    }
}
