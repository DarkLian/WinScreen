using WinScreen.Glass;
using WinScreen.Tests.Support;
using Xunit;

namespace WinScreen.Tests;

// What Dark's and Glass's shaders compute, on Windows' software renderer: no graphics card needed, so these run in
// every logic run. The real-window checks (`ContentEffectTests`) still need one.
public sealed class EffectShaderTests
{
    private const int Width = 64, Height = 48;
    private static readonly ContentLevels Glass = new(0.15f, 1, Shadow: 0);
    private static readonly ContentLevels Dark = new(0.15f, 1);

    private static EffectFrame DarkFrame(ContentLevels? levels = null, bool leaveDark = true, params Rectangle[] kept) =>
        new(ContentLook.Dark, levels ?? Dark, leaveDark, kept, 1);

    private static EffectFrame GlassFrame(ContentLevels? levels = null, params Rectangle[] kept) =>
        new(ContentLook.Glass, levels ?? Glass, true, kept, 1);

    private static void Near(int expected, int actual, int within = 1) =>
        Assert.True(Math.Abs(expected - actual) <= within, $"expected {expected}±{within}, was {actual}");

    // A white page with a black bar of "text" across its middle.
    private static Color[,] Page(Color page, Color text) =>
        WarpPasses.Filled(Width, Height, page, (x, y) => y is >= 20 and < 24 && x is >= 8 and < 56 ? text : null);

    [Fact]
    public void Dark_turns_white_into_its_page_level_and_black_into_its_text_level()
    {
        using var warp = new WarpPasses();
        Rgba[,] shown = warp.Process(Page(Color.White, Color.Black), DarkFrame());
        Rgba page = shown[2, 2], text = shown[30, 21];
        Near(26, page.R);
        Assert.Equal(page.R, page.G);
        Assert.Equal(page.R, page.B);
        Assert.Equal(255, page.A);
        Assert.Equal(new Rgba(255, 255, 255, 255), text);

        shown = warp.Process(Page(Color.White, Color.Black), DarkFrame(Dark with { DarkPage = 0.3f, DarkText = 0.8f }));
        Near(77, shown[2, 2].R);
        Near(204, shown[30, 21].R);
    }

    [Fact]
    public void Dark_keeps_a_colours_hue_and_keep_colours_brings_it_back_as_it_was()
    {
        using var warp = new WarpPasses();
        Color[,] window = WarpPasses.Filled(Width, Height, Color.White, (x, y) => x is >= 20 and < 40 && y is >= 10 and < 30 ? Color.Red : null);
        Rgba flipped = warp.Process(window, DarkFrame())[30, 20];
        Assert.True(flipped.R > flipped.G + 60 && flipped.G == flipped.B, $"red stays red after flipping: {flipped}");

        Rgba kept = warp.Process(window, DarkFrame(Dark with { DarkColors = 1 }))[30, 20];
        Assert.Equal(new Rgba(255, 0, 0, 255), kept);
    }

    [Fact]
    public void A_dark_page_is_left_as_it_is_unless_asked_and_a_light_one_is_flipped()
    {
        using var warp = new WarpPasses();
        Color darkPage = Color.FromArgb(13, 13, 13);
        Color[,] window = Page(darkPage, Color.White);
        Rgba[,] left = warp.Process(window, DarkFrame());
        Assert.Equal(new Rgba(13, 13, 13, 255), left[2, 2]);
        Assert.Equal(new Rgba(255, 255, 255, 255), left[30, 21]);

        warp.Passes.ResetPage();
        Rgba[,] flipped = warp.Process(window, DarkFrame(leaveDark: false));
        Assert.True(flipped[2, 2].R > 200, $"a dark page flipped turns light: {flipped[2, 2]}");
    }

    [Fact]
    public void A_kept_area_is_shown_as_it_is_under_Dark_and_Glass()
    {
        using var warp = new WarpPasses();
        var area = Rectangle.FromLTRB(4, 4, 12, 12);
        Color[,] window = Page(Color.White, Color.Black);
        Assert.Equal(new Rgba(255, 255, 255, 255), warp.Process(window, DarkFrame(kept: area))[6, 6]);
        Assert.Equal(new Rgba(255, 255, 255, 255), warp.Process(window, GlassFrame(kept: area))[6, 6]);
        Assert.NotEqual(255, warp.Process(window, GlassFrame(kept: area))[20, 6].A);
    }

    [Fact]
    public void Glass_leaves_the_page_at_its_level_and_text_solid()
    {
        using var warp = new WarpPasses();
        Rgba[,] shown = warp.Process(Page(Color.White, Color.Black), GlassFrame());
        Rgba page = shown[2, 2];
        Near(38, page.A);
        Near(38, page.R);
        Assert.Equal(new Rgba(0, 0, 0, 255), shown[30, 21]);
    }

    [Fact]
    public void Glass_fades_a_colour_less_the_farther_it_is_from_the_page()
    {
        using var warp = new WarpPasses();
        int[] greys = [250, 235, 220, 200, 170, 120];
        Color[,] window = WarpPasses.Filled(Width, Height, Color.White,
            (x, y) => y is >= 30 and < 40 && x / 8 < greys.Length ? Color.FromArgb(greys[x / 8], greys[x / 8], greys[x / 8]) : null);
        Rgba[,] shown = warp.Process(window, GlassFrame());
        int previous = shown[2, 2].A;
        for (int i = 0; i < greys.Length; i++)
        {
            int alpha = shown[i * 8 + 4, 35].A;
            Assert.True(alpha >= previous, $"grey {greys[i]}: alpha {alpha} after {previous}");
            previous = alpha;
        }
        Assert.Equal(255, previous);
    }

    [Fact]
    public void Plain_glass_makes_only_the_page_colour_see_through()
    {
        using var warp = new WarpPasses();
        Color[,] window = WarpPasses.Filled(Width, Height, Color.White, (x, y) => x == 30 && y == 20 ? Color.FromArgb(250, 250, 250) : null);
        Rgba[,] shown = warp.Process(window, GlassFrame(Glass with { Plain = true }));
        Assert.Equal(new Rgba(0, 0, 0, 0), shown[2, 2]);
        Assert.Equal(new Rgba(250, 250, 250, 255), shown[30, 20]);
    }

    [Fact]
    public void Light_text_turns_a_light_page_dark_before_it_fades()
    {
        using var warp = new WarpPasses();
        Rgba[,] shown = warp.Process(Page(Color.White, Color.Black), GlassFrame(Glass with { TextColor = GlassText.Light }));
        Assert.True(warp.Passes.Light);
        Near(4, shown[2, 2].R);
        Near(38, shown[2, 2].A);
        Assert.True(shown[30, 21].R > 240, $"black text turns light: {shown[30, 21]}");
    }

    [Fact]
    public void The_text_shadow_keeps_the_page_solid_next_to_text_and_nowhere_else()
    {
        using var warp = new WarpPasses();
        Rgba[,] shown = warp.Process(Page(Color.White, Color.Black), GlassFrame(Glass with { Shadow = 1, ShadowWidth = 3 }));
        Assert.True(shown[30, 18].A > 150, $"just above the text: {shown[30, 18]}");
        Near(38, shown[30, 8].A);
    }

    // The shadow skips empty blocks and stops once it is full: on every page pixel it must still be what reading the
    // whole disc around it gives.
    [Fact]
    public void The_text_shadow_is_what_reading_its_whole_reach_gives()
    {
        using var warp = new WarpPasses();
        const int W = 96, H = 80;
        var random = new Random(11);
        Color[,] window = WarpPasses.Filled(W, H, Color.White);
        for (int n = 0; n < 14; n++)
        {
            int x0 = random.Next(W), y0 = random.Next(H), grey = random.Next(3) == 0 ? random.Next(120, 230) : 0;
            for (int i = 0; i < random.Next(2, 9); i++)
                window[Math.Min(W - 1, x0 + i), y0] = Color.FromArgb(grey, grey, grey);
        }
        const float Width = 5, Scale = 1.5f, Background = 0.15f;
        Rgba[,] shown = warp.Process(window, GlassFrame(Glass with { Shadow = 1, ShadowWidth = (int)Width }) with { Scale = Scale });
        float reachWidth = Width * Scale, far = reachWidth + 1;
        int reach = (int)Math.Ceiling(reachWidth);
        static float Smooth(float a, float b, float x) { float t = Math.Clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }
        static float Away(Color c) => MathF.Sqrt(MathF.Pow(1 - c.R / 255f, 2) + MathF.Pow(1 - c.G / 255f, 2) + MathF.Pow(1 - c.B / 255f, 2));
        int checkedPixels = 0;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                if (window[x, y].ToArgb() != Color.White.ToArgb()) continue;
                float halo = 0;
                for (int dy = -reach; dy <= reach; dy++)
                    for (int dx = -reach; dx <= reach; dx++)
                    {
                        Color n = window[Math.Clamp(x + dx, 0, W - 1), Math.Clamp(y + dy, 0, H - 1)];
                        halo = Math.Max(halo, Smooth(0.18f, 0.45f, Away(n)) * Math.Clamp(1 - MathF.Sqrt(dx * dx + dy * dy) / far, 0, 1));
                    }
                float under = Background + (Math.Max(Background, 0.9f) - Background) * Smooth(0, 0.45f, halo);
                Near((int)Math.Round(under * 255), shown[x, y].A, 1);
                checkedPixels++;
            }
        Assert.True(checkedPixels > W * H / 2);
    }

    [Fact]
    public void The_page_is_its_most_common_plain_colour()
    {
        using var warp = new WarpPasses();
        Color blue = Color.FromArgb(30, 60, 200);
        warp.Process(WarpPasses.Filled(Width, Height, blue, (x, y) => x < 16 ? Color.White : null), GlassFrame());
        (float r, float g, float b) = warp.Passes.Page;
        Near(30, (int)Math.Round(r * 255));
        Near(60, (int)Math.Round(g * 255));
        Near(200, (int)Math.Round(b * 255));
    }

    [Fact]
    public void A_picture_shows_through_the_page_and_the_page_colour_around_it()
    {
        using var warp = new WarpPasses();
        warp.Process(Page(Color.White, Color.Black), GlassFrame());
        var picture = warp.Picture(WarpPasses.Filled(4, 4, Color.Red));
        Rgba[,] shown = warp.Combine(picture, new RectangleF(0, 0, 32, Height), tile: false, brightness: 1);
        Rgba inside = shown[10, 2], outside = shown[50, 2], text = shown[30, 21];
        Near(255, inside.R, 2);
        Near(38, inside.G, 2);
        Assert.Equal(255, inside.A);
        Assert.Equal(new Rgba(255, 255, 255, 255), outside);
        Assert.Equal(new Rgba(0, 0, 0, 255), text);

        shown = warp.Combine(picture, new RectangleF(0, 0, 4, 4), tile: true, brightness: 0.5f);
        Near(38 + (int)(0.85 * 0.5 * 255), shown[50, 2].R, 3);
    }

}

// The page colour as the card keeps it from frame to frame (`ContentShaders.Page`).
public sealed class PageColourTests
{
    private static readonly EffectFrame Frame = new(ContentLook.Glass, new ContentLevels(0.15f, 1, Shadow: 0), true, [], 1);

    // A window of 10 by 10 tiles: the first `dark` in reading order dark, the rest white.
    private static Color[,] Tiles(int dark, int light, Color? first = null, Color? rest = null) =>
        WarpPasses.Filled(160, 160, rest ?? Color.White,
            (x, y) => (y / EffectPasses.Tile) * 10 + x / EffectPasses.Tile < dark ? first ?? Color.FromArgb(13, 13, 13) : null);

    private static Color[,] Grey(int level) => WarpPasses.Filled(160, 160, Color.FromArgb(level, level, level));

    [Fact]
    public void The_page_is_the_most_common_plain_colour()
    {
        using var warp = new WarpPasses();
        warp.Process(Tiles(10, 90), Frame);
        Assert.Equal((1f, 1f, 1f), warp.Passes.Page);
        Assert.False(warp.Passes.AlreadyDark);
    }

    // Each pixel's see-through amount follows the page colour: a page about evenly split between two colours made it
    // swap from frame to frame while scrolling.
    [Fact]
    public void A_page_split_about_evenly_keeps_its_colour_until_another_clearly_takes_over()
    {
        using var warp = new WarpPasses();
        warp.Process(Tiles(40, 60), Frame);
        warp.Process(Tiles(55, 45), Frame);
        Assert.Equal((1f, 1f, 1f), warp.Passes.Page);
        warp.Process(Tiles(70, 30), Frame);
        Assert.True(warp.Passes.Page.R < 0.1f, $"The page stayed {warp.Passes.Page}.");
    }

    // Two colours exactly even: the first tile's, as one pass in reading order finds it.
    [Fact]
    public void A_tie_goes_to_the_colour_found_first()
    {
        using var warp = new WarpPasses();
        warp.Process(Tiles(50, 50), Frame);
        Assert.True(warp.Passes.Page.R < 0.1f, $"The page is {warp.Passes.Page}.");
    }

    // Dark leaves an already dark window as it is (the owner, 18 Nov: Dark flipped parts of a dark forum's art).
    [Fact]
    public void A_dark_page_is_already_dark_and_a_mid_grey_one_doesnt_switch_back_and_forth()
    {
        using var warp = new WarpPasses();
        warp.Process(Tiles(90, 10), Frame);
        Assert.True(warp.Passes.AlreadyDark);
        warp.Process(Grey(64), Frame);
        Assert.True(warp.Passes.AlreadyDark);
        warp.Process(Grey(89), Frame);
        Assert.False(warp.Passes.AlreadyDark);
        warp.Process(Grey(64), Frame);
        Assert.False(warp.Passes.AlreadyDark);
    }

    // Light or Dark text flips a page that is the other way round; a mid-grey page must not flip back and forth.
    [Fact]
    public void A_light_page_is_light_and_a_mid_grey_one_doesnt_switch_back_and_forth()
    {
        using var warp = new WarpPasses();
        warp.Process(Tiles(10, 90), Frame);
        Assert.True(warp.Passes.Light);
        warp.Process(Grey(128), Frame);
        Assert.True(warp.Passes.Light);
        warp.Process(Grey(102), Frame);
        Assert.False(warp.Passes.Light);
        warp.Process(Grey(128), Frame);
        Assert.False(warp.Passes.Light);
        warp.Passes.ResetPage();
        Assert.False(warp.Passes.Light);
    }
}

// A view's Picture -> Dark is Dark mode's own formula, on the card and for copies taken from the view.
public sealed class ViewDarkTests
{
    // The renderer compiles these only when a view opens, so a mistake would show first on a real view.
    [Theory]
    [InlineData("VS", "vs_4_0")]
    [InlineData("PS", "ps_4_0")]
    [InlineData("CS", "cs_5_0")]
    [InlineData("CSCubic", "cs_5_0")]
    public void The_view_shaders_compile(string entry, string profile) =>
        Assert.NotEmpty(Vortice.D3DCompiler.Compiler.Compile((profile.StartsWith("cs", StringComparison.Ordinal) ? "#define COMPUTE\n" : "") +
            Pip.PipShaders.Source, entry, "PipShaders", profile).ToArray());

    [Theory]
    [InlineData(25f / 255, 1f, 0f)]
    [InlineData(0.3f, 0.8f, 0f)]
    [InlineData(0.1f, 1f, 1f)]
    public unsafe void A_copy_is_darkened_as_the_card_darkens_the_view(float page, float text, float colors)
    {
        const string Probe = """
            RWStructuredBuffer<float4> io : register(u0);
            cbuffer Levels : register(b0) { float4 levels; };
            [numthreads(64,1,1)]
            void Main(uint3 id : SV_DispatchThreadID) { float3 c = io[id.x].rgb; io[id.x] = float4(Darkened(c, c, levels.x, levels.y, levels.z), 1); }
            """;
        var random = new Random(3);
        var colours = new System.Numerics.Vector4[256];
        for (int i = 0; i < colours.Length; i++)
            colours[i] = new(random.NextSingle(), random.NextSingle(), random.NextSingle(), 1);
        colours[0] = new(1, 1, 1, 1);
        colours[1] = new(0, 0, 0, 1);
        colours[2] = new(1, 0, 0, 1);
        using var warp = new WarpPasses();
        byte[] code = Vortice.D3DCompiler.Compiler.Compile(ContentShaders.Flip + Probe, "Main", "probe", "cs_5_0").ToArray();
        using var shader = warp.Device.CreateComputeShader(code);
        using var levels = warp.Device.CreateBuffer(new Vortice.Direct3D11.BufferDescription(16, Vortice.Direct3D11.BindFlags.ConstantBuffer));
        var values = new System.Numerics.Vector4(page, text, colors, 0);
        warp.Context.UpdateSubresource(in values, levels);
        Vortice.Direct3D11.ID3D11Buffer io;
        fixed (System.Numerics.Vector4* start = colours)
            io = warp.Device.CreateBuffer(new Vortice.Direct3D11.BufferDescription(256 * 16, Vortice.Direct3D11.BindFlags.UnorderedAccess,
                Vortice.Direct3D11.ResourceUsage.Default, Vortice.Direct3D11.CpuAccessFlags.None, Vortice.Direct3D11.ResourceOptionFlags.BufferStructured, 16),
                new Vortice.Direct3D11.SubresourceData((nint)start));
        using (io)
        using (var view = warp.Device.CreateUnorderedAccessView(io))
        using (var staging = warp.Device.CreateBuffer(new Vortice.Direct3D11.BufferDescription(256 * 16, Vortice.Direct3D11.BindFlags.None,
                   Vortice.Direct3D11.ResourceUsage.Staging, Vortice.Direct3D11.CpuAccessFlags.Read, Vortice.Direct3D11.ResourceOptionFlags.BufferStructured, 16)))
        {
            warp.Context.CSSetShader(shader);
            warp.Context.CSSetConstantBuffer(0, levels);
            warp.Context.CSSetUnorderedAccessView(0, view);
            warp.Context.Dispatch(4, 1, 1);
            warp.Context.CSSetUnorderedAccessView(0, null);
            warp.Context.CopyResource(staging, io);
            var map = warp.Context.Map(staging, 0, Vortice.Direct3D11.MapMode.Read);
            try
            {
                var shown = (System.Numerics.Vector4*)map.DataPointer;
                var look = new Pip.ViewLook(Dark: true, DarkPage: page, DarkText: text, DarkColors: colors);
                for (int i = 0; i < colours.Length; i++)
                {
                    var c = new System.Numerics.Vector3(colours[i].X, colours[i].Y, colours[i].Z);
                    System.Numerics.Vector3 copy = look.Apply(c);
                    var card = new System.Numerics.Vector3(shown[i].X, shown[i].Y, shown[i].Z);
                    Assert.True((copy - card).Length() < 0.002f, $"{c}: copy {copy}, card {card}");
                }
            }
            finally { warp.Context.Unmap(staging, 0); }
        }
    }
}
