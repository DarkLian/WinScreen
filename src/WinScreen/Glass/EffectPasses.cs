using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace WinScreen.Glass;

// What one frame is drawn with. Kept areas are in the window's pixels, already clipped to it.
internal readonly record struct EffectFrame(ContentLook Look, ContentLevels Levels, bool LeaveAlreadyDark, IReadOnlyList<Rectangle> Kept, float Scale);

// The compute passes Dark and Glass draw with, on a device the caller owns and uses from one thread.
internal sealed unsafe class EffectPasses : IDisposable
{
    public const int MostAreas = 8;
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly ID3D11ComputeShader _stats, _composite, _backdrop;
    private readonly ID3D11Buffer _options, _place;
    private readonly ID3D11SamplerState _edge, _repeat;
    private readonly PageReader _page = new();
    private ID3D11Texture2D? _tiles, _staging, _output;
    private ID3D11UnorderedAccessView? _tilesView, _outputView;
    private ID3D11ShaderResourceView? _outputRead;
    private TileStats[] _tileStats = [];

    public EffectPasses(ID3D11Device device, ID3D11DeviceContext context)
    {
        _device = device;
        _context = context;
        _stats = device.CreateComputeShader(StatsCode.Value);
        _composite = device.CreateComputeShader(CompositeCode.Value);
        _backdrop = device.CreateComputeShader(BackdropCode.Value);
        _options = device.CreateBuffer(new BufferDescription((uint)sizeof(Options), BindFlags.ConstantBuffer, ResourceUsage.Default));
        _place = device.CreateBuffer(new BufferDescription((uint)sizeof(Place), BindFlags.ConstantBuffer, ResourceUsage.Default));
        _edge = device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp));
        _repeat = device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Wrap));
    }

    public Size Size { get; private set; }

    public ID3D11Texture2D Output => _output ?? throw new InvalidOperationException();

    public ID3D11ShaderResourceView OutputRead => _outputRead ?? throw new InvalidOperationException();

    public (float R, float G, float B) Page => _page.Page;

    public bool AlreadyDark => _page.AlreadyDark;

    public bool Light => _page.Light;

    public void Resize(Size size)
    {
        if (size == Size && _output is not null) return;
        DisposeSized();
        Size = size;
        int columns = size.Width / PageReader.Tile, rows = size.Height / PageReader.Tile;
        _tiles = _device.CreateTexture2D(new Texture2DDescription(Format.R16G16B16A16_Float, (uint)Math.Max(1, columns), (uint)Math.Max(1, rows), 1, 1, BindFlags.UnorderedAccess));
        _tilesView = _device.CreateUnorderedAccessView(_tiles);
        _staging = _device.CreateTexture2D(new Texture2DDescription(Format.R16G16B16A16_Float, (uint)Math.Max(1, columns), (uint)Math.Max(1, rows), 1, 1, BindFlags.None,
            ResourceUsage.Staging, CpuAccessFlags.Read));
        _output = _device.CreateTexture2D(new Texture2DDescription(Format.R8G8B8A8_UNorm, (uint)size.Width, (uint)size.Height, 1, 1,
            BindFlags.UnorderedAccess | BindFlags.ShaderResource));
        _outputView = _device.CreateUnorderedAccessView(_output);
        _outputRead = _device.CreateShaderResourceView(_output);
        _page.Reset();
    }

    public void ResetPage() => _page.Reset();

    public void Process(ID3D11ShaderResourceView source, EffectFrame frame)
    {
        int columns = Size.Width / PageReader.Tile, rows = Size.Height / PageReader.Tile;
        _context.CSSetShader(_stats);
        _context.CSSetShaderResource(0, source);
        _context.CSSetUnorderedAccessView(0, _tilesView);
        _context.Dispatch((uint)columns, (uint)rows, 1);
        _context.CSSetUnorderedAccessView(0, null);
        _context.CSSetShaderResource(0, null);
        // This frame's own page colour. A still window sends a single frame, so it can't lag behind. The statistics
        // are small and take well under a millisecond, so waiting for them is cheap.
        _context.CopyResource(_staging, _tiles);
        ReadPage(columns, rows);

        (float pr, float pg, float pb) = _page.Page;
        ContentLevels levels = frame.Levels;
        bool dark = frame.Look == ContentLook.Dark;
        var options = new Options
        {
            Background = dark ? levels.DarkPage : levels.Background, Text = dark ? levels.DarkText : levels.Text,
            FadeRange = dark ? levels.DarkColors : levels.FadeRange, Shadow = dark || levels.Plain ? 0 : levels.Shadow,
            Mode = dark ? 2 : levels.Plain ? 1 : 0, AlreadyDark = frame.LeaveAlreadyDark && _page.AlreadyDark ? 1 : 0,
            PageR = pr, PageG = pg, PageB = pb, Flip = Flips(frame.Look, levels) ? 1 : 0,
            ShadowWidth = levels.ShadowWidth * frame.Scale,
        };
        int count = 0;
        foreach (Rectangle place in frame.Kept)
        {
            if (count == MostAreas) break;
            if (place.IsEmpty) continue;
            options.Areas[count * 4] = place.Left;
            options.Areas[count * 4 + 1] = place.Top;
            options.Areas[count * 4 + 2] = place.Right;
            options.Areas[count * 4 + 3] = place.Bottom;
            count++;
        }
        options.KeptCount = count;
        _context.UpdateSubresource(in options, _options);
        _context.CSSetConstantBuffer(0, _options);
        _context.CSSetShaderResource(0, source);
        _context.CSSetShader(_composite);
        _context.CSSetUnorderedAccessView(0, _outputView);
        _context.Dispatch((uint)(Size.Width + 15) / 16, (uint)(Size.Height + 15) / 16, 1);
        _context.CSSetUnorderedAccessView(0, null);
        _context.CSSetShaderResource(0, null);
    }

    // The window as drawn, over a picture placed at place (window pixels); outside it, the page colour.
    public void Combine(ID3D11ShaderResourceView picture, RectangleF place, bool tile, float detail, float brightness, bool flip,
        ID3D11UnorderedAccessView target)
    {
        (float pr, float pg, float pb) = _page.Page;
        var where = new Place
        {
            X = place.X, Y = place.Y, Width = place.Width, Height = place.Height,
            Tile = tile ? 1 : 0, Detail = detail, Brightness = brightness,
            PageR = pr, PageG = pg, PageB = pb, Flip = flip ? 1 : 0,
        };
        _context.UpdateSubresource(in where, _place);
        _context.CSSetShader(_backdrop);
        _context.CSSetConstantBuffer(0, _place);
        _context.CSSetShaderResource(0, _outputRead);
        _context.CSSetShaderResource(1, picture);
        _context.CSSetSampler(0, _edge);
        _context.CSSetSampler(1, _repeat);
        _context.CSSetUnorderedAccessView(0, target);
        _context.Dispatch((uint)(Size.Width + 15) / 16, (uint)(Size.Height + 15) / 16, 1);
        _context.CSSetUnorderedAccessView(0, null);
        _context.CSSetShaderResource(0, null);
        _context.CSSetShaderResource(1, null);
    }

    public bool Flips(ContentLook look, ContentLevels levels) => look == ContentLook.Glass && !levels.Plain && levels.TextColor switch
    {
        GlassText.Light => _page.Light,
        GlassText.Dark => !_page.Light,
        _ => false,
    };

    private void ReadPage(int columns, int rows)
    {
        MappedSubresource map = _context.Map(_staging!, 0, MapMode.Read);
        // Reused: at 1440p a frame's tiles are about 300 KB, a large-object allocation every frame otherwise.
        if (_tileStats.Length < columns * rows) _tileStats = new TileStats[columns * rows];
        TileStats[] stats = _tileStats;
        try
        {
            for (int y = 0; y < rows; y++)
            {
                var row = (Half*)((byte*)map.DataPointer + y * map.RowPitch);
                for (int x = 0; x < columns; x++)
                {
                    float a = (float)row[x * 4 + 3];
                    bool busy = a >= 1.5f;
                    stats[y * columns + x] = new TileStats((float)row[x * 4], (float)row[x * 4 + 1], (float)row[x * 4 + 2], busy ? a - 2 : a, busy);
                }
            }
        }
        finally
        {
            _context.Unmap(_staging!, 0);
        }

        _page.Read(stats.AsSpan(0, columns * rows));
    }

    // Compiled once a run, not once a window: the code doesn't depend on the device.
    private static readonly Lazy<byte[]> StatsCode = new(() => Compiled(ContentShaders.Stats, "Stats", "stats")),
        CompositeCode = new(() => Compiled(ContentShaders.Composite, "Composite", "composite")),
        BackdropCode = new(() => Compiled(ContentShaders.Backdrop, "Backdrop", "backdrop"));

    private static byte[] Compiled(string source, string entry, string name)
    {
        // d3dcompiler_47 from System32 only, never one beside the program.
        Pip.D3D11Renderer.EnsureCompiler();
        return Compiler.Compile(source, entry, name, "cs_5_0").ToArray();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Place
    {
        public float X, Y, Width, Height;
        public float Tile, Detail, Brightness, Unused2;
        public float PageR, PageG, PageB, Flip;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Options
    {
        public float Background, Text, FadeRange, Shadow;
        public float Mode, AlreadyDark, KeptCount, ShadowWidth;
        public float PageR, PageG, PageB, Flip;
        public fixed float Areas[MostAreas * 4];
    }

    private void DisposeSized()
    {
        _tilesView?.Dispose();
        _tiles?.Dispose();
        _staging?.Dispose();
        _outputView?.Dispose();
        _outputRead?.Dispose();
        _output?.Dispose();
        (_tilesView, _tiles, _staging, _outputView, _outputRead, _output) = (null, null, null, null, null, null);
        Size = Size.Empty;
    }

    public void Dispose()
    {
        DisposeSized();
        _options.Dispose();
        _place.Dispose();
        _edge.Dispose();
        _repeat.Dispose();
        _stats.Dispose();
        _composite.Dispose();
        _backdrop.Dispose();
    }
}
