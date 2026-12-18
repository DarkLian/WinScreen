using System.Runtime.InteropServices;
using System.Diagnostics;
using Microsoft.Win32.SafeHandles;

namespace WinScreen.TestTarget;

/// <summary>
/// A plain window in its own process for the tests to act on, so they never touch a real app.
/// It prints its window handle, then takes one command a line on standard input ("color RRGGBB[,RRGGBB]",
/// "browserlike", "hang", "exit" and the others below; TargetProcess has a method for each), and reports clicks,
/// typing and what each command did on standard output.
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var options = args.Chunk(2).ToDictionary(pair => pair[0], pair => pair[1]);
        string Get(string name, string fallback) => options.GetValueOrDefault(name, fallback);
        // Older apps aren't per-monitor aware; Windows scales them, and their coordinates differ from the screen's.
        Application.SetHighDpiMode(Get("--dpi", "permonitorv2") switch
        {
            "unaware" => HighDpiMode.DpiUnaware,
            "system" => HighDpiMode.SystemAware,
            _ => HighDpiMode.PerMonitorV2,
        });

        var window = new TargetForm(
            new Rectangle(int.Parse(Get("--left", "200")), int.Parse(Get("--top", "200")),
                int.Parse(Get("--width", "400")), int.Parse(Get("--height", "300"))),
            Get("--title", "WinScreen test target"),
            Get("--colors", "C81E1E"));
        using var unhang = new ManualResetEventSlim();

        if (options.TryGetValue("--owner", out string? ownerText))
        {
            // A popup of another program's window, from this separate process.
            window.Shown += (_, _) =>
            {
                window.FormBorderStyle = FormBorderStyle.None;
                NativeShow.SetWindowLongPtr(window.Handle, -8, (nint)long.Parse(ownerText));
            };
        }
        if (options.TryGetValue("--relay", out string? pipe))
        {
            // Started as administrator for a run that keeps an administrator window in front: this window takes the
            // focus when asked, and the test's input is sent from here, where Windows lets it in.
            Relay.HideConsole();
            window.FormBorderStyle = FormBorderStyle.Sizable;
            Rectangle asked = window.Bounds;
            window.Shown += (_, _) =>
            {
                // Started this way it can come up maximized, covering the test's windows: back to its own small place.
                window.WindowState = FormWindowState.Normal;
                window.Bounds = asked;
                new Thread(() => Relay.Serve(pipe, window)) { IsBackground = true }.Start();
            };
            Application.Run(window);
            return;
        }
        if (options.TryGetValue("--alone-for", out string? lifetime))
        {
            // Started without a test to talk to (as administrator, through Windows' prompt): a title bar from the
            // start, no commands, and gone after this many milliseconds, since the test can't close it.
            window.FormBorderStyle = FormBorderStyle.Sizable;
            var end = new System.Windows.Forms.Timer { Interval = int.Parse(lifetime) };
            end.Tick += (_, _) => window.Close();
            window.Shown += (_, _) => end.Start();
            Application.Run(window);
            return;
        }

        window.Shown += (_, _) =>
        {
            Console.Out.WriteLine(window.Handle.ToInt64());
            Console.Out.Flush();
            var input = new Thread(() =>
            {
                while (Console.In.ReadLine() is { } line)
                {
                    string[] parts = line.Split(' ', 2);
                    if (parts[0] == "exit")
                        break;
                    if (parts[0] == "color")
                        window.BeginInvoke(() => window.SetColors(parts[1]));
                    if (parts[0] == "animate")
                        window.BeginInvoke(() => window.Animate(int.Parse(parts[1])));
                    if (parts[0] == "size")
                        window.BeginInvoke(() =>
                        {
                            string[] dimensions = parts[1].Split(' ');
                            window.Size = new Size(int.Parse(dimensions[0]), int.Parse(dimensions[1]));
                        });
                    if (parts[0] == "minimum")
                        window.BeginInvoke(() =>
                        {
                            string[] dimensions = parts[1].Split(' ');
                            window.MinimumSize = new Size(int.Parse(dimensions[0]), int.Parse(dimensions[1]));
                            Console.WriteLine("minimum");
                            Console.Out.Flush();
                        });
                    if (parts[0] == "layered")
                        window.BeginInvoke(window.CreateUnattributedLayeredWindow);
                    if (parts[0] == "plain")
                        window.BeginInvoke(() => window.CreatePlainWindow(parts[1]));
                    if (parts[0] == "refuselayered")
                        window.BeginInvoke(() =>
                        {
                            window.RefusesLayered = true;
                            Console.WriteLine("refusing");
                            Console.Out.Flush();
                        });
                    if (parts[0] == "frame")
                        window.BeginInvoke(() =>
                        {
                            window.FormBorderStyle = FormBorderStyle.Sizable;
                            Console.WriteLine("framed");
                            Console.Out.Flush();
                        });
                    if (parts[0] == "text")
                        window.BeginInvoke(() =>
                        {
                            window.Words = parts.Length > 1 ? parts[1] : "";
                            window.Invalidate();
                            window.Update();
                            Console.WriteLine("text");
                            Console.Out.Flush();
                        });
                    if (parts[0] == "button")
                        window.BeginInvoke(() =>
                        {
                            var button = new TargetForm.RecordingButton { Text = "Test control", Bounds = new Rectangle(20, 30, 140, 50) };
                            button.Click += (_, _) => { Console.WriteLine("control-click"); Console.Out.Flush(); };
                            window.Controls.Add(button);
                            Console.WriteLine("button");
                            Console.Out.Flush();
                        });
                    if (parts[0] == "sound")
                        window.BeginInvoke(() =>
                        {
                            // A second of silence, looped: a sound session in Windows' mixer that nobody hears.
                            var wave = new MemoryStream();
                            var writer = new BinaryWriter(wave);
                            const int rate = 8000, bytes = rate * 2;
                            writer.Write("RIFF"u8); writer.Write(36 + bytes); writer.Write("WAVEfmt "u8); writer.Write(16);
                            writer.Write((short)1); writer.Write((short)1); writer.Write(rate); writer.Write(rate * 2);
                            writer.Write((short)2); writer.Write((short)16); writer.Write("data"u8); writer.Write(bytes);
                            writer.Write(new byte[bytes]);
                            wave.Position = 0;
                            var player = new System.Media.SoundPlayer(wave);
                            player.PlayLooping();
                            window.Tag = player;
                            Console.WriteLine("sound");
                            Console.Out.Flush();
                        });
                    if (parts[0] == "tone")
                        window.BeginInvoke(() =>
                        {
                            // A quiet 440 Hz tone, looped: sound for a recording to hear, barely audible in the room.
                            var wave = new MemoryStream();
                            var writer = new BinaryWriter(wave);
                            const int rate = 48000, samples = rate, bytes = samples * 2;
                            writer.Write("RIFF"u8); writer.Write(36 + bytes); writer.Write("WAVEfmt "u8); writer.Write(16);
                            writer.Write((short)1); writer.Write((short)1); writer.Write(rate); writer.Write(rate * 2);
                            writer.Write((short)2); writer.Write((short)16); writer.Write("data"u8); writer.Write(bytes);
                            for (int i = 0; i < samples; i++) writer.Write((short)(Math.Sin(2 * Math.PI * 440 * i / rate) * 32767 * 0.02));
                            wave.Position = 0;
                            var player = new System.Media.SoundPlayer(wave);
                            player.PlayLooping();
                            window.Tag = player;
                            Console.WriteLine("tone");
                            Console.Out.Flush();
                        });
                    if (parts[0] == "corner")
                        window.BeginInvoke(() =>
                        {
                            // A control held to the bottom-right corner, which moves when the window is resized.
                            var corner = new Button
                            {
                                Text = "Corner control", Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                                Bounds = new Rectangle(window.ClientSize.Width - 160, window.ClientSize.Height - 70, 140, 50),
                            };
                            window.Controls.Add(corner);
                            Console.WriteLine("corner");
                            Console.Out.Flush();
                        });
                    if (parts[0] == "scroller")
                        window.BeginInvoke(() =>
                        {
                            // A white page that scrolls, with a coloured "picture" control 200 by 120 at 40, 60 in it, as a
                            // video on a web page.
                            var page = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.White, Name = "page" };
                            page.Controls.Add(new Panel { Bounds = new Rectangle(0, 1600, 10, 10), BackColor = Color.White });
                            // "stripes": black and white, 10 pixels each, so a blur shows grey where it covers them.
                            bool stripes = parts.Length > 1 && parts[1] == "stripes";
                            var picture = new Panel
                            {
                                Name = "picture", Bounds = new Rectangle(40, 60, 200, 120),
                                BackColor = stripes ? Color.White : ColorTranslator.FromHtml("#" + (parts.Length > 1 ? parts[1] : "E8453C")),
                            };
                            if (stripes)
                                picture.Paint += (_, e) =>
                                {
                                    for (int x = 0; x < picture.Width; x += 20) e.Graphics.FillRectangle(Brushes.Black, x, 0, 10, picture.Height);
                                };
                            page.Controls.Add(picture);
                            window.Controls.Add(page);
                            Console.WriteLine("scroller");
                            Console.Out.Flush();
                        });
                    if (parts[0] == "scroll")
                        window.BeginInvoke(() =>
                        {
                            if (window.Controls["page"] is Panel page)
                            {
                                page.AutoScrollPosition = new Point(0, int.Parse(parts[1]));
                                page.Update();
                            }
                            Console.WriteLine("scrolled");
                            Console.Out.Flush();
                        });
                    if (parts[0] == "popup")
                        window.BeginInvoke(() =>
                        {
                            // An owned popup at a screen position, like a browser's link preview.
                            string[] at = parts[1].Split(' ');
                            var popup = new Form
                            {
                                FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
                                Bounds = new Rectangle(int.Parse(at[0]), int.Parse(at[1]), 160, 40), BackColor = Color.Gold, Owner = window,
                            };
                            _ = popup.Handle;
                            if (at.Length > 2 && at[2] == "display")
                            {
                                // Click-through, as a browser's link text and tooltips are.
                                nint style = NativeShow.GetWindowLongPtr(popup.Handle, -20);
                                NativeShow.SetWindowLongPtr(popup.Handle, -20, style | 0x80000 | 0x20);
                                NativeShow.SetLayeredWindowAttributes(popup.Handle, 0, 255, 2);
                            }
                            NativeShow.ShowWindow(popup.Handle, 4); // Shown without taking the focus, as link previews are.
                            Console.WriteLine("popup " + popup.Handle.ToInt64());
                            Console.Out.Flush();
                        });
                    if (parts[0] == "second")
                        window.BeginInvoke(() =>
                        {
                            // Another main window of the same program, with a title bar, telling its own clicks and keys apart.
                            string[] at = parts[1].Split(' ');
                            var second = new Form
                            {
                                Text = "WinScreen test target 2", StartPosition = FormStartPosition.Manual, BackColor = Color.SteelBlue,
                                Bounds = new Rectangle(int.Parse(at[0]), int.Parse(at[1]), int.Parse(at[2]), int.Parse(at[3])),
                                KeyPreview = true,
                            };
                            second.MouseDown += (_, e) => { Console.WriteLine($"second-click {e.X} {e.Y}"); Console.Out.Flush(); };
                            second.KeyPress += (_, e) => { Console.WriteLine($"second-key {e.KeyChar}"); Console.Out.Flush(); };
                            second.Show();
                            Console.WriteLine("second " + second.Handle.ToInt64());
                            Console.Out.Flush();
                        });
                    if (parts[0] == "threadpopup")
                    {
                        // An owned popup made by another UI thread of the same program, as multi-threaded apps do.
                        string[] at = parts[1].Split(' ');
                        nint owner = window.Handle;
                        var ui = new Thread(() =>
                        {
                            var popup = new Form
                            {
                                FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
                                Bounds = new Rectangle(int.Parse(at[0]), int.Parse(at[1]), 160, 40), BackColor = Color.Orange,
                            };
                            _ = popup.Handle;
                            NativeShow.SetWindowLongPtr(popup.Handle, -8, owner); // GWLP_HWNDPARENT: owned across threads.
                            NativeShow.ShowWindow(popup.Handle, 4);
                            popup.MouseClick += (_, e) => { Console.WriteLine($"popup-click {e.X} {e.Y}"); Console.Out.Flush(); };
                            Console.WriteLine("popup " + popup.Handle.ToInt64());
                            Console.Out.Flush();
                            Application.Run();
                        }) { IsBackground = true };
                        ui.SetApartmentState(ApartmentState.STA);
                        ui.Start();
                    }
                    if (parts[0] == "dialog")
                        window.BeginInvoke(() =>
                        {
                            // A question the window asks, as "Save changes?" does.
                            var dialog = new Form
                            {
                                FormBorderStyle = FormBorderStyle.FixedDialog, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
                                Bounds = new Rectangle(window.Left + 40, window.Top + 60, 260, 140), Text = "Save changes?",
                                MinimizeBox = false, MaximizeBox = false,
                            };
                            dialog.Show(window);
                            Console.WriteLine("dialog " + dialog.Handle.ToInt64());
                            Console.Out.Flush();
                        });
                    if (parts[0] == "onclose")
                        window.BeginInvoke(() =>
                        {
                            window.OnClose = parts[1];
                            Console.WriteLine("onclose");
                            Console.Out.Flush();
                        });
                    if (parts[0] == "slow")
                        window.BeginInvoke(() =>
                        {
                            window.SlowMilliseconds = int.Parse(parts[1]);
                            Console.WriteLine("slow");
                            Console.Out.Flush();
                        });
                    if (parts[0] == "contextmenu")
                        window.BeginInvoke(() =>
                        {
                            var menu = new ContextMenuStrip();
                            menu.Items.Add("Probe action");
                            menu.Opened += (_, _) => { Console.WriteLine("context-open " + menu.Handle.ToInt64()); Console.Out.Flush(); };
                            window.ContextMenuStrip = menu;
                            Console.WriteLine("context-ready"); Console.Out.Flush();
                        });
                    if (parts[0] == "recordmessages")
                        window.BeginInvoke(window.RecordMessages);
                    if (parts[0] == "browserlike")
                        window.BeginInvoke(window.BehaveLikeBrowser);
                    if (parts[0] == "nopointer")
                        window.BeginInvoke(window.HidePointer);
                    if (parts[0] == "droptarget")
                        window.BeginInvoke(() => window.TakeDrops(parts.Length > 1 && parts[1] == "activate"));
                    if (parts[0] == "dragsource")
                        window.BeginInvoke(() => window.StartDragsWith(parts[1]));
                    if (parts[0] == "captionhit")
                        window.BeginInvoke(() => window.UseCaptionHit(int.Parse(parts[1])));
                    if (parts[0] == "titlebar")
                        window.BeginInvoke(window.UseTitleBar);
                    if (parts[0] == "tabrow")
                        window.BeginInvoke(window.UseTabRow);
                    if (parts[0] == "hang")
                    {
                        unhang.Reset();
                        window.BeginInvoke(() =>
                        {
                            Console.WriteLine("hung");
                            Console.Out.Flush();
                            var blocked = Stopwatch.StartNew();
                            while (!unhang.IsSet && blocked.ElapsedMilliseconds < 10000) Thread.Sleep(10);
                        });
                    }
                    if (parts[0] == "unhang")
                    {
                        unhang.Set();
                        window.BeginInvoke(() => { Console.WriteLine("responsive"); Console.Out.Flush(); });
                    }
                }

                window.BeginInvoke(window.Close);
            }) { IsBackground = true };
            input.Start();
        };

        Application.Run(window);
    }
}

internal static partial class NativeShow
{
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ShowWindow(nint window, int command);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    internal static partial nint GetWindowLongPtr(nint window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    internal static partial nint SetWindowLongPtr(nint window, int index, nint value);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
}

internal sealed partial class TargetForm : Form
{
    [LibraryImport("kernel32.dll", EntryPoint = "CreateWaitableTimerExW")]
    private static partial nint CreateWaitableTimerEx(nint attributes, nint name, uint flags, uint access);
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWaitableTimerEx(SafeWaitHandle timer, in long due, int period,
        nint callback, nint argument, nint context, uint tolerance);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(nint hwnd, int message, nint wparam, nint lparam);
    private readonly ManualResetEvent _animationStop = new(false);
    private bool _animating;
    // Large dark words on a light band at the top, for text recognition.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal string Words { get; set; } = "";
    private int _animationPending, _phase;

    public void Animate(int rate)
    {
        if (_animating) return;
        _animating = true;
        nint hwnd = Handle;
        FormClosed += (_, _) => _animationStop.Set();
        var worker = new Thread(() =>
        {
            using var timer = new EventWaitHandle(false, EventResetMode.AutoReset);
            nint native = CreateWaitableTimerEx(0, 0, 2, 0x1F0003);
            if (native == 0) return;
            timer.SafeWaitHandle = new SafeWaitHandle(native, true);
            WaitHandle[] waits = [timer, _animationStop];
            double deadline = Stopwatch.GetTimestamp();
            while (!_animationStop.WaitOne(0))
            {
                deadline = Math.Max(deadline + Stopwatch.Frequency / (double)Math.Clamp(rate, 1, 480), Stopwatch.GetTimestamp());
                long due = -Math.Max(1, (long)((deadline - Stopwatch.GetTimestamp()) * 10_000_000.0 / Stopwatch.Frequency));
                if (!SetWaitableTimerEx(timer.SafeWaitHandle, in due, 0, 0, 0, 0, 0) || WaitHandle.WaitAny(waits) == 1) return;
                if (Interlocked.Exchange(ref _animationPending, 1) == 0) PostMessage(hwnd, 0x8001, 0, 0);
            }
        }) { IsBackground = true, Name = "Pattern fixture" };
        worker.Start();
    }
    [LibraryImport("user32.dll")] private static partial nint CreateMenu();
    [LibraryImport("user32.dll")] private static partial nint CreatePopupMenu();
    [LibraryImport("user32.dll", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AppendMenu(nint menu, uint flags, nint item, string text);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetMenu(nint window, nint menu);
    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowEx(uint exStyle, string className, string title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowClass
    {
        public uint Style;
        public nint Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background, MenuName, ClassName;
    }

    [LibraryImport("user32.dll", EntryPoint = "RegisterClassW")]
    private static partial ushort RegisterClass(in WindowClass windowClass);
    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandle(string? name);
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetProcAddress(nint module, string name);

    private static string? _winUiContentClass;
    private static string WinUiContentClass()
    {
        const string name = "Windows.UI.Composition.DesktopWindowContentBridge";
        if (_winUiContentClass is null)
        {
            RegisterClass(new WindowClass
            {
                Procedure = GetProcAddress(GetModuleHandle("user32.dll"), "DefWindowProcW"),
                Instance = GetModuleHandle(null),
                ClassName = Marshal.StringToHGlobalUni(name), // Kept for the class's life, the process's.
            });
            _winUiContentClass = name;
        }
        return _winUiContentClass;
    }

    /// <summary>Reports every mouse message the window gets, with its point and keys.</summary>
    public void RecordMessages()
    {
        _recordMessages = true;
        Report("recordmessages");
    }

    /// <summary>
    /// Behaves as a browser page does with the mouse: asks to hear when the pointer leaves, shows a text cursor,
    /// and holds the mouse while a button is down. Reports each of those messages too.
    /// </summary>
    public void BehaveLikeBrowser()
    {
        _browserLike = true;
        _recordMessages = true;
        Report("browserlike");
    }

    /// <summary>Hides the pointer over the window, as a video in full screen does while the pointer rests.</summary>
    public void HidePointer()
    {
        _noPointer = true;
        Report("nopointer");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrackMouse
    {
        public int Size;
        public uint Flags;
        public nint Window;
        public uint HoverTime;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TrackMouseEvent(ref TrackMouse track);
    [LibraryImport("user32.dll", EntryPoint = "LoadCursorW")]
    private static partial nint LoadCursor(nint instance, nint name);
    [LibraryImport("user32.dll")]
    private static partial nint SetCursor(nint cursor);
    [LibraryImport("user32.dll")]
    private static partial nint SetCapture(nint window);
    private bool _browserLike;
    private bool _noPointer;

    // A borderless window has no title bar to ask about, so the top strip claims to be one.
    public void UseCaptionHit(int hit)
    {
        _hasTitleBar = true;
        _captionHit = hit;
        Report("captionhit");
    }

    public void UseTitleBar()
    {
        _hasTitleBar = true;
        Report("titlebar");
    }

    // As a browser's top row: tabs that answer "content", with its own minimize, maximize and close buttons at the right.
    public void UseTabRow()
    {
        _hasTitleBar = true;
        _captionHit = HTCLIENT;
        _tabRow = true;
        Report("tabrow");
    }

    public void CreateUnattributedLayeredWindow()
    {
        // Native STATIC avoids WinForms automatically calling SetLayeredWindowAttributes on style changes.
        nint layered = CreateWindowEx(0x80000, "STATIC", "Unattributed layered test", 0,
            700, 200, 100, 100, 0, 0, 0, 0);
        Report("layered " + layered.ToInt64());
    }

    /// <summary>
    /// A plain native window, for tests where WinForms itself gets in the way: on Windows 10 it puts a form
    /// back where its code placed it when the form is restored from minimized.
    /// </summary>
    public void CreatePlainWindow(string bounds)
    {
        string[] parts = bounds.Split(' ');
        int[] b = [.. parts.Take(4).Select(int.Parse)];
        const uint popup = 0x80000000, visible = 0x10000000, overlapped = 0x00CF0000; // WS_OVERLAPPEDWINDOW
        // "framed": a standard title bar and borders that Windows draws, as most apps have; Windows Forms puts its own
        // shape back on a form with a frame, which a few tests mustn't depend on.
        uint style = parts.Length > 4 && parts[4] == "framed" ? overlapped | visible : popup | visible;
        bool menu = parts.Contains("menu");
        // A static control is transparent to the pointer, menu bar and all; the dialog class leaves hit tests to
        // Windows, as an ordinary app window does.
        nint plain = CreateWindowEx(0, menu ? "#32770" : "STATIC", "Plain test window", style, b[0], b[1], b[2], b[3], 0, 0, 0, 0);
        // A child of the class WinUI puts its content in (Task Manager has them), drawing nothing of its own.
        if (parts.Contains("winui"))
            CreateWindowEx(0, WinUiContentClass(), "", 0x50000000 /* WS_CHILD | WS_VISIBLE */, 0, 0, b[2], b[3], plain, 0,
                GetModuleHandle(null), 0);
        if (menu)
        {
            // A standard menu bar, as older desktop apps have: "File" and "Edit", each with one item.
            nint bar = CreateMenu();
            foreach (var (name, item) in new[] { ("&File", "&New"), ("&Edit", "&Copy") })
            {
                nint list = CreatePopupMenu();
                AppendMenu(list, 0, 100, item);
                AppendMenu(bar, 0x10 /* MF_POPUP */, list, name);
            }
            SetMenu(plain, bar);
        }
        Report("plain " + plain.ToInt64());
    }

    private const int WM_NCHITTEST = 0x0084;
    private const int HTCLIENT = 1;
    private const int HTCAPTION = 2;
    private const int CaptionButtonWidth = 46;
    private const int TitleBarHeight = 34;

    private Color[] _colors = [];
    private bool _recordMessages;
    private bool _hasTitleBar;
    private int _captionHit = HTCAPTION;
    private bool _tabRow;

    public TargetForm(Rectangle bounds, string title, string colors)
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        Text = title;
        DoubleBuffered = true;
        SetColors(colors);
    }

    protected override bool ShowWithoutActivation => true;

    /// <summary>What the next close asked by the person does instead: "ask" (a modal "Save changes?", reported as
    /// "asked &lt;handle&gt;"), "slow &lt;ms&gt;" (closes that much later), "hide" (goes to the tray, as some apps do) or
    /// "hideask" (goes to the tray and asks whether to keep running).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string OnClose { get; set; } = "";

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        string how = OnClose;
        if (how.Length != 0 && e.CloseReason == CloseReason.UserClosing)
        {
            OnClose = "";
            e.Cancel = true;
            if (how is "hide" or "hideask")
            {
                Hide();
                Report("hidden");
                if (how == "hideask")
                {
                    // As a tray app asks whether to keep running: placed by its (parked) window, which it has hidden.
                    var question = new Form
                    {
                        FormBorderStyle = FormBorderStyle.FixedDialog, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
                        Bounds = new Rectangle(Left + 60, Top + 60, 300, 160), Text = "Keep running in the background?",
                        MinimizeBox = false, MaximizeBox = false,
                    };
                    question.Show(this);
                    Report("asked " + question.Handle.ToInt64());
                }
            }
            else if (how.StartsWith("slow ", StringComparison.Ordinal))
            {
                var later = new System.Windows.Forms.Timer { Interval = int.Parse(how[5..]) };
                later.Tick += (_, _) => { later.Dispose(); Close(); };
                later.Start();
            }
            else if (how == "ask")
                BeginInvoke(() =>
                {
                    using var question = new Form
                    {
                        FormBorderStyle = FormBorderStyle.FixedDialog, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent,
                        Size = new Size(300, 160), Text = "Save changes?", MinimizeBox = false, MaximizeBox = false,
                    };
                    question.Shown += (_, _) => Report("asked " + question.Handle.ToInt64());
                    question.ShowDialog(this);
                });
        }
        base.OnFormClosing(e);
    }

    /// <summary>How long each move or resize takes to handle, like an app that's slow to lay itself out.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int SlowMilliseconds { get; set; }

    // As a WPF window does: it drops the style that makes a window see-through, so it can't be hidden.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool RefusesLayered { get; set; }

    [StructLayout(LayoutKind.Sequential)]
    private struct StyleChange { public uint Old, New; }

    protected override void WndProc(ref Message m)
    {
        if (RefusesLayered && m.Msg == 0x7C && m.WParam.ToInt64() == -20) // WM_STYLECHANGING, GWL_EXSTYLE
        {
            var change = Marshal.PtrToStructure<StyleChange>(m.LParam);
            change.New &= ~0x80000u;
            Marshal.StructureToPtr(change, m.LParam, false);
        }
        if (_recordMessages && m.Msg is >= 0x200 and <= 0x20e)
            Report($"mouse {m.Msg:X} {(short)m.LParam.ToInt64()} {(short)(m.LParam.ToInt64() >> 16)} {m.WParam.ToInt64()}");
        if (_browserLike)
        {
            if (m.Msg is 0x2A3 or 0x215 or 0x06 or 0x07 or 0x08 or 0x1C)
                Report($"event {m.Msg:X} {m.WParam.ToInt64()}");
            if (m.Msg == 0x200)
            {
                var track = new TrackMouse { Size = Marshal.SizeOf<TrackMouse>(), Flags = 0x2, Window = Handle };
                TrackMouseEvent(ref track);
                SetCursor(LoadCursor(0, 32513)); // IDC_IBEAM
            }
            if (m.Msg == 0x201) SetCapture(Handle);
            if (m.Msg == 0x20) // WM_SETCURSOR
            {
                SetCursor(LoadCursor(0, 32513));
                m.Result = 1;
                return;
            }
        }
        if (_noPointer && m.Msg == 0x20) // WM_SETCURSOR
        {
            SetCursor(0);
            m.Result = 1;
            return;
        }
        if (m.Msg == 0x0047 && SlowMilliseconds > 0) // WM_WINDOWPOSCHANGED
            Thread.Sleep(SlowMilliseconds);
        if (m.Msg == 0x8001)
        {
            Interlocked.Exchange(ref _animationPending, 0);
            _phase++;
            Invalidate();
            return;
        }
        base.WndProc(ref m);
        if (m.Msg == WM_NCHITTEST && _hasTitleBar)
        {
            int y = (short)(m.LParam.ToInt64() >> 16);
            int x = (short)(m.LParam.ToInt64() & 0xFFFF);
            if (y - Top < TitleBarHeight)
                m.Result = _tabRow && Right - x <= 3 * CaptionButtonWidth
                    ? (Right - x - 1) / CaptionButtonWidth switch { 0 => 20, 1 => 9, _ => 8 }
                    : _captionHit;
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Report($"click {e.X} {e.Y}");
        if (_dragText is { } text && e.Button == MouseButtons.Left)
        {
            // Windows' own drag and drop, as File Explorer or a browser starts it: it follows the real pointer.
            DragDropEffects done = DoDragDrop(text, DragDropEffects.Copy);
            Report("dragged " + done);
        }
    }

    private string? _dragText;

    /// <summary>A press on the window starts a real drag of this text.</summary>
    public void StartDragsWith(string text)
    {
        _dragText = text;
        Report("dragsource");
    }

    /// <summary>Takes text dropped on it and reports it with the spot it landed on, in its own coordinates.</summary>
    public void TakeDrops(bool activate = false)
    {
        AllowDrop = true;
        DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.UnicodeText) == true ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (_, e) =>
        {
            Point at = PointToClient(new Point(e.X, e.Y));
            Report($"drop {e.Data?.GetData(DataFormats.UnicodeText)} {at.X} {at.Y}");
            if (activate)
            {
                Activate(); // As a browser does: it comes forward for a drop.
                Report("activated " + (ContainsFocus ? "yes" : "no"));
            }
        };
        Report("droptarget");
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        Report($"key {e.KeyChar}");
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Report($"wheel {e.Delta}");
    }

    internal sealed class RecordingButton : Button
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg is 0x201 or 0x202)
                Report($"child {m.Msg:X} {(short)m.LParam.ToInt64()} {(short)(m.LParam.ToInt64() >> 16)}");
            base.WndProc(ref m);
        }
    }

    private static void Report(string line)
    {
        Console.Out.WriteLine(line);
        Console.Out.Flush();
    }

    /// <summary>One colour fills the window; two split it into a left and a right half.</summary>
    public void SetColors(string colors)
    {
        _colors = colors.Split(',').Select(c => ColorTranslator.FromHtml("#" + c)).ToArray();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int width = ClientSize.Width / _colors.Length;
        for (int i = 0; i < _colors.Length; i++)
        {
            using var brush = new SolidBrush(_colors[i]);
            int span = i == _colors.Length - 1 ? ClientSize.Width - i * width : width;
            e.Graphics.FillRectangle(brush, i * width, 0, span, ClientSize.Height);
        }
        if (_animating)
        {
            using var brush = new SolidBrush(Color.FromArgb(_phase % 256, (_phase * 17) % 256, (_phase * 37) % 256));
            e.Graphics.FillRectangle(brush, 0, 0, ClientSize.Width, ClientSize.Height);
            for (int x = 0; x < ClientSize.Width; x += 32) e.Graphics.DrawLine(Pens.White, x + _phase % 32, 0, x, ClientSize.Height);
        }
        if (Words.Length > 0)
        {
            e.Graphics.FillRectangle(Brushes.White, 0, 0, ClientSize.Width, 90);
            using var font = new Font("Segoe UI", 26f, FontStyle.Regular, GraphicsUnit.Pixel);
            TextRenderer.DrawText(e.Graphics, Words, font, new Point(16, 26), Color.Black);
        }
    }
}
