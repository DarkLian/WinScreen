using WinScreen.Glass;
using WinScreen.Native;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

public sealed class ContentShaderTests
{
    // A mistake in a shader only shows when Glass starts on a PC with a graphics card; compiling needs none.
    [Theory]
    [InlineData(nameof(ContentShaders.Stats))]
    [InlineData(nameof(ContentShaders.Composite))]
    [InlineData(nameof(ContentShaders.Backdrop))]
    [InlineData(nameof(ContentShaders.Page))]
    [InlineData(nameof(ContentShaders.Edges))]
    public void Every_shader_compiles(string name)
    {
        string source = (string)typeof(ContentShaders).GetField(name)!.GetValue(null)!;
        Assert.False(Vortice.D3DCompiler.Compiler.Compile(source, name, name, "cs_5_0").IsEmpty);
    }
}

public sealed class KeptAreaTests
{
    private static readonly Size Window = new(1000, 700);

    // A cropped window: the page is judged from the tiles wholly inside the part kept; a part narrower than a tile from
    // those it touches.
    [Fact]
    public void The_page_of_a_cropped_window_is_judged_from_the_tiles_of_its_part()
    {
        Assert.Equal((0, 0, 60, 40), EffectPasses.UsedTiles(null, 60, 40));
        Assert.Equal((2, 1, 13, 10), EffectPasses.UsedTiles(new Rectangle(20, 16, 200, 150), 60, 40));
        Assert.Equal((1, 1, 2, 2), EffectPasses.UsedTiles(new Rectangle(20, 20, 8, 8), 60, 40));
        Assert.Equal((0, 0, 1, 2), EffectPasses.UsedTiles(new Rectangle(-8, -8, 30, 40), 60, 40));
        Assert.Equal((0, 0, 60, 40), EffectPasses.UsedTiles(new Rectangle(2000, 0, 100, 100), 60, 40));
    }

    [Fact]
    public void What_a_crop_cut_away_is_cleared_and_an_uncropped_window_clears_nothing()
    {
        var size = new Size(400, 300);
        Assert.Empty(ContentOverlay.OutsideOf(new Rectangle(0, 0, 400, 300), size));
        Assert.Empty(ContentOverlay.OutsideOf(new Rectangle(-8, -8, 416, 316), size));
        Rectangle[] bands = ContentOverlay.OutsideOf(new Rectangle(20, 20, 200, 150), size);
        Assert.Equal(400 * 300 - 200 * 150, bands.Sum(band => band.Width * band.Height));
        Assert.All(bands, band => Assert.False(band.IntersectsWith(new Rectangle(20, 20, 200, 150))));
        Assert.Equal([new Rectangle(0, 0, 400, 300)], ContentOverlay.OutsideOf(new Rectangle(500, 0, 10, 10), size));
    }

    [Fact]
    public void An_area_marked_comes_back_where_it_was()
    {
        foreach (Rectangle part in new[] { new Rectangle(0, 40, 1000, 600), new Rectangle(620, 500, 300, 150), new Rectangle(30, 20, 200, 100) })
            Assert.Equal(part, KeptArea.Of(part, Window, 1).In(Window, 1));
    }

    // A player's picture sits between a top bar and a bottom bar that keep their height: each edge goes with the side
    // it was nearer, so the area stays on the picture as the window grows.
    [Fact]
    public void Each_edge_keeps_its_distance_from_the_nearer_side_when_the_window_is_resized()
    {
        KeptArea picture = KeptArea.Of(Rectangle.FromLTRB(0, 40, 1000, 640), Window, 1);
        Assert.Equal(Rectangle.FromLTRB(0, 40, 1600, 1040), picture.In(new Size(1600, 1100), 1));

        KeptArea corner = KeptArea.Of(Rectangle.FromLTRB(700, 450, 980, 680), Window, 1);
        Assert.True(corner.LeftFromRight);
        Assert.True(corner.TopFromBottom);
        Assert.Equal(Rectangle.FromLTRB(1300, 850, 1580, 1080), corner.In(new Size(1600, 1100), 1));
    }

    [Fact]
    public void Areas_are_kept_at_100_percent_scaling_and_drawn_at_the_window_s_own()
    {
        KeptArea area = KeptArea.Of(new Rectangle(30, 60, 300, 150), new Size(1500, 1050), 1.5f);
        Assert.Equal(20, area.Left);
        Assert.Equal(40, area.Top);
        Assert.Equal(new Rectangle(20, 40, 200, 100), area.In(Window, 1));
    }

    [Fact]
    public void An_area_the_window_is_too_small_for_is_left_out()
    {
        KeptArea area = KeptArea.Of(Rectangle.FromLTRB(50, 50, 950, 650), Window, 1);
        Assert.True(area.In(new Size(80, 80), 1).IsEmpty);
    }

    [Fact]
    public void Saved_areas_are_tidied_and_found_by_program()
    {
        KeptAreaPreferences tidy = AppSettings.Parse("""
            {"KeptAreas":{"Apps":[
              {"Program":"VLC.exe","Areas":[{"Top":30},{"Top":30},{"Left":-5}]},
              {"Program":"vlc","Areas":[{"Top":1}]},
              {"Program":" ","Areas":[{"Top":1}]},
              {"Program":"edge","Areas":[]},
              null]}}
            """).KeptAreas;
        AppKeptAreas vlc = Assert.Single(tidy.Apps);
        Assert.Equal("VLC", vlc.Program);
        Assert.Equal(2, vlc.Areas.Count); // The same area twice is one; a negative edge becomes 0.
        Assert.Equal(2, tidy.For("vlc.EXE").Count);
        Assert.Empty(tidy.For("edge"));

        var many = new KeptAreaPreferences().With("code", Enumerable.Range(0, 20).Select(top => new KeptArea { Top = top }));
        Assert.Equal(KeptAreaPreferences.MostPerApp, many.For("code").Count);
        Assert.Empty(many.With("code", []).Apps);
        Assert.Empty(many.Without(["Code.exe"]).Apps);
    }

    // 18 Dec 2026, owner: following controls lagged and worked poorly, so it went. Areas and covered parts saved as
    // following a control (1.7.1 to 1.7.2-beta.4) are read as the rectangles they were marked as.
    [Fact]
    public void An_area_saved_as_following_a_control_stays_where_it_was_marked()
    {
        AppSettings read = AppSettings.Parse("""
            {"KeptAreas":{"Apps":[{"Program":"chrome","Areas":[{"Top":30,"Bottom":200,"ControlType":50026,"ControlClass":"video-stream","ControlId":"player"}]}]},
             "CoveredAreas":{"Apps":[{"Program":"chrome","Areas":[{"Left":10,"Right":20,"ControlType":50033,"ControlClass":"","ControlId":"chat"}]}]}}
            """);
        Assert.Equal(new KeptArea { Top = 30, Bottom = 200 }, Assert.Single(read.KeptAreas.For("chrome")));
        Assert.Equal(new KeptArea { Left = 10, Right = 20 }, Assert.Single(read.CoveredAreas.For("chrome")));
        Assert.DoesNotContain("Control", System.Text.Json.JsonSerializer.Serialize(read.KeptAreas));
    }

    [Fact]
    public void Marking_adds_a_dragged_part_and_a_click_on_a_marked_part_takes_it_away()
    {
        using var overlay = new KeptAreaOverlay(new Rectangle(0, 0, 800, 600), [new Rectangle(10, 10, 100, 100)], 2);
        overlay.Choose(new Rectangle(200, 200, 300, 150), new Point(500, 350));
        Assert.Equal(2, overlay.Areas.Count);
        overlay.Choose(new Rectangle(600, 400, 100, 100), new Point(700, 500)); // One too many: refused.
        Assert.Equal(2, overlay.Areas.Count);
        overlay.Choose(Rectangle.Empty, new Point(50, 50));
        Assert.Equal(new[] { new Rectangle(200, 200, 300, 150) }, overlay.Areas);
    }

    // The owner, 26 Nov: Cover parts showed nothing while dragging; its black fill is the overlay's own colour, so the
    // part being dragged needs its border.
    [Fact]
    public void The_part_being_dragged_shows_its_border_when_covering_in_black()
    {
        using var overlay = new KeptAreaOverlay(new Rectangle(0, 0, 400, 300), [], 4, "Cover", "Drag", Color.Black);
        overlay.CreateControl();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        void Mouse(string name, int x, int y) =>
            typeof(KeptAreaOverlay).GetMethod(name, flags)!.Invoke(overlay, [new MouseEventArgs(MouseButtons.Left, 1, x, y, 0)]);
        Mouse("OnMouseDown", 100, 80);
        Mouse("OnMouseMove", 300, 220);
        using var drawn = new Bitmap(400, 300);
        overlay.DrawToBitmap(drawn, new Rectangle(0, 0, 400, 300));
        Color edge = drawn.GetPixel(100, 150), inside = drawn.GetPixel(200, 150);
        Assert.True(edge.GetBrightness() > 0.8f, $"The dragged part's edge is {edge}");
        Assert.True(inside.GetBrightness() < 0.2f, $"Inside the dragged part is {inside}");
    }
}

public sealed class BackdropTests
{
    private static readonly Size Picture = new(1600, 900), Window = new(800, 600);

    [Theory]
    [InlineData("https://example.com/a.jpg", true)]
    [InlineData(@"\\server\share\a.mp4", true)]
    [InlineData("//server/share/a.mp4", true)]
    [InlineData(@"\\?\UNC\server\share\a.mp4", true)]
    [InlineData(@"C:\Pictures\a.jpg", false)]
    [InlineData(@"\\?\C:\Pictures\a.jpg", false)]
    [InlineData("", false)]
    public void Links_and_shares_count_as_remote(string file, bool remote) =>
        Assert.Equal(remote, BackdropChoice.IsRemoteText(file));

    // An imported settings file could make Glass open a share (Windows signs in to it on its own) or a local address.
    [Fact]
    public void Leaving_out_remote_backgrounds_keeps_the_files_on_this_PC()
    {
        var choice = new BackgroundChoice().WithItems([
            new BackgroundItem { File = @"\\server\share\a.mp4" },
            new BackgroundItem { File = @"C:\Pictures\b.jpg", Brightness = 50 },
            new BackgroundItem { File = "https://example.com/c.jpg" },
        ]);
        var backgrounds = new BackgroundPreferences
        {
            Everywhere = choice,
            Apps = [new AppBackground { Program = "app", Background = new BackgroundChoice { File = "http://10.0.0.5/x.png" } }],
        };
        Assert.Equal(3, backgrounds.RemoteCount);

        BackgroundPreferences kept = backgrounds.WithoutRemote();
        Assert.Equal(0, kept.RemoteCount);
        BackgroundItem left = Assert.Single(kept.Everywhere.Items);
        Assert.Equal(@"C:\Pictures\b.jpg", left.File);
        Assert.Equal(50, left.Brightness);
        Assert.Empty(kept.Apps.Single().Background.Items);
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.20.0.1", true)]
    [InlineData("192.168.1.1", true)]
    [InlineData("169.254.169.254", true)]
    [InlineData("0.1.2.3", true)]
    [InlineData("::1", true)]
    [InlineData("fe80::1", true)]
    [InlineData("fd00::1", true)]
    [InlineData("::ffff:192.168.0.1", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("172.32.0.1", false)]
    [InlineData("2001:4860:4860::8888", false)]
    [InlineData("64:ff9b::a00:1", true)]
    [InlineData("64:ff9b::c0a8:101", true)]
    [InlineData("64:ff9b::808:808", false)]
    [InlineData("2002:c0a8:101::1", true)]
    [InlineData("2002:808:808::1", false)]
    public void A_redirect_may_not_lead_into_this_PC_or_its_network(string address, bool home) =>
        Assert.Equal(home, BackdropLink.IsHome(System.Net.IPAddress.Parse(address)));

    // A name that answered with an address on the internet when it was looked at can answer with one at home a moment
    // later, as the connection is made: it is looked at again then, and refused unless the link started at home.
    [Fact]
    public async Task A_link_whose_name_turns_toward_home_as_it_connects_is_refused()
    {
        var home = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        home.Start();
        try
        {
            var to = new System.Net.DnsEndPoint("pictures.example", ((System.Net.IPEndPoint)home.LocalEndpoint).Port);
            static Task<System.Net.IPAddress[]> Rebound(string name, CancellationToken cancel) => Task.FromResult(new[] { System.Net.IPAddress.Loopback });
            await Assert.ThrowsAsync<InvalidDataException>(async () => await BackdropLink.Connect(to, awayFromHome: true, Rebound, CancellationToken.None));
            await using Stream started = await BackdropLink.Connect(to, awayFromHome: false, Rebound, CancellationToken.None);
            Assert.True(started.CanRead);
        }
        finally
        {
            home.Stop();
        }
    }

    [Theory]
    [InlineData(BackdropFit.Fill, -133.33f, 0, 1066.67f, 600)]
    [InlineData(BackdropFit.Fit, 0, 75, 800, 450)]
    [InlineData(BackdropFit.Stretch, 0, 0, 800, 600)]
    [InlineData(BackdropFit.Center, -400, -150, 1600, 900)]
    [InlineData(BackdropFit.Tile, 0, 0, 1600, 900)]
    public void Each_fit_places_the_picture_as_Windows_does_for_the_desktop(BackdropFit fit, float x, float y, float width, float height)
    {
        RectangleF place = BackdropChoice.Place(fit, Picture, Window);
        Assert.Equal(x, place.X, 0.01f);
        Assert.Equal(y, place.Y, 0.01f);
        Assert.Equal(width, place.Width, 0.01f);
        Assert.Equal(height, place.Height, 0.01f);
    }

    [Fact]
    public void Fill_always_covers_the_window_and_fit_always_shows_the_whole_picture()
    {
        foreach (Size window in new Size[] { new(300, 900), new(1920, 200), new(1600, 900) })
        {
            RectangleF fill = BackdropChoice.Place(BackdropFit.Fill, Picture, window);
            Assert.True(fill.Left <= 0.01f && fill.Top <= 0.01f && fill.Right >= window.Width - 0.01f && fill.Bottom >= window.Height - 0.01f);
            RectangleF fit = BackdropChoice.Place(BackdropFit.Fit, Picture, window);
            Assert.True(fit.Left >= -0.01f && fit.Top >= -0.01f && fit.Right <= window.Width + 0.01f && fit.Bottom <= window.Height + 0.01f);
            Assert.Equal(16 / 9f, fit.Width / fit.Height, 0.01f);
        }
    }

    [Fact]
    public void Every_app_has_no_background_until_one_is_chosen()
    {
        BackgroundPreferences none = AppSettings.Parse("{}").Backgrounds;
        Assert.Null(none.For("chrome"));
        Assert.Empty(none.Apps);
    }

    [Fact]
    public void An_app_with_its_own_background_uses_it_and_every_other_app_uses_every_apps()
    {
        BackgroundPreferences chosen = AppSettings.Parse("""
            {"Backgrounds":{"Everywhere":{"File":"C:\\Pictures\\sea.mp4","Fit":3,"Volume":0},
             "Apps":[{"Program":"Code.exe","Background":{"File":"C:\\Pictures\\code.png","Fit":1}},
                     {"Program":"notepad","Background":{"File":""}}]}}
            """).Backgrounds;
        Assert.Equal(new BackdropSet([new BackdropChoice(@"C:\Pictures\sea.mp4", BackdropFit.Tile, 0)]), chosen.For("chrome"));
        // Names are matched as Windows reports a process: no ".exe", any case.
        Assert.Equal(new BackdropSet([new BackdropChoice(@"C:\Pictures\code.png", BackdropFit.Fit, 100)]), chosen.For("code"));
        Assert.Equal("Code", chosen.Apps[0].Program);
        // Listed with no file: none, whatever every app has.
        Assert.Null(chosen.For("Notepad"));
    }

    [Fact]
    public void Settings_from_elsewhere_are_tidied_without_losing_the_rest()
    {
        BackgroundPreferences tidied = AppSettings.Parse("""
            {"Backgrounds":{"Everywhere":{"File":"  C:\\a.jpg ","Fit":42,"Volume":250},
             "Apps":[null,{"Program":" "},{"Program":"code","Background":{"File":"C:\\b.png","Fit":77,"Volume":-5}},
                     {"Program":"CODE.EXE","Background":{"File":"C:\\c.png"}},{"Program":"edge"}]}}
            """).Backgrounds;
        Assert.Equal(new BackdropSet([new BackdropChoice(@"C:\a.jpg", BackdropFit.Fill, 100)]), tidied.Everywhere.Backdrop);
        Assert.Equal(["code", "edge"], tidied.Apps.Select(app => app.Program));
        Assert.Equal(new BackdropSet([new BackdropChoice(@"C:\b.png", BackdropFit.Fill, 0)]), tidied.For("code"));
        Assert.Null(tidied.For("edge"));
    }

    [Fact]
    public void A_new_fit_or_volume_is_the_same_file_and_doesnt_start_a_video_over()
    {
        var playing = new BackdropChoice(@"C:\v\sea.mp4", BackdropFit.Fill, 0);
        Assert.True((playing with { Fit = BackdropFit.Tile, Volume = 60 }).SameFile(playing));
        Assert.True(new BackdropChoice(@"c:\V\SEA.mp4", BackdropFit.Fill).SameFile(playing));
        Assert.False(new BackdropChoice(@"C:\v\lake.mp4", BackdropFit.Fill).SameFile(playing));
        Assert.False(playing.SameFile(null));
    }

    // The owner, 23 Nov: several pictures and videos for one background, taking turns. The first stays where older
    // copies of WinScreen read it, so going back to one still shows that.
    [Fact]
    public void A_set_keeps_its_first_where_older_copies_read_it_and_the_rest_after()
    {
        var choice = new BackgroundChoice().WithItems([
            new BackgroundItem { File = @"C:\v\sea.mp4", Volume = 30, Speed = 150 },
            new BackgroundItem { File = @"C:\p\hill.png", Fit = BackdropFit.Fit, Brightness = 60 },
            new BackgroundItem { File = "https://example.com/clip.mp4" }]) with { Order = BackdropOrder.Shuffle, PictureMinutes = 2 };
        string saved = System.Text.Json.JsonSerializer.Serialize(new AppSettings { Backgrounds = new BackgroundPreferences { Everywhere = choice } });
        using (var json = System.Text.Json.JsonDocument.Parse(saved))
        {
            System.Text.Json.JsonElement everywhere = json.RootElement.GetProperty("Backgrounds").GetProperty("Everywhere");
            Assert.Equal(@"C:\v\sea.mp4", everywhere.GetProperty("File").GetString());
            Assert.Equal(30, everywhere.GetProperty("Volume").GetInt32());
            Assert.Equal(2, everywhere.GetProperty("More").GetArrayLength());
        }
        BackgroundChoice read = AppSettings.Parse(saved).Backgrounds.Everywhere;
        Assert.Equal(choice, read);
        BackdropSet set = read.Backdrop!;
        Assert.Equal(3, set.Items.Count);
        Assert.Equal((BackdropOrder.Shuffle, 2), (set.Order, set.Minutes));
        Assert.Equal(new BackdropChoice(@"C:\p\hill.png", BackdropFit.Fit, 100, 100, 60), set.Items[1]);
        Assert.True(set.HasSound);
        // Taking the first away moves the next up.
        BackgroundChoice fewer = read.WithItems(read.Items.Skip(1));
        Assert.Equal(@"C:\p\hill.png", fewer.File);
        Assert.Single(fewer.More);
        Assert.Null(read.WithItems([]).Backdrop);
        // Out of range from an edited file: the nearest that works.
        BackgroundChoice wild = AppSettings.Parse("""
            {"Backgrounds":{"Everywhere":{"File":"","Speed":9000,"PictureMinutes":0,"Order":7,
             "More":[null,{"File":" "},{"File":"C:\\x.png","Brightness":1,"Speed":1}]}}}
            """).Backgrounds.Everywhere;
        Assert.Equal(@"C:\x.png", wild.File);
        Assert.Equal((BackgroundItem.DimmestBrightness, BackgroundItem.SlowestSpeed), (wild.Brightness, wild.Speed));
        Assert.Equal((1, BackdropOrder.InOrder), (wild.PictureMinutes, wild.Order));
        Assert.Empty(wild.More);
    }

    // The owner, 26 Nov: with ten pictures for one app, set one up and give the other nine the same in one go. Fit, sound,
    // speed and brightness belong to each picture or video; order, switching and minutes to the whole set.
    [Fact]
    public void One_picture_or_videos_look_can_be_given_to_the_whole_set()
    {
        BackgroundChoice set = new BackgroundChoice { Order = BackdropOrder.Shuffle, PictureMinutes = 10 }.WithItems([
            new BackgroundItem { File = @"C:\a\sea.mp4", Fit = BackdropFit.Center, Volume = 40, Speed = 150, Brightness = 60 },
            new BackgroundItem { File = @"C:\a\hills.jpg" }, new BackgroundItem { File = @"C:\a\city.gif", Fit = BackdropFit.Tile }]);
        BackgroundChoice same = set.WithLookOf(0);
        Assert.Equal([@"C:\a\sea.mp4", @"C:\a\hills.jpg", @"C:\a\city.gif"], same.Items.Select(item => item.File));
        Assert.All(same.Items, item => Assert.Equal((BackdropFit.Center, 40, 150, 60), (item.Fit, item.Volume, item.Speed, item.Brightness)));
        Assert.Equal((BackdropOrder.Shuffle, 10), (same.Order, same.PictureMinutes));
        Assert.Same(set, set.WithLookOf(5));
    }

    // The owner, 26 Nov: each picture or video can have its own Glass levels too (a bright picture wanting more of the page
    // over it, say); without them it uses the app's. The first one's are kept beside it, where the rest of it is saved.
    [Fact]
    public void A_picture_or_video_can_have_its_own_glass_levels_and_they_go_to_the_whole_set_with_the_rest()
    {
        var own = new ItemGlass { PagePercent = 70, TextPercent = 90, FadeRangePercent = 40, TextColor = GlassText.Dark, ShadowPercent = 0, ShadowWidth = 5 };
        BackgroundChoice set = new BackgroundChoice().WithItems([new BackgroundItem { File = @"C:\a\sea.mp4", GlassLevels = own },
            new BackgroundItem { File = @"C:\a\hills.jpg" }]);
        Assert.Equal(own, set.GlassLevels);
        Assert.Equal([own, null], set.Items.Select(item => item.GlassLevels));
        Assert.Equal([new GlassLevels(70, 90, 40, GlassText.Dark, 0, 5), (GlassLevels?)null], set.Backdrop!.Items.Select(item => item.Glass));
        Assert.All(set.WithLookOf(0).Items, item => Assert.Equal(own, item.GlassLevels));
        Assert.All(set.WithLookOf(1).Items, item => Assert.Null(item.GlassLevels));
        Assert.NotEqual(set, set.WithItems([set.Items[0] with { GlassLevels = own with { PagePercent = 10 } }, set.Items[1]]));

        BackgroundChoice read = AppSettings.Parse("""
            {"Backgrounds":{"Everywhere":{"File":"C:\\a.jpg","GlassLevels":{"PagePercent":150,"TextPercent":-5},
              "More":[{"File":"C:\\b.jpg","GlassLevels":{"FadeRangePercent":0}},{"File":"C:\\c.jpg"}]}}}
            """).Backgrounds.Everywhere;
        Assert.Equal((100, 0), (read.Items[0].GlassLevels!.PagePercent, read.Items[0].GlassLevels!.TextPercent));
        Assert.Equal(1, read.Items[1].GlassLevels!.FadeRangePercent);
        Assert.Null(read.Items[2].GlassLevels);
    }

    [Fact]
    public void A_set_takes_turns_in_order_or_shuffled_with_none_twice_running()
    {
        var inOrder = new BackdropSequence(3, BackdropOrder.InOrder, new Random(1));
        Assert.Equal([0, 1, 2, 0, 1], Enumerable.Range(0, 5).Select(_ => inOrder.Next()));
        var shuffled = new BackdropSequence(4, BackdropOrder.Shuffle, new Random(7));
        int[] turns = [.. Enumerable.Range(0, 40).Select(_ => shuffled.Next())];
        for (int round = 0; round < 10; round++)
            Assert.Equal([0, 1, 2, 3], turns.Skip(round * 4).Take(4).Order());
        Assert.All(turns.Zip(turns.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));
        inOrder.Ask(0);
        Assert.Equal([0, 1, 2], new[] { inOrder.Next(), inOrder.Next(), inOrder.Next() }); // On from the one asked for.
        var one = new BackdropSequence(1, BackdropOrder.Shuffle, new Random(1));
        Assert.Equal([0, 0], new[] { one.Next(), one.Next() });
    }

    // Changing a fit, sound or speed carries on with what shows; a different set starts again. The owner, 27 Nov: so do
    // the order, the switch and the minutes, or the music playing starts over at each change.
    [Fact]
    public void Only_a_different_set_starts_over()
    {
        var set = new BackdropSet([new(@"C:\a.mp4", BackdropFit.Fill), new(@"C:\b.png", BackdropFit.Fill)]);
        Assert.True(set.SameItems(set with { Items = [new(@"c:\A.mp4", BackdropFit.Tile, 40, 200), new(@"C:\b.png", BackdropFit.Fit)] }));
        Assert.True(set.SameItems(set with { Order = BackdropOrder.Shuffle }));
        Assert.True(set.SameItems(set with { Switch = BackdropSwitch.Timed, Minutes = 2 }));
        var inOrder = new BackdropSequence(3, BackdropOrder.InOrder, new Random(1));
        inOrder.After(1);
        Assert.Equal([2, 0], new[] { inOrder.Next(), inOrder.Next() }); // A new order goes on from the one showing.
        var shuffled = new BackdropSequence(3, BackdropOrder.Shuffle, new Random(1));
        shuffled.After(2);
        Assert.NotEqual(2, shuffled.Next());
    }

    // The owner, 24 Nov: like a media player, a video stays until it ends and a picture for its minutes; on a timer,
    // both for theirs. Alone, it stays.
    [Fact]
    public void A_set_goes_on_when_a_video_ends_or_on_a_timer()
    {
        var set = new BackdropSet([new(@"C:\a.mp4", BackdropFit.Fill), new(@"C:\b.png", BackdropFit.Fill)]);
        Assert.True(set.PlaysOnce);
        Assert.Equal(new long?[] { null, 300_000 }, set.Items.Select(set.StayMilliseconds));
        BackdropSet timed = set with { Switch = BackdropSwitch.Timed, Minutes = 2 };
        Assert.False(timed.PlaysOnce);
        Assert.Equal(new long?[] { 120_000, 120_000 }, timed.Items.Select(timed.StayMilliseconds));
        BackdropSet alone = set with { Items = [set.Items[0]] };
        Assert.False(alone.PlaysOnce);
        Assert.Null(alone.StayMilliseconds(alone.Items[0]));
        BackgroundChoice saved = AppSettings.Parse(System.Text.Json.JsonSerializer.Serialize(new AppSettings
        {
            Backgrounds = new BackgroundPreferences { Everywhere = new BackgroundChoice { File = @"C:\a.mp4", Switch = BackdropSwitch.Timed } },
        })).Backgrounds.Everywhere;
        Assert.Equal(BackdropSwitch.Timed, saved.Switch);
        Assert.False(set.SameItems(set with { Items = [new(@"C:\b.png", BackdropFit.Fill), new(@"C:\a.mp4", BackdropFit.Fill)] }));
        Assert.Equal(set, new BackdropSet([new(@"C:\a.mp4", BackdropFit.Fill), new(@"C:\b.png", BackdropFit.Fill)]));
    }

    // The owner, 24 Nov: a picture is kept only as large as it can ever show, so no quality is lost; centred and tiled
    // ones show their own pixels and stay whole.
    [Theory]
    [InlineData(BackdropFit.Fill, 2560, 1440)]
    [InlineData(BackdropFit.Fit, 2560, 1440)]
    [InlineData(BackdropFit.Stretch, 2560, 1440)]
    [InlineData(BackdropFit.Center, 7680, 4320)]
    [InlineData(BackdropFit.Tile, 7680, 4320)]
    public void A_picture_is_kept_as_large_as_it_can_show(BackdropFit fit, int width, int height)
    {
        var room = new Size(2560, 1440);
        Assert.Equal(new Size(width, height), PictureBackdrop.Kept(new Size(7680, 4320), fit, room));
        Assert.Equal(new Size(800, 600), PictureBackdrop.Kept(new Size(800, 600), fit, room)); // Never enlarged.
        // Whatever the window, what is kept is never enlarged where the whole picture wouldn't be.
        foreach (Size picture in new[] { new Size(7680, 4320), new Size(6000, 900), new Size(900, 6000) })
            foreach (Size window in new[] { room, new Size(400, 1440), new Size(2560, 300), new Size(1000, 1000) })
            {
                Size kept = PictureBackdrop.Kept(picture, fit, room);
                RectangleF shown = BackdropChoice.Place(fit, kept, window), whole = BackdropChoice.Place(fit, picture, window);
                if (fit is BackdropFit.Center or BackdropFit.Tile) { Assert.Equal(whole, shown); continue; }
                Assert.True(shown.Width / kept.Width <= Math.Max(1.001f, whole.Width / picture.Width + 0.001f), $"{fit} {picture} in {window}: kept {kept}");
                Assert.True(shown.Height / kept.Height <= Math.Max(1.001f, whole.Height / picture.Height + 0.001f), $"{fit} {picture} in {window}: kept {kept}");
            }
    }

    // A link is a video unless its path ends as a picture's; a file that was moved or deleted is known by its name.
    [Fact]
    public void Links_and_missing_files_are_known_by_their_names()
    {
        Assert.True(new BackdropChoice("https://example.com/sea.mp4", BackdropFit.Fill).IsVideo);
        Assert.True(new BackdropChoice("https://example.com/live/stream", BackdropFit.Fill).IsVideo);
        Assert.False(new BackdropChoice("https://example.com/hill.JPG?size=big", BackdropFit.Fill).IsVideo);
        Assert.True(new BackdropChoice("https://example.com/hill.png", BackdropFit.Fill).IsLink);
        Assert.False(BackdropChoice.IsLinkText(@"C:\pictures\hill.png"));
        Assert.False(BackdropChoice.IsLinkText("file:///C:/hill.png"));
        Assert.True(new BackdropChoice(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png"), BackdropFit.Fill).IsMissing);
        Assert.False(new BackdropChoice("https://example.com/gone.png", BackdropFit.Fill).IsMissing);
    }

    // Under Glass the drawing thread draws the only picture of the window, and a picture on a share that has gone held it
    // for the seconds Windows takes to say so, at every try. Opening one now never waits on the file: a pipe that never
    // answers stands in for the share.
    [Fact]
    public async Task Opening_a_picture_never_waits_on_its_file()
    {
        string name = "winscreen-backdrop-" + Guid.NewGuid().ToString("N") + ".png";
        using var share = new System.IO.Pipes.NamedPipeServerStream(name, System.IO.Pipes.PipeDirection.Out, 1,
            System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
        _ = share.WaitForConnectionAsync();
        var opening = Task.Run(() => Backdrop.Open(new BackdropChoice(@"\\.\pipe\" + name, BackdropFit.Fill)));
        try
        {
            Assert.True(await Task.WhenAny(opening, Task.Delay(2000)) == opening, "Opening waited on the file.");
            Assert.IsType<OpeningPicture>(await opening);
        }
        finally
        {
            share.Dispose(); // Lets a read that is waiting fail.
            if (await Task.WhenAny(opening, Task.Delay(5000)) == opening) (await opening).Dispose();
        }
    }

    [Fact]
    public void A_picture_that_is_gone_fails_as_missing_when_it_would_show()
    {
        using Backdrop gone = Backdrop.Open(new BackdropChoice(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png"), BackdropFit.Fill));
        var opening = Assert.IsType<OpeningPicture>(gone);
        var failure = Assert.ThrowsAny<AggregateException>(() => opening.Opening.Wait(5000));
        Assert.IsType<FileNotFoundException>(failure.GetBaseException());
    }
}

public sealed class EffectFrameTests
{
    // A frame taken just after the window grew says it holds more than its surface, which still has the pool's old
    // size. Copying the whole content size read past the surface's edge.
    [Fact]
    public void A_frame_is_copied_only_as_far_as_its_surface_reaches()
    {
        Assert.Equal((640, 480), ContentOverlay.Copyable(new Size(800, 600), new Size(640, 480)));
        Assert.Equal((800, 480), ContentOverlay.Copyable(new Size(800, 600), new Size(1024, 480)));
        Assert.Equal((800, 600), ContentOverlay.Copyable(new Size(800, 600), new Size(800, 600)));
    }
}

public sealed class GlassLevelsTests
{
    [Fact]
    public void Text_stays_as_it_is_with_its_shadow_until_chosen_and_each_app_keeps_its_own()
    {
        EffectPreferences effects = AppSettings.Parse("{}").Effects;
        Assert.Equal((GlassText.AsItIs, 100, 2), (effects.TextColor, effects.ShadowPercent, effects.ShadowWidth));
        Assert.Equal((GlassText.AsItIs, 1f, 2), (effects.Levels.TextColor, effects.Levels.Shadow, effects.Levels.ShadowWidth));
        EffectPreferences chosen = AppSettings.Parse(
            @"{""SchemaVersion"":6,""Effects"":{""TextColor"":9,""Apps"":[{""Program"":""Chrome"",""TextColor"":1,""ShadowPercent"":40,""ShadowWidth"":6},{""Program"":""Notes""}]}}").Effects;
        Assert.Equal(GlassText.AsItIs, chosen.TextColor);
        ContentLevels chrome = chosen.LevelsFor("chrome"), notes = chosen.LevelsFor("notes");
        Assert.Equal((GlassText.Light, 0.4f, 6), (chrome.TextColor, chrome.Shadow, chrome.ShadowWidth));
        Assert.Equal((GlassText.AsItIs, 1f, 2), (notes.TextColor, notes.Shadow, notes.ShadowWidth));
        // An app's own levels start from every app's, text color and shadow included.
        AppGlassLevels fresh = (chosen with { TextColor = GlassText.Dark, ShadowPercent = 0, ShadowWidth = 8 }).LevelsOf("paint");
        Assert.Equal((GlassText.Dark, 0, 8), (fresh.TextColor, fresh.ShadowPercent, fresh.ShadowWidth));
        // 0 px keeps the shadow under the text's own pixels, with nothing around them.
        Assert.Equal(0, AppSettings.Parse("""{"Effects":{"ShadowWidth":0}}""").Effects.ShadowWidth);
        Assert.Equal(0, AppSettings.Parse("""{"Effects":{"ShadowWidth":-2}}""").Effects.ShadowWidth);
        Assert.Equal(8, AppSettings.Parse("""{"Effects":{"ShadowWidth":20}}""").Effects.ShadowWidth);
        string saved = System.Text.Json.JsonSerializer.Serialize(new AppSettings { Effects = chosen with { TextColor = GlassText.Dark } });
        Assert.Equal(GlassText.Dark, AppSettings.Parse(saved).Effects.TextColor);
    }

    [Fact]
    public void Settings_that_never_chose_get_layered_glass_and_a_choice_stays()
    {
        EffectPreferences effects = AppSettings.Parse("{}").Effects;
        Assert.True(effects.LayeredGlass); // The default since 15 Nov 2026, at the owner's choice.
        Assert.False(AppSettings.Parse("""{"Effects":{"LayeredGlass":false}}""").Effects.LayeredGlass);
        Assert.Equal(15, effects.BackgroundPercent);
        EffectPreferences wild = AppSettings.Parse("""{"Effects":{"BackgroundPercent":400,"TextPercent":-3}}""").Effects;
        Assert.Equal(100, wild.BackgroundPercent);
        Assert.Equal(0, wild.TextPercent);
        // The full range is the band Glass always had, so nobody's Glass changes on update.
        Assert.Equal(100, effects.FadeRangePercent);
        Assert.Equal(1f, effects.Levels.FadeRange);
        Assert.Equal(1, AppSettings.Parse("""{"Effects":{"FadeRangePercent":0}}""").Effects.FadeRangePercent);
        // Up to 650%, where every colour is in the band (the owner, 23 Nov).
        Assert.Equal(500, AppSettings.Parse("""{"Effects":{"FadeRangePercent":500}}""").Effects.FadeRangePercent);
        Assert.Equal(650, AppSettings.Parse("""{"Effects":{"FadeRangePercent":900}}""").Effects.FadeRangePercent);
        // Settings saved before Dark and Glass went pixel by pixel still load.
        Assert.True(AppSettings.Parse("""{"Effects":{"PictureSafeDark":false,"PicturePercent":50}}""").Effects.LayeredGlass);
    }

    [Fact]
    public void An_app_with_its_own_glass_levels_uses_them_and_every_other_app_the_main_ones()
    {
        EffectPreferences effects = AppSettings.Parse("""
            {"Effects":{"BackgroundPercent":20,"Apps":[
              {"Program":"Chrome.exe","BackgroundPercent":60,"TextPercent":-5,"FadeRangePercent":0},
              {"Program":"chrome","BackgroundPercent":10},
              {"Program":" ","BackgroundPercent":10}]}}
            """).Effects;
        AppGlassLevels chrome = Assert.Single(effects.Apps);
        Assert.Equal("Chrome", chrome.Program);
        Assert.Equal((60, 0, 1), (chrome.BackgroundPercent, chrome.TextPercent, chrome.FadeRangePercent));
        Assert.Equal(0.6f, effects.LevelsFor("chrome").Background);
        Assert.Equal(0.2f, effects.LevelsFor("notepad").Background);
        // A new app starts from the main levels.
        Assert.Equal(20, effects.LevelsOf("notepad").BackgroundPercent);

        EffectPreferences changed = effects.With("CHROME", chrome with { BackgroundPercent = 30 });
        Assert.Equal(30, Assert.Single(changed.Apps).BackgroundPercent);
        Assert.Empty(changed.With("chrome.exe", null).Apps);
        Assert.Equal(60, Assert.Single(effects.Apps).BackgroundPercent); // The original stays as it was.
    }

    // The owner, 26 Nov: Dark mode "flips everything". It keeps working pixel by pixel, with levels as Glass has: what a
    // white page becomes, what black text becomes, and how much clearly coloured parts keep their colour; each app its own.
    [Fact]
    public void Dark_levels_are_kept_in_range_and_each_app_can_have_its_own()
    {
        EffectPreferences defaults = new EffectPreferences().Validated();
        Assert.Equal((0.1f, 1f, 0f), (defaults.Levels.DarkPage, defaults.Levels.DarkText, defaults.Levels.DarkColors));
        EffectPreferences effects = AppSettings.Parse("""
            {"Effects":{"DarkPagePercent":190,"DarkTextPercent":-10,"DarkColorsPercent":-5,"Apps":[
              {"Program":"chrome","OwnGlass":false,"OwnDark":true,"BackgroundPercent":70,"DarkPagePercent":20,"DarkTextPercent":80,"DarkColorsPercent":60},
              {"Program":"code","BackgroundPercent":40,"DarkPagePercent":30},
              {"Program":"notes","OwnGlass":false}]}}
            """).Effects;
        Assert.Equal((EffectPreferences.MostDarkPage, 0, 0), (effects.DarkPagePercent, effects.DarkTextPercent, effects.DarkColorsPercent));
        Assert.Equal(["chrome", "code"], effects.Apps.Select(app => app.Program)); // One with neither part of its own isn't kept.
        // Each part is the app's own or Every app's: chrome has its own Dark levels and Every app's Glass, code the other way.
        ContentLevels chrome = effects.LevelsFor("chrome"), code = effects.LevelsFor("code");
        Assert.Equal((0.2f, 0.8f, 0.6f, 0.15f), (chrome.DarkPage, chrome.DarkText, chrome.DarkColors, chrome.Background));
        Assert.Equal((0.4f, EffectPreferences.MostDarkPage / 100f), (code.Background, code.DarkPage));
        Assert.Equal(EffectPreferences.MostDarkPage, effects.LevelsOf("notepad").DarkPagePercent); // A new app starts from the main levels.
        // Saving one part from a window's panel makes only that part the app's own and keeps the other as it was.
        EffectPreferences glassSaved = effects.WithPart("chrome", effects.LevelsOf("chrome") with { BackgroundPercent = 55, DarkPagePercent = 0 }, dark: false);
        AppGlassLevels both = Assert.Single(glassSaved.Apps, app => app.Program == "chrome");
        Assert.Equal((true, true, 55, 20), (both.OwnGlass, both.OwnDark, both.BackgroundPercent, both.DarkPagePercent));
        AppGlassLevels darkOnly = Assert.Single(effects.WithPart("notepad", effects.LevelsOf("notepad") with { DarkColorsPercent = 50 }, dark: true).Apps,
            app => app.Program == "notepad");
        Assert.Equal((false, true, 50), (darkOnly.OwnGlass, darkOnly.OwnDark, darkOnly.DarkColorsPercent));
    }

    [Fact]
    public void A_window_set_on_its_own_goes_back_to_its_apps_levels_when_cleared()
    {
        using var effects = new ContentEffects(new WindowController([]));
        effects.SetLevels(_ => new ContentLevels(0.3f, 1));
        const nint window = 0x7FFF0001; // No such window: its program is unknown, and so it gets the main levels.
        Assert.Equal(new ContentLevels(0.3f, 1), effects.LevelsOf(window));
        effects.SetWindowLevels(window, new ContentLevels(0.5f, 0.8f, 0.2f));
        Assert.True(effects.HasOwnLevels(window));
        Assert.Equal(new ContentLevels(0.5f, 0.8f, 0.2f), effects.LevelsOf(window));
        effects.SetWindowLevels(window, null);
        Assert.False(effects.HasOwnLevels(window));
        Assert.Equal(new ContentLevels(0.3f, 1), effects.LevelsOf(window));
    }
}

[Trait("Category", "RealWindows")]
public sealed class ContentEffectTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly Rectangle Spot = new(300, 220, 420, 300);

    private static void Pump(Func<bool> until, int milliseconds = 3000)
    {
        DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < end && !until())
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
    }

    private static Color Middle(Rectangle bounds) =>
        Desktop.ColorOnScreen(new Rectangle(bounds.Left + bounds.Width / 2 - 5, bounds.Top + bounds.Height / 2 - 5, 10, 10));

    [GraphicsCardTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Sent_to_the_bottom_an_effect_goes_down_with_its_window(bool dark)
    {
        using var other = new TargetProcess(new Rectangle(250, 180, 520, 400), "1E64C8");
        using var target = new TargetProcess(Spot, "E8E8E8");
        Rectangle bounds = Desktop.BoundsOf(target.Handle);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            try
            {
                Assert.True(effects.Toggle(target.Handle, dark ? ContentLook.Dark : ContentLook.Glass));
                Pump(() => false);
                windows.SendToBottom(target.Handle);
                Color blue = Color.FromArgb(0x1E, 0x64, 0xC8);
                Pump(() => Desktop.IsNear(Middle(bounds), blue, 12));
                Assert.True(Desktop.IsNear(Middle(bounds), blue, 12), $"{Middle(bounds)} rather than the window in front");
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // The border and the effect each want to be the one just above the window: the effect stays, the border goes above
    // it, and neither keeps moving. A pin another program takes comes back with the effect still on.
    [GraphicsCardTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_pinned_window_under_an_effect_keeps_its_border_and_its_pin(bool dark)
    {
        using var target = new TargetProcess(Spot, "E8E8E8");
        Rectangle bounds = Desktop.BoundsOf(target.Handle);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            using var borders = new PinBorders { OverlayOf = effects.OverlayOf };
            borders.Configure(new() { ColorHex = "#E82020", Thickness = 6, OpacityPercent = 100 });
            try
            {
                Assert.True(windows.TogglePin(target.Handle));
                Assert.True(effects.Toggle(target.Handle, dark ? ContentLook.Dark : ContentLook.Glass));
                Assert.Equal([target.Handle], windows.VisiblePinnedWindows());
                borders.Show(windows.VisiblePinnedWindows());
                Assert.True(WindowInfo.TryGetFrameBounds(target.Handle, out Rectangle frame, out _));
                var edge = new Rectangle(frame.Left + frame.Width / 2 - 20, frame.Bottom - 5, 40, 3);
                bool Border() => Desktop.IsNear(Desktop.ColorOnScreen(edge), Color.FromArgb(0xE8, 0x20, 0x20), 12);
                Pump(Border);
                Assert.True(Border(), $"No border: {Desktop.ColorOnScreen(edge)}.");
                Pump(() => false, 500);
                int before = effects.RestacksOf(target.Handle);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                int wrong = 0;
                Pump(() => { if (!Border()) wrong++; return clock.ElapsedMilliseconds > 2000; });
                Assert.True(effects.RestacksOf(target.Handle) - before <= 1, $"Restacked {effects.RestacksOf(target.Handle) - before} times in two seconds.");
                Assert.Equal(0, wrong);

                User32.SetWindowPos(target.Handle, User32.HWND_NOTOPMOST, 0, 0, 0, 0, User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
                Assert.Equal(0, Desktop.ExStyle(target.Handle) & User32.WS_EX_TOPMOST);
                windows.Refresh(new Point(bounds.Left + 50, bounds.Top + 50), opaqueOnHover: true, pausePinWhenMaximized: false);
                Assert.NotEqual(0, Desktop.ExStyle(target.Handle) & User32.WS_EX_TOPMOST);
                Assert.True(windows.IsDrawnByEffect(target.Handle));
                Assert.True(Desktop.Alpha(target.Handle) < 10, "The window itself shows through the effect.");
                Pump(() => Border() && (Desktop.ExStyle(effects.OverlayOf(target.Handle)) & User32.WS_EX_TOPMOST) != 0);
                Assert.True(Border(), "The border didn't come back with the pin.");
                Assert.NotEqual(0, Desktop.ExStyle(effects.OverlayOf(target.Handle)) & User32.WS_EX_TOPMOST);

                // Unpinned for real, not only in WinScreen's records.
                Assert.Equal(0, windows.UnpinEverywhere());
                Assert.Equal(0, Desktop.ExStyle(target.Handle) & User32.WS_EX_TOPMOST);
                Assert.Empty(windows.VisiblePinnedWindows());
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // A desktop pet dancing at 144 frames a second showed about 60 under Glass: capture sends no more unless asked.
    [GraphicsCardTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_effect_keeps_up_with_a_window_changing_at_its_display_s_rate(bool dark)
    {
        using var target = new TargetProcess(Spot, "E8E8E8");
        int hz = Pip.PipDisplay.RefreshKnown(target.Handle).Result;
        if (hz < 100) { Skipped.Because($"The display refreshes {hz} times a second."); return; }
        if (!Pip.WgcInterop.CaptureGapSupported) { Skipped.Because("Capture can't be asked for more frames on this Windows."); return; }
        target.Animate(hz);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            try
            {
                Assert.True(effects.Toggle(target.Handle, dark ? ContentLook.Dark : ContentLook.Glass));
                Pump(() => false, 1000);
                long before = effects.FramesOf(target.Handle);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Pump(() => false, 2000);
                double rate = (effects.FramesOf(target.Handle) - before) / clock.Elapsed.TotalSeconds;
                output.WriteLine($"{rate:0} frames a second on a {hz} Hz display.");
                Assert.True(rate > hz * 0.75, $"{rate:0} frames a second on a {hz} Hz display.");
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    [GraphicsCardFact]
    public void Pausing_pins_of_maximized_windows_works_under_an_effect()
    {
        using var target = new TargetProcess(Spot, "E8E8E8");
        target.UseFrame();
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            bool Topmost(nint window) => (Desktop.ExStyle(window) & User32.WS_EX_TOPMOST) != 0;
            void Refresh() { windows.Refresh(Point.Empty, false, pausePinWhenMaximized: true); Pump(() => false, 300); }
            try
            {
                windows.TogglePin(target.Handle);
                Assert.True(effects.Toggle(target.Handle, ContentLook.Dark));
                User32.ShowWindow(target.Handle, 3);
                Refresh();
                Assert.False(Topmost(target.Handle));
                Assert.False(Topmost(effects.OverlayOf(target.Handle)));
                User32.ShowWindow(target.Handle, User32.SW_RESTORE);
                Desktop.Activate(target.Handle);
                // As WinScreen does four times a second: Windows can refuse the first try.
                Pump(() => { Refresh(); return Topmost(target.Handle) && Topmost(effects.OverlayOf(target.Handle)); });
                Assert.True(Topmost(target.Handle), $"Not pinned again; in front: {WindowInfo.Title(User32.GetForegroundWindow())}.");
                Assert.True(Topmost(effects.OverlayOf(target.Handle)));
                int before = effects.RestacksOf(target.Handle);
                Pump(() => false, 1000);
                Assert.True(effects.RestacksOf(target.Handle) - before <= 2, $"Restacked {effects.RestacksOf(target.Handle) - before} times in a second.");
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    [GraphicsCardFact]
    public void Turning_off_click_through_everywhere_reaches_a_window_under_an_effect()
    {
        using var target = new TargetProcess(Spot, "E8E8E8");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            try
            {
                Assert.True(windows.ToggleClickThrough(target.Handle));
                Assert.True(effects.Toggle(target.Handle, ContentLook.Dark));
                Assert.NotEqual(0, Desktop.ExStyle(target.Handle) & User32.WS_EX_TRANSPARENT);
                Assert.Equal(0, windows.TurnOffClickThroughEverywhere());
                Assert.Equal(0, Desktop.ExStyle(target.Handle) & User32.WS_EX_TRANSPARENT);
                Assert.False(windows.IsClickThrough(target.Handle));
                Assert.Equal(255, windows.OpacityOf(target.Handle));
                Assert.True(Desktop.Alpha(target.Handle) < 10, "The window itself shows through the effect.");
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // Borderless and Fill display with Dark or Glass, in either order, and either one first off.
    [GraphicsCardTheory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void A_borderless_or_filled_window_takes_an_effect_in_either_order(bool dark, bool fill, bool effectFirst)
    {
        using var target = new TargetProcess(Spot, "FFFFFF");
        target.UseFrame();
        long style = User32.GetWindowLongPtr(target.Handle, User32.GWL_STYLE);
        Rectangle before = Desktop.BoundsOf(target.Handle);
        using var behind = new TargetProcess(Screen.PrimaryScreen!.WorkingArea, "1E64C8");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Desktop.GainForegroundRights();
            Desktop.Activate(target.Handle);
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            ContentLook look = dark ? ContentLook.Dark : ContentLook.Glass;
            Color Shown() => Middle(Desktop.BoundsOf(target.Handle));
            bool Drawn() => dark ? Desktop.IsNear(Shown(), Desktop.DarkPage) : Shown() is { R: > 45 and < 200 } shown && shown.B > shown.R + 20; // White page over blue, not the blue alone.
            bool Covered() => WindowInfo.TryGetFrameBounds(target.Handle, out Rectangle frame, out _) &&
                Desktop.BoundsOf(effects.OverlayOf(target.Handle)) == frame;
            void Check(string when)
            {
                Pump(() =>
                {
                    windows.Refresh(Point.Empty, false, false); // As WinScreen does four times a second.
                    Pump(() => false, 200);
                    return Drawn() && Covered();
                });
                Assert.True(Drawn(), $"{when}: {Shown()}.");
                Assert.True(Covered(), $"{when}: the effect is at {Desktop.BoundsOf(effects.OverlayOf(target.Handle))}, the window at {Desktop.BoundsOf(target.Handle)}.");
            }
            try
            {
                if (effectFirst) { Assert.True(effects.Toggle(target.Handle, look)); Check("The effect alone"); }
                Assert.True(windows.ToggleBorderless(target.Handle, fill));
                if (!effectFirst) Assert.True(effects.Toggle(target.Handle, look));
                Check("Both");
                Assert.True(windows.IsBorderless(target.Handle));
                if (fill) Assert.Equal(Screen.FromHandle(target.Handle).Bounds, Desktop.BoundsOf(target.Handle));
                Assert.Equal(0, User32.GetWindowLongPtr(target.Handle, User32.GWL_STYLE) & WindowController.BorderlessMask);

                if (effectFirst)
                {
                    Assert.False(windows.ToggleBorderless(target.Handle, fill));
                    Check("Its frame back");
                    effects.TurnAllOff();
                }
                else
                {
                    effects.TurnAllOff();
                    Pump(() => Desktop.IsNear(Shown(), Color.White, 12));
                    Assert.True(Desktop.IsNear(Shown(), Color.White, 12), $"The window itself: {Shown()}.");
                    Assert.True(windows.IsBorderless(target.Handle));
                    Assert.False(windows.ToggleBorderless(target.Handle, fill));
                }
                Pump(() => Desktop.BoundsOf(target.Handle) == before);
                Assert.Equal(before, Desktop.BoundsOf(target.Handle));
                Assert.Equal(style, User32.GetWindowLongPtr(target.Handle, User32.GWL_STYLE));
                Assert.Equal((byte)255, Desktop.Alpha(target.Handle) ?? 255);
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    [GraphicsCardFact]
    public void Glass_shows_what_is_behind_through_the_page_and_turning_it_off_restores_the_window()
    {
        using var behind = new TargetProcess(new Rectangle(250, 180, 520, 400), "1E64C8");
        using var target = new TargetProcess(Spot);
        User32.SetWindowPos(target.Handle, 0, 0, 0, 0, 0, User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
        Rectangle bounds = Desktop.BoundsOf(target.Handle);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            effects.SetLevels(new ContentLevels(0.15f, 1));
            try
            {
                Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                Assert.True(WindowInfo.IsConcealed(target.Handle));
                Assert.Equal(0, Desktop.ExStyle(target.Handle) & User32.WS_EX_TRANSPARENT); // Still clickable.
                Color expected = Color.FromArgb(0x1E + (int)((0xC8 - 0x1E) * 0.15), 0x64 + (int)((0x1E - 0x64) * 0.15), 0xC8 + (int)((0x1E - 0xC8) * 0.15));
                Pump(() => Desktop.IsNear(Middle(bounds), expected, 20));
                Assert.True(Desktop.IsNear(Middle(bounds), expected, 20), $"{Middle(bounds)} rather than {expected}");

                Assert.False(effects.Toggle(target.Handle, ContentLook.Glass));
                Assert.False(WindowInfo.IsConcealed(target.Handle));
                Pump(() => Desktop.IsNear(Middle(bounds), Color.FromArgb(0xC8, 0x1E, 0x1E)));
                Assert.True(Desktop.IsNear(Middle(bounds), Color.FromArgb(0xC8, 0x1E, 0x1E)), Middle(bounds).ToString());
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    /// <summary>
    /// Dark mode draws the window again, so it shows the window as see-through as the person made it, before or after
    /// turning Dark on; and making it more see-through under Dark leaves the hidden original hidden (the owner, 16 Nov).
    /// </summary>
    [GraphicsCardTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void Dark_mode_keeps_the_windows_see_through(bool seeThroughFirst)
    {
        using var behind = new TargetProcess(new Rectangle(250, 180, 520, 400), "1E64C8");
        using var target = new TargetProcess(Spot, "FFFFFF");
        User32.SetWindowPos(target.Handle, 0, 0, 0, 0, 0, User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
        Rectangle bounds = Desktop.BoundsOf(target.Handle);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            try
            {
                if (seeThroughFirst) windows.SetOpacity(target.Handle, 128);
                Assert.True(effects.Toggle(target.Handle, ContentLook.Dark));
                if (!seeThroughFirst) windows.SetOpacity(target.Handle, 128);
                Assert.True(WindowInfo.IsConcealed(target.Handle), "The original came out from under the effect.");
                // Half the dark page, half the blue window behind.
                Color expected = Color.FromArgb((25 + 0x1E) / 2, (25 + 0x64) / 2, (25 + 0xC8) / 2);
                Pump(() => Desktop.IsNear(Middle(bounds), expected, 24));
                Assert.True(Desktop.IsNear(Middle(bounds), expected, 24), $"{Middle(bounds)} rather than {expected}");
                Assert.Equal(128, windows.OpacityOf(target.Handle));
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // A grey band on a white page: at the usual fade range it stays solid; at the widest, grey is halfway from the page
    // to black, so about half of what is behind shows through it.
    [GraphicsCardFact]
    public void The_widest_fade_range_fades_colours_far_from_the_page_too()
    {
        using var behind = new TargetProcess(new Rectangle(250, 180, 520, 400), "1E64C8");
        using var target = new TargetProcess(Spot, "FFFFFF,808080,FFFFFF");
        User32.SetWindowPos(target.Handle, 0, 0, 0, 0, 0, User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
        Rectangle bounds = Desktop.BoundsOf(target.Handle);
        Rectangle band = new(bounds.Left + bounds.Width / 2 - 5, bounds.Top + bounds.Height / 2 - 5, 10, 10);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            effects.SetLevels(new ContentLevels(0, 1, 1, Shadow: 0));
            try
            {
                Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                Color grey = Color.FromArgb(0x80, 0x80, 0x80);
                Pump(() => Desktop.IsNear(Desktop.ColorOnScreen(band), grey, 20));
                Assert.True(Desktop.IsNear(Desktop.ColorOnScreen(band), grey, 20), $"{Desktop.ColorOnScreen(band)} at 100%");

                effects.SetLevels(new ContentLevels(0, 1, WinScreen.Settings.EffectPreferences.MostFadeRange / 100f, Shadow: 0));
                bool Faded() => Desktop.ColorOnScreen(band) is var now && now.B - now.R > 40;
                Pump(Faded);
                Assert.True(Faded(), $"{Desktop.ColorOnScreen(band)} at the widest: the blue window behind should show through the grey.");
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // Turning off Leave already dark windows as they are reached only windows given Dark afterwards: one already dark
    // stayed as it was until Dark was turned off and on again.
    [GraphicsCardFact]
    public void Leaving_dark_windows_as_they_are_reaches_a_window_already_under_dark()
    {
        using var target = new TargetProcess(Spot, "202020");
        Rectangle bounds = Desktop.BoundsOf(target.Handle);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            try
            {
                Assert.True(effects.Toggle(target.Handle, ContentLook.Dark));
                Pump(() => false, 1000);
                Assert.True(Middle(bounds).GetBrightness() < 0.3f, $"{Middle(bounds)}: a dark window should be left as it is.");

                effects.LeaveAlreadyDark = false;
                Pump(() => Middle(bounds).GetBrightness() > 0.6f);
                Assert.True(Middle(bounds).GetBrightness() > 0.6f, $"{Middle(bounds)}: with nothing left as it is, Dark turns the page.");

                effects.LeaveAlreadyDark = true;
                Pump(() => Middle(bounds).GetBrightness() < 0.3f);
                Assert.True(Middle(bounds).GetBrightness() < 0.3f, $"{Middle(bounds)}: left as it is again.");
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // A picture with its own Glass levels is drawn with them while it shows: all of the page over it here, where the
    // window's levels show all of the picture.
    [GraphicsCardFact]
    public void A_pictures_own_glass_levels_are_used_while_it_shows()
    {
        string folder = Path.Combine(Path.GetTempPath(), "WinScreen background " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string red = Path.Combine(folder, "red.png");
        using (var picture = new Bitmap(64, 64))
        {
            using (Graphics g = Graphics.FromImage(picture)) g.Clear(Color.FromArgb(0xD0, 0x20, 0x20));
            picture.Save(red, System.Drawing.Imaging.ImageFormat.Png);
        }
        using var target = new TargetProcess(Spot, "FFFFFF");
        Rectangle bounds = Desktop.BoundsOf(target.Handle);
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                var windows = new WindowController([]);
                using var effects = new ContentEffects(windows);
                effects.SetLevels(new ContentLevels(0, 1, Shadow: 0));
                effects.SetBackgrounds(_ => new BackdropSet([new(red, BackdropFit.Fill)]));
                try
                {
                    Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                    Color picture = Color.FromArgb(0xD0, 0x20, 0x20);
                    Pump(() => Desktop.IsNear(Middle(bounds), picture, 24));
                    Assert.True(Desktop.IsNear(Middle(bounds), picture, 24), $"{Middle(bounds)} rather than the red picture");

                    effects.SetBackgrounds(_ => new BackdropSet([new(red, BackdropFit.Fill, Glass: new GlassLevels(100, 100, 100, GlassText.AsItIs, 0, 3))]));
                    Pump(() => Desktop.IsNear(Middle(bounds), Color.White, 24));
                    Assert.True(Desktop.IsNear(Middle(bounds), Color.White, 24), $"{Middle(bounds)} rather than the page over the picture");
                }
                finally
                {
                    effects.TurnAllOff();
                    windows.RestoreAll();
                }
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    // On a window that doesn't change, the next of a set was drawn with the levels of the one before until the window
    // drew again: the request to draw its own levels came after the drawing thread had taken the last one. And a
    // background taken away left its own levels, and the panel's mark, behind.
    [GraphicsCardFact]
    public void A_still_window_takes_the_levels_of_the_background_now_showing_and_none_once_it_goes()
    {
        string folder = Directory.CreateTempSubdirectory("winscreen-own-levels-").FullName;
        string Picture(string name, Color color)
        {
            string file = Path.Combine(folder, name + ".png");
            using var picture = new Bitmap(64, 64);
            using (Graphics g = Graphics.FromImage(picture)) g.Clear(color);
            picture.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            return file;
        }
        Color red = Color.FromArgb(0xC0, 0x20, 0x20), green = Color.FromArgb(0x20, 0xB0, 0x40);
        string r = Picture("red", red), g = Picture("green", green);
        using var target = new TargetProcess(Spot, "FFFFFF");
        Rectangle bounds = Desktop.BoundsOf(target.Handle);
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                var windows = new WindowController([]);
                using var effects = new ContentEffects(windows);
                effects.SetLevels(new ContentLevels(0, 1, Shadow: 0));
                var solidPage = new GlassLevels(100, 100, 100, GlassText.AsItIs, 0, 3);
                effects.SetBackgrounds(_ => new BackdropSet([new(r, BackdropFit.Fill, Glass: solidPage), new(g, BackdropFit.Fill)]));
                void Shows(Color color)
                {
                    Pump(() => Desktop.IsNear(Middle(bounds), color, 24), 5000);
                    Assert.True(Desktop.IsNear(Middle(bounds), color, 24), $"{Middle(bounds)} rather than {color}");
                }
                try
                {
                    Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                    Shows(Color.White);
                    effects.ShowBackground(target.Handle, 1);
                    Shows(green);
                    effects.ShowBackground(target.Handle, 0);
                    Shows(Color.White);

                    effects.SetWindowBackground(target.Handle, new BackdropSet([]));
                    Pump(() => effects.ShowingOf(target.Handle) is null);
                    Assert.Null(effects.ShowingOf(target.Handle));
                    Assert.Equal(-1, effects.ShowingAt(target.Handle));
                }
                finally
                {
                    effects.TurnAllOff();
                    windows.RestoreAll();
                }
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    // The owner, 23 Nov: a background file moved or deleted is passed over and named once; the next in the set shows,
    // and Brightness darkens the picture.
    [GraphicsCardFact]
    public void A_missing_file_is_passed_over_for_the_next_and_brightness_darkens_the_picture()
    {
        string folder = Path.Combine(Path.GetTempPath(), "WinScreen background " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string red = Path.Combine(folder, "red.png"), gone = Path.Combine(folder, "gone.png");
        using (var picture = new Bitmap(64, 64))
        {
            using (Graphics g = Graphics.FromImage(picture)) g.Clear(Color.FromArgb(0xD0, 0x20, 0x20));
            picture.Save(red, System.Drawing.Imaging.ImageFormat.Png);
        }
        using var target = new TargetProcess(Spot, "FFFFFF");
        Rectangle bounds = Desktop.BoundsOf(target.Handle);
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                var windows = new WindowController([]);
                using var effects = new ContentEffects(windows);
                var problems = new List<string>();
                effects.Problem += problems.Add;
                effects.SetLevels(new ContentLevels(0, 1, Shadow: 0));
                BackdropSet Set(int brightness) => new([new(gone, BackdropFit.Fill), new(red, BackdropFit.Fill, Brightness: brightness)]);
                effects.SetBackgrounds(_ => Set(100));
                try
                {
                    Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                    Color bright = Color.FromArgb(0xD0, 0x20, 0x20);
                    Pump(() => Desktop.IsNear(Middle(bounds), bright, 24));
                    Assert.True(Desktop.IsNear(Middle(bounds), bright, 24), $"{Middle(bounds)} rather than the red picture");
                    Pump(() => problems.Count > 0);
                    Assert.Contains("gone.png", Assert.Single(problems));
                    Assert.Equal(red, effects.ShowingOf(target.Handle)?.File);

                    effects.SetBackgrounds(_ => Set(50));
                    Color dim = Color.FromArgb(0x68, 0x10, 0x10);
                    Pump(() => Desktop.IsNear(Middle(bounds), dim, 24));
                    Assert.True(Desktop.IsNear(Middle(bounds), dim, 24), $"{Middle(bounds)} rather than half as bright");
                }
                finally
                {
                    effects.TurnAllOff();
                    windows.RestoreAll();
                }
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    private static string ColourVideo(string folder, string name, Color colour, int rate = 30, int seconds = 1)
    {
        string path = Path.Combine(folder, name);
        var size = new Size(320, 240);
        var frame = new byte[size.Width * size.Height * 4];
        for (int i = 0; i < frame.Length; i += 4) (frame[i], frame[i + 1], frame[i + 2], frame[i + 3]) = (colour.B, colour.G, colour.R, 255);
        using var writer = WinScreen.Pip.VideoFileWriter.Open(path, size, rate, sound: false, softwareOnly: true, frame);
        for (int tick = 1; tick < writer.Rate * seconds; tick++) writer.Write(tick);
        writer.Finish();
        return path;
    }

    // A video behind Glass was looked at every 8 ms, which Windows' ordinary timer makes about every 15.6 ms: a fast
    // video showed at about 64 frames a second. It is now looked at once a refresh.
    [GraphicsCardFact]
    public void A_fast_video_behind_glass_shows_each_frame_on_a_fast_display()
    {
        if (!WinScreen.Pip.ViewRecording.Supported) { Skipped.Because("Windows' video encoder isn't on this PC (an N edition)."); return; }
        string folder = Path.Combine(Path.GetTempPath(), "WinScreen background " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        using var target = new TargetProcess(Spot, "FFFFFF");
        int hz = WinScreen.Pip.PipDisplay.RefreshKnown(target.Handle).Result;
        if (hz < 100) { Skipped.Because($"The display refreshes {hz} times a second."); return; }
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                string video = ColourVideo(folder, "fast.mp4", Color.FromArgb(0x1E, 0x64, 0xC8), rate: 120, seconds: 4);
                var windows = new WindowController([]);
                using var effects = new ContentEffects(windows);
                effects.SetBackgrounds(_ => new BackdropSet([new(video, BackdropFit.Fill)]));
                try
                {
                    Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                    Pump(() => false, 1000);
                    long before = effects.PresentsOf(target.Handle);
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    Pump(() => false, 2000);
                    double rate = (effects.PresentsOf(target.Handle) - before) / clock.Elapsed.TotalSeconds;
                    double expected = Math.Min(120, hz);
                    output.WriteLine($"{rate:0} frames a second from a 120 frames a second video on a {hz} Hz display.");
                    Assert.True(rate > expected * 0.75, $"{rate:0} frames a second from a 120 frames a second video on a {hz} Hz display.");
                }
                finally
                {
                    effects.TurnAllOff();
                    windows.RestoreAll();
                }
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    // The owner, 24 Nov: like a media player, the next shows when a video ends. Nothing plain shows in between, and
    // held still (a full-screen game) it stays where it is.
    [GraphicsCardFact]
    public void Videos_of_a_set_follow_one_another_when_each_ends()
    {
        if (!WinScreen.Pip.ViewRecording.Supported) { Skipped.Because("Windows' video encoder isn't on this PC (an N edition)."); return; }
        string folder = Path.Combine(Path.GetTempPath(), "WinScreen background " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        using var target = new TargetProcess(Spot, "FFFFFF");
        Rectangle bounds = Desktop.BoundsOf(target.Handle);
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                string red = ColourVideo(folder, "red.mp4", Color.FromArgb(0xC8, 0x1E, 0x1E)), blue = ColourVideo(folder, "blue.mp4", Color.FromArgb(0x1E, 0x1E, 0xC8));
                var windows = new WindowController([]);
                using var effects = new ContentEffects(windows);
                effects.SetLevels(new ContentLevels(0, 1, Shadow: 0));
                effects.SetBackgrounds(_ => new BackdropSet([new(red, BackdropFit.Fill), new(Path.Combine(folder, "gone.mp4"), BackdropFit.Fill), new(blue, BackdropFit.Fill)]));
                try
                {
                    Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                    char Seen() => Middle(bounds) is var now && now.R > now.B + 80 ? 'r' : now.B > now.R + 80 ? 'b' : '-';
                    Pump(() => Seen() == 'r', 5000);
                    var order = new List<char>();
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    while (clock.ElapsedMilliseconds < 5200)
                    {
                        Application.DoEvents();
                        char now = Seen();
                        if (order.Count == 0 || order[^1] != now) order.Add(now);
                        Thread.Sleep(5);
                    }
                    Assert.StartsWith("rbrb", new string([.. order]));
                    effects.Hold(true);
                    for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
                    char held = Seen();
                    for (int i = 0; i < 130; i++)
                    {
                        Application.DoEvents();
                        Assert.Equal(held, Seen());
                        Thread.Sleep(20);
                    }
                    effects.Hold(false);
                    Pump(() => Seen() != held, 4000);
                    Assert.NotEqual(held, Seen());
                }
                finally
                {
                    effects.TurnAllOff();
                    windows.RestoreAll();
                }
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    // Each time Glass was turned off, its graphics device and the driver's threads stayed until a garbage collection
    // came by: 5 GB and 500 threads in 100 s of turning effects on and off (found 24 Nov).
    [GraphicsCardTheory]
    [InlineData("Glass")]
    [InlineData("Dark")]
    [InlineData("Video")]
    public void Turning_an_effect_off_lets_its_graphics_device_go(string kind)
    {
        if (kind == "Video" && !WinScreen.Pip.ViewRecording.Supported) { Skipped.Because("Windows' video encoder isn't on this PC (an N edition)."); return; }
        ContentLook look = kind == "Dark" ? ContentLook.Dark : ContentLook.Glass;
        string folder = Directory.CreateTempSubdirectory("WinScreen background ").FullName;
        using var target = new TargetProcess(Spot, "FFFFFF");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            if (kind == "Video") effects.SetBackgrounds(_ => new BackdropSet([new(ColourVideo(folder, "red.mp4", Color.Red), BackdropFit.Fill)]));
            int Threads() { using var self = System.Diagnostics.Process.GetCurrentProcess(); return self.Threads.Count; }
            void OnAndOff(int times)
            {
                for (int i = 0; i < times; i++)
                {
                    Assert.True(effects.Toggle(target.Handle, look));
                    for (int k = 0; k < 25; k++) { Application.DoEvents(); Thread.Sleep(20); }
                    effects.TurnOff(target.Handle);
                }
            }
            try
            {
                OnAndOff(2);
                int before = Threads();
                OnAndOff(10);
                Pump(() => Threads() < before + 12, 4000);
                Assert.True(Threads() < before + 12, $"{before} threads, then {Threads()} after ten more.");
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
        Directory.Delete(folder, true);
    }

    // A picture given as a link is fetched and shown; one that isn't there is named like a missing file.
    [GraphicsCardFact]
    public void A_picture_from_a_link_shows_and_a_dead_link_is_named()
    {
        using var listener = new System.Net.HttpListener();
        int port;
        using (var free = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0)) { free.Start(); port = ((System.Net.IPEndPoint)free.LocalEndpoint).Port; }
        string at = $"http://localhost:{port}/";
        listener.Prefixes.Add(at);
        listener.Start();
        byte[] png;
        using (var picture = new Bitmap(64, 64))
        {
            using (Graphics g = Graphics.FromImage(picture)) g.Clear(Color.FromArgb(0x20, 0xB0, 0x40));
            using var bytes = new MemoryStream();
            picture.Save(bytes, System.Drawing.Imaging.ImageFormat.Png);
            png = bytes.ToArray();
        }
        var serving = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                System.Net.HttpListenerContext asked;
                try { asked = await listener.GetContextAsync(); }
                catch (Exception stopped) when (stopped is System.Net.HttpListenerException or ObjectDisposedException) { return; }
                bool there = asked.Request.Url!.AbsolutePath == "/green.png";
                asked.Response.StatusCode = there ? 200 : 404;
                if (there) asked.Response.OutputStream.Write(png);
                asked.Response.Close();
            }
        });
        using var target = new TargetProcess(Spot, "FFFFFF");
        Rectangle bounds = Desktop.BoundsOf(target.Handle);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            var problems = new List<string>();
            effects.Problem += problems.Add;
            effects.SetLevels(new ContentLevels(0, 1, Shadow: 0));
            effects.SetBackgrounds(_ => new BackdropSet([new(at + "gone.png", BackdropFit.Fill), new(at + "green.png", BackdropFit.Fill)]));
            try
            {
                Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                Color green = Color.FromArgb(0x20, 0xB0, 0x40);
                Pump(() => Desktop.IsNear(Middle(bounds), green, 24) && problems.Count > 0, 8000);
                Assert.True(Desktop.IsNear(Middle(bounds), green, 24), $"{Middle(bounds)} rather than the linked picture");
                Assert.Contains("gone.png", Assert.Single(problems));
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
                listener.Stop();
            }
        });
        Assert.True(serving.Wait(5000));
    }

    // The owner, 24 Nov: the window's own panel changes its background live, for that window only, and shows the one of a
    // set that is being changed.
    [GraphicsCardFact]
    public void A_window_can_have_its_own_background_and_show_any_of_its_set()
    {
        string folder = Directory.CreateTempSubdirectory("winscreen-own-background-").FullName;
        string Picture(string name, Color color)
        {
            string file = Path.Combine(folder, name + ".png");
            using var picture = new Bitmap(64, 64);
            using (Graphics g = Graphics.FromImage(picture)) g.Clear(color);
            picture.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            return file;
        }
        Color red = Color.FromArgb(0xC0, 0x20, 0x20), green = Color.FromArgb(0x20, 0xB0, 0x40), blue = Color.FromArgb(0x20, 0x40, 0xC0);
        string r = Picture("red", red), g = Picture("green", green), b = Picture("blue", blue);
        using var target = new TargetProcess(Spot, "FFFFFF");
        using var other = new TargetProcess(new Rectangle(800, 220, 420, 300), "FFFFFF");
        try
        {
            WindowMenuBuilderTests.OnUiThread(() =>
            {
                var windows = new WindowController([]);
                using var effects = new ContentEffects(windows);
                effects.SetLevels(new ContentLevels(0, 1, Shadow: 0));
                effects.SetBackgrounds(_ => new BackdropSet([new(r, BackdropFit.Fill)]));
                void Shows(TargetProcess window, Color color)
                {
                    Color Now() => Middle(Desktop.BoundsOf(window.Handle));
                    Pump(() => Desktop.IsNear(Now(), color, 16), 5000);
                    Assert.True(Desktop.IsNear(Now(), color, 16), $"{Now()} rather than {color}");
                }
                try
                {
                    Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                    Assert.True(effects.Toggle(other.Handle, ContentLook.Glass));
                    Shows(target, red);
                    effects.SetWindowBackground(target.Handle, new BackdropSet([new(g, BackdropFit.Fill), new(b, BackdropFit.Fill)]));
                    Shows(target, green);
                    Shows(other, red);
                    Assert.True(effects.HasOwnBackground(target.Handle));
                    effects.ShowBackground(target.Handle, 1);
                    Shows(target, blue);
                    Assert.Equal(1, effects.ShowingAt(target.Handle));
                    // The owner, 27 Nov: a new order, switch or minutes leaves the one showing as it is.
                    effects.SetWindowBackground(target.Handle, new BackdropSet([new(g, BackdropFit.Fill), new(b, BackdropFit.Fill)],
                        BackdropOrder.Shuffle, 2, BackdropSwitch.Timed));
                    Pump(() => false, 500); // Taken one at a time, or the drawing thread sees only the last.
                    effects.SetWindowBackground(target.Handle, new BackdropSet([new(g, BackdropFit.Fill), new(b, BackdropFit.Fill)]));
                    Pump(() => false, 1000);
                    Shows(target, blue);
                    Assert.Equal(1, effects.ShowingAt(target.Handle));
                    effects.ShowBackground(target.Handle, null);
                    Shows(target, green);
                    // Dimmed as it shows, without starting over.
                    effects.SetWindowBackground(target.Handle, new BackdropSet([new(g, BackdropFit.Fill, Brightness: 50), new(b, BackdropFit.Fill)]));
                    Shows(target, Color.FromArgb(0x10, 0x58, 0x20));
                    // A change to every app's leaves it alone; none at all is a choice too.
                    effects.SetBackgrounds(_ => new BackdropSet([new(b, BackdropFit.Fill)]));
                    Shows(other, blue);
                    Shows(target, Color.FromArgb(0x10, 0x58, 0x20));
                    effects.SetWindowBackground(target.Handle, new BackdropSet([]));
                    Pump(() => effects.BackdropOf(target.Handle) is null);
                    Assert.Null(effects.BackdropOf(target.Handle));
                    effects.SetWindowBackground(target.Handle, null);
                    Shows(target, blue);
                    Assert.False(effects.HasOwnBackground(target.Handle));
                }
                finally
                {
                    effects.TurnAllOff();
                    windows.RestoreAll();
                }
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    // EFF-C2: Glass on a view: the view's white page lets the window behind it show through.
    [GraphicsCardFact]
    public void Glass_on_a_view_lets_the_window_behind_show_through()
    {
        Color green = Color.FromArgb(0x20, 0xB0, 0x40);
        using var behind = new TargetProcess(new Rectangle(820, 140, 720, 520), "20B040");
        using var source = new TargetProcess(Spot, "FFFFFF");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            effects.SetLevels(new ContentLevels(0, 1, Shadow: 0));
            using var view = new Pip.PipWindow(source.Handle, windows);
            effects.UseOwnWindows(window => window == view.Handle ? new ContentEffects.OwnWindow(view.Program, view.ConcealForGlass, 255, view.CanHaveGlass) : null);
            view.ShowOnTop();
            view.Bounds = new Rectangle(940, 240, 420, 300);
            Color Now() => Middle(Desktop.BoundsOf(view.Handle));
            try
            {
                Pump(() => Desktop.IsNear(Now(), Color.White, 24), 5000);
                Assert.True(Desktop.IsNear(Now(), Color.White, 24), $"{Now()} before Glass");
                Assert.True(effects.Toggle(view.Handle, ContentLook.Glass));
                Assert.True(view.UnderGlass);
                Pump(() => Desktop.IsNear(Now(), green, 20), 6000);
                Assert.True(Desktop.IsNear(Now(), green, 20), $"{Now()} with Glass on the view");
                view.Bounds = new Rectangle(900, 200, 460, 340);
                Pump(() => false, 800);
                Assert.True(Desktop.IsNear(Now(), green, 20), $"{Now()} once the view moved");
                Assert.False(effects.Toggle(view.Handle, ContentLook.Glass));
                Assert.False(view.UnderGlass);
                Pump(() => Desktop.IsNear(Now(), Color.White, 24), 5000);
                Assert.True(Desktop.IsNear(Now(), Color.White, 24), $"{Now()} with Glass off again");
            }
            finally
            {
                effects.TurnAllOff();
                view.Close();
                windows.RestoreAll();
            }
        });
    }

    // EFF-C1: another app's window plays live behind Glass, and keeps playing once a view parks it out of sight.
    [GraphicsCardFact]
    public void Another_window_shows_live_behind_glass_even_once_parked()
    {
        Color green = Color.FromArgb(0x20, 0xB0, 0x40);
        using var target = new TargetProcess(Spot, "FFFFFF");
        using var source = new TargetProcess(new Rectangle(760, 160, 640, 480), "20B040");
        string program = WindowInfo.ProgramOf(source.Handle);
        Assert.NotEqual("", program);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            effects.SetLevels(new ContentLevels(0, 1, Shadow: 0));
            effects.SetBackgrounds(_ => new BackdropSet([new(BackdropText.WindowText(program), BackdropFit.Fill)]));
            Color Now() => Middle(Desktop.BoundsOf(target.Handle));
            try
            {
                Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                Pump(() => Desktop.IsNear(Now(), green, 16), 8000);
                Assert.True(Desktop.IsNear(Now(), green, 16), $"{Now()} rather than the window behind");
                windows.Hide(source.Handle);
                windows.Park(source.Handle);
                Pump(() => false, 2500);
                Assert.True(Desktop.IsNear(Now(), green, 16), $"{Now()} once the window was parked");
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // The window behind Glass minimized: the app's other window is looked for and shows instead of the last frame.
    [GraphicsCardFact]
    public void A_minimized_window_behind_glass_gives_way_to_another_of_its_app()
    {
        Color green = Color.FromArgb(0x20, 0xB0, 0x40), blue = Color.FromArgb(0x1E, 0x64, 0xC8);
        using var target = new TargetProcess(Spot, "FFFFFF");
        using var large = new TargetProcess(new Rectangle(760, 160, 640, 480), "20B040");
        using var small = new TargetProcess(new Rectangle(760, 660, 320, 200), "1E64C8");
        string program = WindowInfo.ProgramOf(large.Handle);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            effects.SetLevels(new ContentLevels(0, 1, Shadow: 0));
            effects.SetBackgrounds(_ => new BackdropSet([new(BackdropText.WindowText(program), BackdropFit.Fill)]));
            Color Now() => Middle(Desktop.BoundsOf(target.Handle));
            try
            {
                Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                Pump(() => Desktop.IsNear(Now(), green, 16), 8000);
                Assert.True(Desktop.IsNear(Now(), green, 16), $"{Now()} rather than the app's largest window");
                User32.ShowWindow(large.Handle, 6); // SW_MINIMIZE
                Pump(() => Desktop.IsNear(Now(), blue, 16), 8000);
                Assert.True(Desktop.IsNear(Now(), blue, 16), $"{Now()} once the largest window was minimized");
            }
            finally
            {
                effects.TurnAllOff();
                User32.ShowWindow(large.Handle, 9); // SW_RESTORE
            }
        });
    }

    // The owner, 23 Nov, after Lively: a background's sound plays only while its app is in front, unless the person
    // turns that off; WinScreen's own windows coming forward (its menu) change nothing.
    [GraphicsCardFact]
    public void A_backgrounds_sound_follows_its_app_to_the_front()
    {
        using var other = new TargetProcess(new Rectangle(700, 120, 300, 200), "1E64C8");
        using var target = new TargetProcess(Spot, "FFFFFF");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            effects.SetBackgrounds(_ => new BackdropSet([new(@"C:\nowhere\sea.mp4", BackdropFit.Fill, 50)]));
            using var own = new Form { StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(40, 40, 200, 120) };
            void Pump(Func<bool> until)
            {
                for (int i = 0; i < 150 && !until(); i++) { Application.DoEvents(); Thread.Sleep(20); }
            }
            try
            {
                Desktop.GainForegroundRights();
                Desktop.Activate(target.Handle);
                Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                Assert.Equal(target.Handle, effects.Audible);
                Assert.True(effects.Hearing);
                own.Show();
                own.Activate();
                for (int i = 0; i < 25; i++) { Application.DoEvents(); Thread.Sleep(20); }
                Assert.True(effects.Hearing, "WinScreen's own window came forward, and the sound stopped.");
                Desktop.GainForegroundRights();
                Desktop.Activate(other.Handle);
                Pump(() => !effects.Hearing);
                Assert.False(effects.Hearing);
                effects.SoundOnlyInFront = false;
                Assert.True(effects.Hearing);
                effects.SoundOnlyInFront = true;
                Desktop.GainForegroundRights();
                Desktop.Activate(target.Handle);
                Pump(() => effects.Hearing);
                Assert.True(effects.Hearing);

                // Another window of the same app is another page: Chrome's windows are one app, and using one through its
                // view started the sound of another's background (the owner, 8 Dec 2026). A dialog of its own keeps it.
                nint second = target.CreateSecondWindow(new Rectangle(1050, 400, 300, 200));
                Desktop.GainForegroundRights();
                Desktop.Activate(second);
                Pump(() => !effects.Hearing);
                Assert.False(effects.Hearing, "Another window of the same app came forward, and the sound went on.");
                Desktop.GainForegroundRights();
                Desktop.Activate(target.Handle);
                Pump(() => effects.Hearing);
                nint dialog = target.ShowDialog();
                Pump(() => User32.GetForegroundWindow() == dialog);
                for (int i = 0; i < 15; i++) { Application.DoEvents(); Thread.Sleep(20); }
                Assert.True(effects.Hearing, $"The window's own dialog came forward, and the sound stopped (front 0x{User32.GetForegroundWindow():X}, dialog 0x{dialog:X}, owner 0x{User32.GetWindow(dialog, 4):X}, root owner 0x{User32.GetAncestor(dialog, User32.GA_ROOTOWNER):X}, window 0x{target.Handle:X}).");
                User32.PostMessage(dialog, 0x0010 /* WM_CLOSE */, 0, 0);

                effects.Hold(true);
                Assert.True(effects.Held);
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // The owner, 28 Nov: the shadow's switch went for a strength and a width. A black band on a see-through white page
    // over a blue window: next to the band the page stays white as solid as the strength says; further out only a wide
    // shadow reaches.
    [GraphicsCardFact]
    public void The_text_shadow_is_as_solid_and_as_wide_as_chosen()
    {
        using var behind = new TargetProcess(new Rectangle(250, 180, 520, 400), "1E64C8");
        using var target = new TargetProcess(Spot, "FFFFFF,000000,FFFFFF");
        User32.SetWindowPos(target.Handle, 0, 0, 0, 0, 0, User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
        Rectangle bounds = Desktop.BoundsOf(target.Handle);
        int middle = bounds.Top + bounds.Height / 2, bandLeft = bounds.Left + bounds.Width / 3 - 20;
        // The band is found on screen: the last test's picture can still be showing there for a moment.
        Assert.True(Desktop.WaitFor(() => Desktop.ColorOnScreen(new Rectangle(bounds.Left + bounds.Width / 2, middle, 1, 1)).R < 60 &&
            Desktop.ColorOnScreen(new Rectangle(bounds.Left + 20, middle, 1, 1)).R > 200), "The test window didn't show.");
        while (bandLeft < bounds.Left + bounds.Width / 3 + 20 && Desktop.ColorOnScreen(new Rectangle(bandLeft, middle, 1, 1)).R > 128) bandLeft++;
        float scale = User32.GetDpiForWindow(target.Handle) / 96f;
        Rectangle near = new(bandLeft - (int)Math.Ceiling(2 * scale), middle - 5, Math.Max(1, (int)scale), 10);
        Rectangle far = new(bandLeft - (int)Math.Ceiling(6 * scale), middle - 5, Math.Max(1, (int)scale), 10);
        Rectangle page = new(bounds.Left + 20, middle - 5, 30, 10);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            int Red(Rectangle area) => Desktop.ColorOnScreen(area).R;
            (int Near, int Far) Shown(float strength, int width, Func<int, int, bool> ready)
            {
                effects.SetLevels(new ContentLevels(0, 1, Shadow: strength, ShadowWidth: width));
                Pump(() => ready(Red(near), Red(far)));
                Thread.Sleep(150);
                return (Red(near), Red(far));
            }
            try
            {
                effects.SetLevels(new ContentLevels(0, 1, ShadowWidth: 3));
                Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                Pump(() => Red(page) < 60);
                Assert.True(Red(page) < 60, $"The page {Desktop.ColorOnScreen(page)} didn't go see-through.");

                (int Near, int Far) full = Shown(1, 3, (n, _) => n > 180);
                Assert.True(full.Near > 180, $"Next to the band {full.Near}: no shadow at full strength.");
                Assert.True(full.Far < 70, $"6 px out {full.Far}: a 3 px shadow reached it.");

                (int Near, int Far) wide = Shown(1, 8, (_, f) => f > 110);
                Assert.True(wide.Far > 110, $"6 px out {wide.Far}: an 8 px shadow didn't reach it.");

                (int Near, int Far) weak = Shown(0.4f, 3, (n, _) => n < 160);
                Assert.True(weak.Near is > 70 and < 160, $"Next to the band {weak.Near} at 40% (full was {full.Near}).");

                (int Near, int Far) none = Shown(0, 3, (n, _) => n < 60);
                Assert.True(none.Near < 60, $"Next to the band {none.Near} with no shadow.");
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // Light text on a white page with a black band: the page turns dark and see-through, the band light; the shadow
    // keeps a strip of the page solid beside the band, and without it that strip is as see-through as the rest.
    [GraphicsCardFact]
    public void Light_text_flips_a_light_page_and_the_shadow_can_be_turned_off()
    {
        using var behind = new TargetProcess(new Rectangle(250, 180, 520, 400), "1E64C8");
        using var target = new TargetProcess(Spot, "FFFFFF,000000,FFFFFF");
        User32.SetWindowPos(target.Handle, 0, 0, 0, 0, 0, User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
        Rectangle bounds = Desktop.BoundsOf(target.Handle);
        int bandLeft = bounds.Left + bounds.Width / 3;
        Rectangle page = new(bounds.Left + 20, bounds.Top + bounds.Height / 2 - 5, 30, 10);
        Rectangle band = new(bandLeft + bounds.Width / 6 - 5, bounds.Top + bounds.Height / 2 - 5, 10, 10);
        Rectangle beside = new(bandLeft - 3, bounds.Top + bounds.Height / 2 - 5, 2, 10);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            effects.SetLevels(new ContentLevels(0.15f, 1, TextColor: GlassText.Light));
            try
            {
                Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                // The page flipped to #191919, 15% of it over the blue window behind.
                Color expected = Color.FromArgb((int)(25 * 0.15 + 0x1E * 0.85), (int)(25 * 0.15 + 0x64 * 0.85), (int)(25 * 0.15 + 0xC8 * 0.85));
                Pump(() => Desktop.IsNear(Desktop.ColorOnScreen(page), expected, 20));
                Assert.True(Desktop.IsNear(Desktop.ColorOnScreen(page), expected, 20), $"Page {Desktop.ColorOnScreen(page)} rather than {expected}");
                Color text = Desktop.ColorOnScreen(band);
                Assert.True(text.GetBrightness() > 0.8f, $"The black band stayed {text}.");
                Color shadow = Desktop.ColorOnScreen(beside);
                Assert.True(shadow.B < 120, $"Beside the band {shadow}: no shadow.");

                effects.SetLevels(new ContentLevels(0.15f, 1, TextColor: GlassText.Light, Shadow: 0));
                Pump(() => Desktop.ColorOnScreen(beside).B > 140);
                Color none = Desktop.ColorOnScreen(beside);
                Assert.True(Desktop.IsNear(none, expected, 30), $"Beside the band {none} rather than {expected} with the shadow off.");
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    [GraphicsCardFact]
    public void Dark_turns_a_light_page_dark_and_follows_the_window()
    {
        using var target = new TargetProcess(Spot, "F0F0F0");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            try
            {
                Assert.True(effects.Toggle(target.Handle, ContentLook.Dark));
                Rectangle bounds = Desktop.BoundsOf(target.Handle);
                Pump(() => Middle(bounds).GetBrightness() < 0.2f);
                Assert.True(Middle(bounds).GetBrightness() < 0.2f, Middle(bounds).ToString());

                User32.SetWindowPos(target.Handle, 0, 500, 260, 0, 0, User32.SWP_NOSIZE | User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
                Rectangle moved = Desktop.BoundsOf(target.Handle);
                Pump(() => Middle(moved).GetBrightness() < 0.2f);
                Assert.True(Middle(moved).GetBrightness() < 0.2f, "The effect didn't follow the window.");
                Assert.True(effects.Has(target.Handle, ContentLook.Dark));
                Assert.False(effects.Has(target.Handle, ContentLook.Glass));

                // Choosing Glass on a dark window swaps the effect rather than stacking them.
                Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                Assert.True(effects.Has(target.Handle, ContentLook.Glass));
                Assert.Equal(1, effects.Count);
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }

            Assert.False(WindowInfo.IsConcealed(target.Handle));
        });
    }

    // A white page (half the window, so it reads as the page), black text and a red picture side by side. The page and text levels set what white and black become;
    // Keep colors brings the red back while the page and text still turn.
    [GraphicsCardFact]
    public void Dark_levels_set_the_page_and_text_and_keep_colours_brings_pictures_back()
    {
        using var target = new TargetProcess(new Rectangle(300, 220, 800, 300), "FFFFFF,FFFFFF,000000,E8453C");
        User32.SetWindowPos(target.Handle, 0, 0, 0, 0, 0, User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
        Rectangle bounds = Desktop.BoundsOf(target.Handle);
        Rectangle Stripe(int index) => new(bounds.Left + bounds.Width * (2 * index + 1) / 8 - 5, bounds.Top + bounds.Height / 2 - 5, 10, 10);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            effects.SetLevels(new ContentLevels(0.15f, 1, DarkPage: 0.3f, DarkText: 0.6f));
            try
            {
                Assert.True(effects.Toggle(target.Handle, ContentLook.Dark));
                Color page = Color.FromArgb(77, 77, 77), text = Color.FromArgb(153, 153, 153);
                bool Levelled() => Desktop.IsNear(Desktop.ColorOnScreen(Stripe(0)), page, 12) && Desktop.IsNear(Desktop.ColorOnScreen(Stripe(2)), text, 12);
                Pump(Levelled);
                Assert.True(Levelled(), $"Page {Desktop.ColorOnScreen(Stripe(0))}, text {Desktop.ColorOnScreen(Stripe(2))}.");
                Color red = Color.FromArgb(0xE8, 0x45, 0x3C); // Bright enough to be kept as it is; darker colours are lifted.
                Assert.False(Desktop.IsNear(Desktop.ColorOnScreen(Stripe(3)), red, 30), $"Red at 0%: {Desktop.ColorOnScreen(Stripe(3))}.");

                effects.SetLevels(new ContentLevels(0.15f, 1, DarkPage: 0.3f, DarkText: 0.6f, DarkColors: 1));
                bool Kept() => Desktop.IsNear(Desktop.ColorOnScreen(Stripe(3)), red, 12);
                Pump(Kept);
                Assert.True(Kept(), $"Red at 100%: {Desktop.ColorOnScreen(Stripe(3))}.");
                Assert.True(Levelled(), $"Page {Desktop.ColorOnScreen(Stripe(0))}, text {Desktop.ColorOnScreen(Stripe(2))} with colors kept.");
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // A browser's tooltips, menus and full-screen notice are popups it owns, which Windows keeps right above it. The
    // overlay kept trying to get between them and was told of each of its own tries: 1.2.0-beta.1 logged about 240
    // tries a second for a minute, and the gesture hook was dropped for the stalled thread.
    [GraphicsCardFact]
    public void Glass_settles_above_a_window_that_shows_a_popup_of_its_own()
    {
        using var target = new TargetProcess(Spot);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            try
            {
                Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                Pump(() => false, 500);
                int before = effects.RestacksOf(target.Handle);
                nint popup = target.ShowPopup(new Point(Spot.Left + 60, Spot.Top + 60));
                Pump(() => false, 1500);
                int restacks = effects.RestacksOf(target.Handle) - before;
                Assert.True(restacks <= 3, $"The effect moved {restacks} times in a second and a half.");
                Assert.True(effects.Has(target.Handle, ContentLook.Glass));
                nint overlay = effects.OverlayOf(target.Handle);
                Assert.True(Desktop.IsAbove(popup, overlay), "The popup went under the effect.");
                Assert.True(Desktop.IsAbove(overlay, target.Handle), "The effect went under its window.");
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // A window that grows under Glass: the first frame at the new size comes in a surface of the old size, and was
    // copied past its edge. The copy was dropped and a blank picture showed (a black page here) until the window drew again.
    [GraphicsCardFact]
    public void A_window_growing_under_glass_never_shows_a_blank_frame()
    {
        using var target = new TargetProcess(Spot, "FFFFFF");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            effects.SetLevels(new ContentLevels(1, 1, Shadow: 0));
            try
            {
                Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
                Rectangle bounds = Desktop.BoundsOf(target.Handle);
                Pump(() => Middle(bounds).GetBrightness() > 0.8f);
                Assert.True(Middle(bounds).GetBrightness() > 0.8f, $"{Middle(bounds)} rather than the white page");
                for (int step = 1; step <= 8; step++)
                {
                    User32.SetWindowPos(target.Handle, 0, 0, 0, Spot.Width + step * 40, Spot.Height + step * 20,
                        User32.SWP_NOMOVE | User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
                    for (int look = 0; look < 6; look++)
                    {
                        Pump(() => false, 50);
                        Color now = Middle(bounds);
                        Assert.True(now.GetBrightness() > 0.8f, $"Growing, step {step}: {now} rather than the white page");
                    }
                }
            }
            finally
            {
                effects.TurnAllOff();
                windows.RestoreAll();
            }
        });
    }

    // A driver update or a graphics reset used to end every effect for good. It starts again once, as it was; a second
    // loss soon after turns it off and says so.
    [GraphicsCardFact]
    public void An_effect_starts_again_as_it_was_after_the_graphics_card_resets()
    {
        using var target = new TargetProcess(Spot, "E8E8E8");
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            var problems = new List<string>();
            effects.Problem += problems.Add;
            var own = new ContentLevels(0.4f, 1, Shadow: 0);
            Assert.True(effects.Toggle(target.Handle, ContentLook.Glass));
            effects.SetWindowLevels(target.Handle, own);
            nint first = effects.OverlayOf(target.Handle);

            effects.LoseDevice(target.Handle);
            Pump(() => effects.Restarting(target.Handle));
            Assert.True(effects.Restarting(target.Handle), "The effect wasn't set to start again.");
            Pump(() => effects.Has(target.Handle, ContentLook.Glass), 5000);
            Assert.True(effects.Has(target.Handle, ContentLook.Glass), "The effect didn't start again.");
            Assert.NotEqual(first, effects.OverlayOf(target.Handle));
            Assert.Equal(own, effects.LevelsOf(target.Handle));
            Assert.Empty(problems);

            effects.LoseDevice(target.Handle);
            Pump(() => problems.Count > 0);
            Assert.False(effects.Has(target.Handle));
            Assert.False(effects.Restarting(target.Handle));
            Assert.Single(problems);
            Assert.False(WindowInfo.IsConcealed(target.Handle));
        });
    }

    [GraphicsCardFact]
    public void A_window_that_closes_takes_its_effect_with_it()
    {
        var target = new TargetProcess(Spot);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            var windows = new WindowController([]);
            using var effects = new ContentEffects(windows);
            effects.Toggle(target.Handle, ContentLook.Glass);
            target.Dispose();
            Pump(() => !User32.IsWindow(target.Handle));
            effects.DropClosed();
            Assert.Equal(0, effects.Count);
        });
    }
}
