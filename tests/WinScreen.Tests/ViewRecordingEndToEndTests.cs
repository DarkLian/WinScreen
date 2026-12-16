using System.Diagnostics;
using System.Reflection;
using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Tray;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

// Owner, 23 Nov: Picture > Record makes an MP4 of what the view shows: crop, zoom and turn as shown, every covered part
// black in every frame, never the screen. It stops cleanly, the file finished, however the recording ends: Stop, the
// view closing or minimized, capture starting again, WinScreen exiting. Recordings go to the test's own folder.
[Trait("Category", "RealWindows")]
public sealed class ViewRecordingEndToEndTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static void OnUiThread(Action<Action<int>> test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                test(ms =>
                {
                    long end = Environment.TickCount64 + ms;
                    while (Environment.TickCount64 < end) { Application.DoEvents(); Thread.Sleep(5); }
                });
            }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static bool Black(Color c) => c.R < 50 && c.G < 50 && c.B < 50;
    private static bool Red(Color c) => c.R > 140 && c.G < 100 && c.B < 100;
    private static bool Green(Color c) => c.G > 140 && c.R < 100 && c.B < 120;
    private static bool Blue(Color c) => c.B > 140 && c.R < 100;

    private sealed record Scene(TrayApplication App, PipWindow View, TargetProcess Target, string Folder, Action<int> Pump);

    // A view of a window red on the left and blue on the right, drawn by capture, recordings to a folder of the test's.
    private void WithView(Action<Scene> test, bool sound = false, Rectangle? bounds = null, int recordingRate = 0)
    {
        if (!ViewRecording.Supported) { Skipped.Because("Windows' video encoder isn't on this PC (an N edition)."); return; }
        string folder = Directory.CreateTempSubdirectory("winscreen-recording-").FullName;
        using var target = new TargetProcess(bounds ?? new Rectangle(240, 200, 420, 300), "C81E1E,1E64C8", "Recording source");
        try
        {
            OnUiThread(pump =>
            {
                Desktop.GainForegroundRights();
                var controller = new WindowController([], new ChangeJournal(Path.Combine(folder, "journal.json")));
                var settings = new AppSettings { ShowToolbar = false, Notifications = NotificationMode.Problems, WelcomeShown = true,
                    PipViews = new PipViewPreferences { KeepHiddenOnNewViews = false } };
                using var app = new TrayApplication(controller, settings, Path.Combine(folder, "settings.json"), startup: Setup.OwnStartup());
                app.Pictures = new PictureShelf
                {
                    Saves = () => false, PutPicture = _ => { }, PutText = _ => { }, ShowFile = _ => { },
                    RecordingFolder = () => Path.Combine(folder, "recordings"), RecordsSound = () => sound,
                    RecordingRate = () => recordingRate,
                };
                MethodInfo run = typeof(TrayApplication).GetMethod("Run", BindingFlags.Instance | BindingFlags.NonPublic)!;
                try
                {
                    run.Invoke(app, [AppCommand.OpenPip, target.Handle]);
                    pump(200);
                    PipWindow view = Field<Dictionary<nint, PipWindow>>(app, "_pips")[target.Handle];
                    Assert.True(Desktop.WaitFor(() => view.CanTurn, 15000, () => pump(20)), view.DiagnosticSnapshot);
                    test(new Scene(app, view, target, folder, pump));
                }
                finally
                {
                    foreach (Form opened in Application.OpenForms.OfType<Form>().Where(form => form is StillPicture or ViewAreaPicker or KeptAreaOverlay).ToArray())
                        opened.Close();
                    if (!app.Exiting) app.ExitThread();
                    pump(200);
                }
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    private static ViewRecording Start(Scene scene)
    {
        scene.View.Run(AppCommand.ViewRecord);
        Assert.True(scene.View.IsOn(AppCommand.ViewRecord), scene.View.RecordingRefusedBecause() ?? "Recording didn't start.");
        return scene.View.ActiveRecording!;
    }

    private static RecordingResult Finished(Scene scene, ViewRecording recording)
    {
        Assert.True(Desktop.WaitFor(() => recording.Completion.IsCompleted, 20000, () => scene.Pump(20)), "The recording never finished.");
        RecordingResult result = recording.Completion.Result;
        Assert.True(result.File is not null && File.Exists(result.File), $"No file: {result}");
        return result;
    }

    // The view's own capture rate (its display's refresh for "match"; Windows' software renderer draws at most 30), as
    // the recording takes it.
    private static int ExpectedRate(PipWindow view, Size frame)
    {
        int rate = view.EffectivePreferences.FrameRate;
        if (rate == 0) rate = PipDisplay.CachedRefresh(view.Handle);
        if (view.BackendKind == PipBackendKind.WgcSoftware) rate = Math.Min(rate, 30);
        return RecordingGeometry.RateFor(rate, frame);
    }

    private static void SteadyAt(VideoFile video, int rate)
    {
        for (int i = 1; i < video.Times.Count; i++)
            Assert.InRange(video.Times[i] - video.Times[i - 1], 10_000_000 / rate - 2, 10_000_000 / rate + 2);
    }

    // Where a point of the source (from the window's visible corner) is in a recorded frame, as the view showed it.
    private static Point FrameSpot(PipWindow view, Point source, Size frame)
    {
        Rectangle shown = Field<Rectangle>(view, "_lastShown"), whole = Field<Rectangle>(view, "_whole");
        ViewTurn turn = view.Turn;
        Point inShown = turn.ToView(new Point(source.X + whole.X - shown.X, source.Y + whole.Y - shown.Y), shown.Size);
        Rectangle box = RecordingGeometry.Letterbox(turn.Oriented(shown.Size), frame);
        Size oriented = turn.Oriented(shown.Size);
        return new Point(box.X + inShown.X * box.Width / oriented.Width, box.Y + inShown.Y * box.Height / oriented.Height);
    }

    [WgcFact]
    public void A_recording_has_the_steady_rate_the_changes_and_the_cover_black_in_every_frame()
    {
        WithView(scene =>
        {
            PipWindow view = scene.View;
            var cover = new Rectangle(280, 90, 90, 70);
            view.SetCovers([cover]);
            scene.Pump(400);
            Rectangle shown = Field<Rectangle>(view, "_lastShown");
            Size expected = RecordingGeometry.FrameSize(shown.Size);
            var clock = Stopwatch.StartNew();
            ViewRecording recording = Start(scene);
            for (int i = 0; i < 8; i++)
            {
                scene.Target.SetColors(i % 2 == 0 ? "1EC81E,1E64C8" : "C81E1E,1E64C8");
                // Half see-through for a while: the recording is the picture, not the screen.
                if (i == 3) view.Overrides = view.Overrides with { OpacityPercent = 50 };
                scene.Pump(400);
            }
            view.Overrides = view.Overrides with { OpacityPercent = null };
            scene.View.Run(AppCommand.ViewRecord);
            double seconds = clock.Elapsed.TotalSeconds;
            Assert.False(view.IsOn(AppCommand.ViewRecord));
            RecordingResult result = Finished(scene, recording);
            Assert.True(Desktop.WaitFor(() => view.LastRecording is not null, 5000, () => scene.Pump(20)));
            Assert.Equal(PipChipState.SavedFile, view.ChipShown);
            output.WriteLine($"{result}, {seconds:0.00} s, shown {shown}");

            // Every frame: nothing under a cover may ever show.
            using VideoFile video = VideoFile.Read(result.File!, _ => true);
            Assert.Equal(expected, video.Size);
            Assert.Equal(ExpectedRate(view, expected), result.Rate);
            SteadyAt(video, result.Rate);
            Assert.InRange(video.Frames, (int)(seconds * result.Rate * 0.7), (int)(seconds * result.Rate) + 3);
            Point covered = FrameSpot(view, new Point(cover.X + cover.Width / 2, cover.Y + cover.Height / 2), video.Size);
            Point left = FrameSpot(view, new Point(100, 150), video.Size), right = FrameSpot(view, new Point(380, 250), video.Size);
            bool sawRed = false, sawGreen = false;
            foreach ((int index, Bitmap picture) in video.Kept)
            {
                Assert.True(Black(picture.GetPixel(covered.X, covered.Y)), $"Frame {index} shows {picture.GetPixel(covered.X, covered.Y)} under the cover.");
                // Near its edges too, a few pixels in.
                Point corner = FrameSpot(view, new Point(cover.X + 4, cover.Y + 4), video.Size);
                Assert.True(Black(picture.GetPixel(corner.X, corner.Y)), $"Frame {index} shows {picture.GetPixel(corner.X, corner.Y)} at the cover's corner.");
                Assert.True(Blue(picture.GetPixel(right.X, right.Y)), $"Frame {index} right half {picture.GetPixel(right.X, right.Y)}.");
                sawRed |= Red(picture.GetPixel(left.X, left.Y));
                sawGreen |= Green(picture.GetPixel(left.X, left.Y));
            }
            Assert.True(sawRed && sawGreen, $"The window's change isn't in the recording: red {sawRed}, green {sawGreen}.");
        });
    }

    public static TheoryData<int, bool, bool> Turns() => new() { { 1, false, false }, { 0, true, false }, { 3, true, true } };

    // A cover in one corner of the cropped part tells every turn and mirror apart: it must land where the view shows it,
    // and the opposite corner must not be black.
    [WgcTheory]
    [MemberData(nameof(Turns))]
    public void Crop_zoom_turn_and_mirror_are_recorded_as_the_view_shows_them(int turns, bool mirrored, bool zoomed)
    {
        WithView(scene =>
        {
            PipWindow view = scene.View;
            view.SetCrop(new Rectangle(120, 40, 240, 200));
            if (zoomed) view.ZoomAt(new PointF(0.5f, 0.5f), 1.3);
            var cover = new Rectangle(152, 72, 28, 24);
            view.SetCovers([cover]);
            var turn = new ViewTurn(turns, mirrored);
            for (int i = 0; i < turns; i++) view.Run(AppCommand.ViewRotateRight);
            if (mirrored) view.Run(AppCommand.ViewMirrorAcross);
            Assert.True(Desktop.WaitFor(() => view.Turn == turn, 5000, () => scene.Pump(20)), $"Turned {view.Turn}, wanted {turn}.");
            scene.Pump(500);
            Rectangle shown = Field<Rectangle>(view, "_lastShown");
            ViewRecording recording = Start(scene);
            scene.Pump(1500);
            view.Run(AppCommand.ViewRecord);
            RecordingResult result = Finished(scene, recording);
            using VideoFile video = VideoFile.Read(result.File!, index => index % 5 == 2);
            Assert.Equal(RecordingGeometry.FrameSize(turn.Oriented(shown.Size)), video.Size);
            Point covered = FrameSpot(view, new Point(cover.X + cover.Width / 2, cover.Y + cover.Height / 2), video.Size);
            Point opposite = FrameSpot(view, new Point(cover.X + 160, cover.Y + 125), video.Size);
            Point left = FrameSpot(view, new Point(190, 140), video.Size), right = FrameSpot(view, new Point(300, 140), video.Size);
            output.WriteLine($"{turn}, zoomed {zoomed}: shown {shown}, video {video.Size}, cover at {covered}, opposite {opposite}");
            foreach ((int index, Bitmap picture) in video.Kept)
            {
                Assert.True(Black(picture.GetPixel(covered.X, covered.Y)), $"Frame {index}: the cover at {covered} is {picture.GetPixel(covered.X, covered.Y)}.");
                Assert.True(Blue(picture.GetPixel(opposite.X, opposite.Y)), $"Frame {index}: the opposite corner at {opposite} is {picture.GetPixel(opposite.X, opposite.Y)}.");
                Assert.True(Red(picture.GetPixel(left.X, left.Y)), $"Frame {index} at {left}: {picture.GetPixel(left.X, left.Y)}.");
                Assert.True(Blue(picture.GetPixel(right.X, right.Y)), $"Frame {index} at {right}: {picture.GetPixel(right.X, right.Y)}.");
            }
        });
    }

    [WgcFact]
    public void A_size_change_while_recording_keeps_the_first_size()
    {
        WithView(scene =>
        {
            Size first = RecordingGeometry.FrameSize(Field<Rectangle>(scene.View, "_lastShown").Size);
            ViewRecording recording = Start(scene);
            scene.Pump(800);
            scene.Target.Resize(560, 260);
            scene.Pump(800);
            scene.View.ZoomAt(new PointF(0.5f, 0.5f), 1.4);
            scene.Pump(800);
            scene.View.Run(AppCommand.ViewRecord);
            RecordingResult result = Finished(scene, recording);
            using VideoFile video = VideoFile.Read(result.File!, index => index == 5);
            Assert.Equal(first, video.Size);
            Assert.InRange(video.Frames, (int)(1.6 * result.Rate), (int)(3 * result.Rate));
        });
    }

    // Owner, 23 Nov: the recording's rate matches the view's.
    [WgcTheory]
    [InlineData(24)]
    [InlineData(60)]
    [InlineData(144)]
    public void A_recording_has_the_views_frame_rate(int viewRate)
    {
        WithView(scene =>
        {
            scene.View.Overrides = scene.View.Overrides with { FrameRate = viewRate };
            scene.Pump(300);
            Size frame = RecordingGeometry.FrameSize(Field<Rectangle>(scene.View, "_lastShown").Size);
            int expected = ExpectedRate(scene.View, frame);
            var clock = Stopwatch.StartNew();
            ViewRecording recording = Start(scene);
            scene.Target.Animate(viewRate);
            scene.Pump(2000);
            scene.View.Run(AppCommand.ViewRecord);
            double seconds = clock.Elapsed.TotalSeconds;
            RecordingResult result = Finished(scene, recording);
            using VideoFile video = VideoFile.Read(result.File!);
            output.WriteLine($"view {viewRate}, recorded {result.Rate}, {video.Frames} frames in {seconds:0.00} s, {scene.View.BackendKind}");
            Assert.Equal(expected, result.Rate);
            SteadyAt(video, result.Rate);
            Assert.InRange(video.Frames, (int)(seconds * result.Rate * 0.7), (int)(seconds * result.Rate) + 3);
        });
    }

    // Owner, 23 Nov: Settings' recording frame rate, above or below the view's own. Above it, the capture runs as fast
    // while it records, so nearly every frame is new (the window changes every 1/60 s); below, frames are left out.
    [WgcTheory]
    [InlineData(30, 60)]
    [InlineData(144, 30)]
    public void A_recording_at_the_rate_chosen_in_Settings(int viewRate, int recordingRate)
    {
        WithView(scene =>
        {
            scene.View.Overrides = scene.View.Overrides with { FrameRate = viewRate };
            scene.Target.Animate(60);
            scene.Pump(500);
            var clock = Stopwatch.StartNew();
            ViewRecording recording = Start(scene);
            Assert.Equal(recordingRate, recording.RequestedRate);
            scene.Pump(2500);
            scene.View.Run(AppCommand.ViewRecord);
            double seconds = clock.Elapsed.TotalSeconds;
            RecordingResult result = Finished(scene, recording);
            using VideoFile video = VideoFile.Read(result.File!, _ => true);
            Point spot = FrameSpot(scene.View, new Point(17, 150), video.Size);
            int changed = 0;
            for (int i = 1; i < video.Kept.Count; i++)
            {
                Color before = video.Kept[i - 1].Picture.GetPixel(spot.X, spot.Y), now = video.Kept[i].Picture.GetPixel(spot.X, spot.Y);
                if (Math.Abs(before.R - now.R) + Math.Abs(before.G - now.G) + Math.Abs(before.B - now.B) > 6) changed++;
            }
            double share = changed / (double)Math.Max(1, video.Frames - 1);
            output.WriteLine($"view {viewRate}, asked {recordingRate}: recorded {result.Rate}, {video.Frames} frames in {seconds:0.00} s, {share:P0} new, {scene.View.BackendKind}");
            Assert.Equal(recordingRate, result.Rate);
            SteadyAt(video, result.Rate);
            Assert.InRange(video.Frames, (int)(seconds * result.Rate * 0.7), (int)(seconds * result.Rate) + 3);
            // Faster than the view: without the capture keeping up, only about half would be new.
            if (recordingRate > viewRate && scene.View.BackendKind != PipBackendKind.WgcSoftware)
                Assert.True(share > 0.75, $"Only {share:P0} of the frames are new: the capture didn't run at the recording's rate.");
            // After, the view is back at its own rate.
            Assert.Equal(viewRate, scene.View.EffectivePreferences.FrameRate);
        }, recordingRate: recordingRate);
    }

    public static TheoryData<string> Endings() => ["closed", "minimized", "captureRestarted", "exit", "originalClosed"];

    [WgcTheory]
    [MemberData(nameof(Endings))]
    public void However_a_recording_ends_its_file_is_finished(string ending)
    {
        WithView(scene =>
        {
            ViewRecording recording = Start(scene);
            scene.Pump(1500);
            switch (ending)
            {
                case "closed": scene.View.Close(); break;
                case "minimized": scene.View.Run(AppCommand.ViewMinimize); break;
                case "captureRestarted": scene.View.ApplyPipPreferences(new PipPreferences { Backend = PipBackendPreference.Wgc }); break;
                case "exit": scene.App.ExitThread(); break;
                case "originalClosed": Native.User32.PostMessage(scene.Target.Handle, 0x0010 /* WM_CLOSE */, 0, 0); break;
            }
            if (ending == "exit") Assert.True(recording.Completion.IsCompleted, "Exit didn't wait for the recording to finish.");
            RecordingResult result = Finished(scene, recording);
            if (ending is "minimized" or "captureRestarted")
            {
                Assert.True(Desktop.WaitFor(() => scene.View.LastRecording is not null, 5000, () => scene.Pump(20)));
                Assert.False(scene.View.IsOn(AppCommand.ViewRecord));
            }
            using VideoFile video = VideoFile.Read(result.File!);
            output.WriteLine($"{ending}: {result}, read {video.Frames} frames of {video.Size}");
            Assert.InRange(video.Frames, (int)(0.8 * result.Rate), (int)(2.3 * result.Rate));
        });
    }

    // PIP-547: Rotate or mirror, Colors and brightness and Several areas greyed out without a word where capture
    // can't draw a hidden original (always on Windows 10, where Keep hidden is on by default).
    [WgcFact]
    public void Picture_items_greyed_for_want_of_capture_say_why_as_record_does()
    {
        WithView(scene =>
        {
            Assert.Null(scene.View.PictureNote);
            scene.View.Run(AppCommand.ViewKeepHidden);
            Assert.True(Desktop.WaitFor(() => scene.View.KeepsUpdating, 5000, () => scene.Pump(20)));
            scene.Pump(1500);
            string? note = scene.View.PictureNote;
            output.WriteLine($"Windows build {Environment.OSVersion.Version.Build}: can turn {scene.View.CanTurn}, note '{note}'");
            if (scene.View.CanTurn) Assert.Null(note);
            else Assert.Equal(scene.View.PictureRefusedBecause(), note);
            if (Environment.OSVersion.Version.Build < 22000)
                Assert.Equal(Localization.UiText.T("pip.picture.notHidden"), note);
        });
    }

    [WgcFact]
    public void A_hidden_original_records_where_capture_can_draw_it_and_says_why_not_elsewhere()
    {
        WithView(scene =>
        {
            scene.View.Run(AppCommand.ViewKeepHidden);
            Assert.True(Desktop.WaitFor(() => scene.View.KeepsUpdating, 5000, () => scene.Pump(20)));
            scene.Pump(1500);
            string? refused = scene.View.RecordingRefusedBecause();
            output.WriteLine($"Windows build {Environment.OSVersion.Version.Build}: {refused ?? "records"}");
            if (Environment.OSVersion.Version.Build < 22000)
                Assert.Equal(Localization.UiText.T("pip.record.notHidden"), refused);
            if (refused is not null)
            {
                scene.View.Run(AppCommand.ViewRecord);
                Assert.False(scene.View.IsOn(AppCommand.ViewRecord));
                Assert.Null(scene.View.ActiveRecording);
                return;
            }
            ViewRecording recording = Start(scene);
            scene.Pump(1500);
            scene.View.Run(AppCommand.ViewRecord);
            using VideoFile video = VideoFile.Read(Finished(scene, recording).File!);
            Assert.True(video.Frames > 20);
        });
    }

    // The display's rate is asked of Windows off the UI thread and is 60 until it answers. A Standard view didn't ask
    // until Record moved it to capture, so the first recording of a run, or the first after a display change, took 60
    // for its whole file (a 144 Hz display: later recordings 144).
    [WgcFact]
    public void A_standard_views_first_recording_after_the_display_rate_was_forgotten_has_the_displays_rate()
    {
        WithView(scene =>
        {
            scene.View.ApplyPipPreferences(new PipPreferences { Backend = PipBackendPreference.Dwm });
            Assert.True(Desktop.WaitFor(() => scene.View.BackendKind == PipBackendKind.DwmThumbnail, 5000, () => scene.Pump(20)));
            // As a display change does, and as a new run starts.
            PipDisplay.InvalidateRefresh();
            scene.Pump(1500);
            ViewRecording recording = Start(scene);
            scene.Target.Animate(60);
            scene.Pump(1500);
            scene.View.Run(AppCommand.ViewRecord);
            RecordingResult result = Finished(scene, recording);
            int display = PipDisplay.RefreshKnown(scene.View.Handle).Result;
            using VideoFile video = VideoFile.Read(result.File!, _ => false);
            output.WriteLine($"display {display} Hz, recorded {result.Rate}");
            Assert.Equal(RecordingGeometry.RateFor(scene.View.BackendKind == PipBackendKind.WgcSoftware ? Math.Min(display, 30) : display, video.Size), result.Rate);
        });
    }

    [WgcFact]
    public void A_view_in_standard_mode_records_by_capture_and_goes_back_after()
    {
        WithView(scene =>
        {
            scene.View.ApplyPipPreferences(new PipPreferences { Backend = PipBackendPreference.Dwm });
            Assert.True(Desktop.WaitFor(() => scene.View.BackendKind == PipBackendKind.DwmThumbnail, 5000, () => scene.Pump(20)));
            ViewRecording recording = Start(scene);
            Assert.True(Desktop.WaitFor(() => scene.View.BackendKind != PipBackendKind.DwmThumbnail, 15000, () => scene.Pump(20)), scene.View.DiagnosticSnapshot);
            scene.Pump(1500);
            scene.View.Run(AppCommand.ViewRecord);
            RecordingResult result = Finished(scene, recording);
            Assert.True(Desktop.WaitFor(() => scene.View.BackendKind == PipBackendKind.DwmThumbnail, 5000, () => scene.Pump(20)));
            using VideoFile video = VideoFile.Read(result.File!, index => index == 10);
            Assert.True(video.Frames > 20);
            Assert.True(Red(video.Kept[0].Picture.GetPixel(20, video.Size.Height / 2)));
        });
    }

    [WgcFact]
    public void A_part_of_the_screen_records_too()
    {
        WithView(scene =>
        {
            Screen screen = Screen.FromHandle(scene.Target.Handle);
            Rectangle region = new(scene.Target.Bounds.X - screen.Bounds.X + 20, scene.Target.Bounds.Y - screen.Bounds.Y + 40, 360, 200);
            typeof(TrayApplication).GetMethod("OpenScreenView", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(scene.App, [new ScreenPipSource(screen.DeviceName, region)]);
            scene.Pump(300);
            PipWindow view = Field<List<PipWindow>>(scene.App, "_viewsInOrder").Last();
            Assert.False(view.SourceIsWindow);
            Assert.True(Desktop.WaitFor(() => view.CanTurn, 15000, () => scene.Pump(20)), view.DiagnosticSnapshot);
            // Out of the way of the part it shows.
            view.Location = new Point(screen.WorkingArea.Right - view.Width - 10, screen.WorkingArea.Bottom - view.Height - 10);
            scene.Pump(500);
            view.Run(AppCommand.ViewRecord);
            ViewRecording recording = view.ActiveRecording ?? throw new InvalidOperationException(view.RecordingRefusedBecause() ?? "Not recording.");
            scene.Pump(1500);
            view.Run(AppCommand.ViewRecord);
            RecordingResult result = Finished(scene, recording);
            Assert.False(result.Sound);
            using VideoFile video = VideoFile.Read(result.File!, index => index == 10);
            Bitmap picture = video.Kept[0].Picture;
            Assert.True(Red(picture.GetPixel(30, video.Size.Height / 2)), $"Left: {picture.GetPixel(30, video.Size.Height / 2)}");
            Assert.True(Blue(picture.GetPixel(video.Size.Width - 30, video.Size.Height / 2)), $"Right: {picture.GetPixel(video.Size.Width - 30, video.Size.Height / 2)}");
            view.Close();
        });
    }

    [WgcFact]
    public void With_sound_on_the_recording_has_the_programs_own_sound()
    {
        WithView(scene =>
        {
            if (Native.AudioSessions.Instance.Devices().Length == 0) { Skipped.Because("This PC has no sound output."); return; }
            scene.Target.PlayTone();
            scene.Pump(500);
            ViewRecording recording = Start(scene);
            scene.Pump(3000);
            scene.View.Run(AppCommand.ViewRecord);
            RecordingResult result = Finished(scene, recording);
            output.WriteLine(result.ToString());
            if (result.SoundRefused) { Skipped.Because("Windows didn't share the program's sound here (no sound device?)."); return; }
            using VideoFile video = VideoFile.Read(result.File!);
            output.WriteLine($"{video.Frames} frames, sound {video.SoundSeconds:0.00} s at level {video.SoundLevel:0.0000}");
            Assert.True(video.HasSound);
            Assert.InRange(video.SoundSeconds, video.Frames / (double)result.Rate - 0.6, video.Frames / (double)result.Rate + 0.6);
            Assert.True(video.SoundLevel > 0.003, $"The tone isn't in the recording (level {video.SoundLevel}).");
        }, sound: true);
    }

    // Owner, 23 Nov: recording the sound is its own setting, and it respects the view's Mute: muted, the recording is
    // silent; unmuted while recording, the sound comes in from then on.
    [WgcFact]
    public void A_muted_view_records_silence_until_it_is_unmuted()
    {
        WithView(scene =>
        {
            if (Native.AudioSessions.Instance.Devices().Length == 0) { Skipped.Because("This PC has no sound output."); return; }
            scene.Target.PlayTone();
            Assert.True(Desktop.WaitFor(() => scene.View.SoundState?.Invoke() is not null, 5000, () => scene.Pump(50)),
                "The program's sound never showed in Windows' mixer.");
            scene.View.Run(AppCommand.ViewMute);
            Assert.True(scene.View.IsOn(AppCommand.ViewMute));
            ViewRecording recording = Start(scene);
            Assert.True(recording.Muted);
            scene.Pump(2000);
            scene.View.Run(AppCommand.ViewMute);
            Assert.False(scene.View.IsOn(AppCommand.ViewMute));
            Assert.False(recording.Muted);
            scene.Pump(2000);
            scene.View.Run(AppCommand.ViewRecord);
            RecordingResult result = Finished(scene, recording);
            if (result.SoundRefused) { Skipped.Because("Windows didn't share the program's sound here."); return; }
            using VideoFile video = VideoFile.Read(result.File!);
            output.WriteLine("Quarter-second levels: " + string.Join(" ", video.SoundLevels.Select(level => level.ToString("0.0000"))));
            Assert.True(video.SoundLevels.Count >= 14, $"Only {video.SoundLevels.Count} quarters of sound.");
            // Muted for the first two seconds, a quarter's leeway at the change.
            Assert.All(video.SoundLevels.Take(6), level => Assert.True(level < 0.001, $"Sound while muted: {level}."));
            Assert.All(video.SoundLevels.Skip(10).SkipLast(1), level => Assert.True(level > 0.005, $"No sound once unmuted: {level}."));
        }, sound: true);
    }
}
