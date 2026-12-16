using Vortice.Direct3D11;
using WinScreen.Glass;
using Xunit;

namespace WinScreen.Tests;

// Which picture or video of a set shows, without a graphics card or files: stand-ins say whether they open, show a
// picture or end, and a clock of the test's own moves time on.
public sealed class BackdropPlayerTests
{
    private sealed class StandIn(string file, bool picture) : Backdrop
    {
        public readonly string File = file;
        public bool Shown, Disposed, EndedNow;

        public override bool HasPicture => Shown && picture;

        public override bool Ended => EndedNow;

        public override bool Update(ID3D11Device device, ID3D11DeviceContext context)
        {
            if (Shown) return false;
            Shown = true;
            return true;
        }

        public override void Dispose()
        {
            Disposed = true;
            base.Dispose();
        }
    }

    private sealed class Rig
    {
        public long Now;
        public readonly HashSet<string> Broken = [];
        public readonly List<StandIn> Opened = [];
        public readonly List<string> Reported = [];
        public bool Pictures = true;
        public readonly BackdropPlayer Player;

        public Rig() => Player = new BackdropPlayer(true, Open, (item, _) => Reported.Add(item?.File ?? "?"), () => new Size(1920, 1080),
            () => Now, new Random(1));

        private Backdrop Open(BackdropChoice item, bool once)
        {
            if (Broken.Contains(item.File)) throw new IOException("can't");
            var opened = new StandIn(item.File, Pictures);
            Opened.Add(opened);
            return opened;
        }

        public bool Step(int jump = BackdropPlayer.NoJump) =>
            Player.Turn(false, false, jump) | Player.Update(null!, null!, false, false, false, (_, _) => 0);

        public string? Showing => Player.Showing?.File;

        public string? Drawn => (Player.Drawn as StandIn)?.File;
    }

    private static BackdropSet Set(params string[] files) => new([.. files.Select(file => new BackdropChoice(file, BackdropFit.Fill))],
        Switch: BackdropSwitch.Timed, Minutes: 5);

    [Fact]
    public void One_that_cant_be_opened_is_passed_over_for_the_next_and_named()
    {
        var rig = new Rig();
        rig.Broken.Add("a.jpg");
        rig.Player.Choose(Set("a.jpg", "b.jpg", "c.jpg"));
        rig.Step();
        Assert.Equal("b.jpg", rig.Showing);
        Assert.Equal(["a.jpg"], rig.Reported);
    }

    [Fact]
    public void When_none_opens_it_tries_again_after_twice_as_long_each_time_up_to_five_minutes()
    {
        var rig = new Rig();
        rig.Broken.UnionWith(["a.jpg", "b.jpg"]);
        rig.Player.Choose(Set("a.jpg", "b.jpg"));
        Assert.Null(rig.Showing);
        var waits = new List<long>();
        for (int i = 0; i < 9; i++)
        {
            waits.Add(rig.Player.RetryAt - rig.Now);
            rig.Now = rig.Player.RetryAt;
            rig.Step();
        }
        Assert.Equal([5_000L, 10_000, 20_000, 40_000, 80_000, 160_000, 300_000, 300_000, 300_000], waits);

        rig.Broken.Clear();
        rig.Now = rig.Player.RetryAt;
        rig.Step();
        Assert.NotNull(rig.Showing);
    }

    [Fact]
    public void The_last_picture_stays_on_screen_until_the_next_has_one()
    {
        var rig = new Rig();
        rig.Player.Choose(Set("a.jpg", "b.jpg"));
        rig.Step();
        Assert.Equal(("a.jpg", "a.jpg"), (rig.Showing, rig.Drawn));
        rig.Now += 5 * 60_000;
        rig.Player.Turn(false, false, BackdropPlayer.NoJump);
        Assert.Equal(("b.jpg", "a.jpg"), (rig.Showing, rig.Drawn));
        rig.Player.Update(null!, null!, false, false, false, (_, _) => 0);
        Assert.Equal("b.jpg", rig.Drawn);
        Assert.True(rig.Opened[0].Disposed);
    }

    [Fact]
    public void A_video_that_ends_and_one_asked_for_both_bring_on_another()
    {
        var rig = new Rig();
        rig.Player.Choose(Set("a.mp4", "b.jpg", "c.jpg"));
        rig.Step();
        rig.Opened[^1].EndedNow = true;
        rig.Step();
        Assert.Equal("b.jpg", rig.Showing);
        rig.Step(jump: 0);
        Assert.Equal("a.mp4", rig.Showing);
        rig.Step(jump: BackdropPlayer.NextOne);
        Assert.Equal("b.jpg", rig.Showing);
    }

    [Fact]
    public void New_minutes_count_from_now_and_a_new_order_doesnt_cut_off_the_one_showing()
    {
        var rig = new Rig();
        BackdropSet set = Set("a.jpg", "b.jpg", "c.jpg");
        rig.Player.Choose(set);
        rig.Step();
        rig.Now += 4 * 60_000;
        rig.Player.Choose(set with { Minutes = 10 });
        Assert.Equal(TimeSpan.FromMinutes(10), rig.Player.Wait(60, false, false));
        int opened = rig.Opened.Count;
        rig.Player.Choose(set with { Minutes = 10, Order = BackdropOrder.Shuffle });
        Assert.Equal(opened, rig.Opened.Count);
        Assert.Equal("a.jpg", rig.Showing);
    }

    [Fact]
    public void Hidden_or_held_nothing_moves_on()
    {
        var rig = new Rig();
        rig.Player.Choose(Set("a.jpg", "b.jpg"));
        rig.Step();
        rig.Now += 6 * 60_000;
        rig.Player.Turn(true, false, BackdropPlayer.NoJump);
        rig.Player.Turn(false, true, BackdropPlayer.NoJump);
        Assert.Equal("a.jpg", rig.Showing);
        Assert.Equal(Timeout.InfiniteTimeSpan, rig.Player.Wait(60, true, false));
    }
}
