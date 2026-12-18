using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace WinScreen.Glass;

// What one frame is drawn with. Kept areas are in the window's pixels, already clipped to it.
// Used: the part of the picture the window shows, when it is cropped; what was cut away captures black.
internal readonly record struct EffectFrame(ContentLook Look, ContentLevels Levels, bool LeaveAlreadyDark, IReadOnlyList<Rectangle> Kept, float Scale,
    Rectangle? Used = null);

// The compute passes Dark and Glass draw with, on a device the caller owns and uses from one thread.
internal sealed unsafe class EffectPasses : IDisposable
{
    public const int MostAreas = 8;
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    public const int Tile = 16;
    private readonly ID3D11ComputeShader _stats, _page, _edges, _composite, _backdrop;
    private readonly ID3D11Buffer _options, _place, _grid, _counts, _state, _stateStaging;
    private readonly ID3D11UnorderedAccessView _countsView, _stateView;
    private readonly ID3D11ShaderResourceView _stateRead;
    private readonly ID3D11SamplerState _edge, _repeat;
    private ID3D11Texture2D? _tiles, _output, _edgeMap, _blocks;
    private ID3D11UnorderedAccessView? _tilesView, _outputView, _edgeView, _blocksView;
    private ID3D11ShaderResourceView? _tilesRead, _outputRead, _edgeRead, _blocksRead;

    public EffectPasses(ID3D11Device device, ID3D11DeviceContext context)
    {
        _device = device;
        _context = context;
        _stats = device.CreateComputeShader(StatsCode.Value);
        _page = device.CreateComputeShader(PageCode.Value);
        _edges = device.CreateComputeShader(EdgesCode.Value);
        _composite = device.CreateComputeShader(CompositeCode.Value);
        _backdrop = device.CreateComputeShader(BackdropCode.Value);
        _options = device.CreateBuffer(new BufferDescription((uint)sizeof(Options), BindFlags.ConstantBuffer, ResourceUsage.Default));
        _place = device.CreateBuffer(new BufferDescription((uint)sizeof(Place), BindFlags.ConstantBuffer, ResourceUsage.Default));
        _grid = device.CreateBuffer(new BufferDescription((uint)sizeof(Grid), BindFlags.ConstantBuffer, ResourceUsage.Default));
        // A count and a first tile for each of the 32768 colour keys.
        _counts = device.CreateBuffer(new BufferDescription(2 * 32768 * 4, BindFlags.UnorderedAccess, ResourceUsage.Default,
            CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, 4));
        _countsView = device.CreateUnorderedAccessView(_counts);
        _state = device.CreateBuffer(new BufferDescription((uint)sizeof(PageState), BindFlags.UnorderedAccess | BindFlags.ShaderResource,
            ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, (uint)sizeof(PageState)));
        _stateView = device.CreateUnorderedAccessView(_state);
        _stateRead = device.CreateShaderResourceView(_state);
        _stateStaging = device.CreateBuffer(new BufferDescription((uint)sizeof(PageState), BindFlags.None, ResourceUsage.Staging,
            CpuAccessFlags.Read, ResourceOptionFlags.BufferStructured, (uint)sizeof(PageState)));
        ResetPage();
        _edge = device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp));
        _repeat = device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Wrap));
    }

    public Size Size { get; private set; }

    public ID3D11Texture2D Output => _output ?? throw new InvalidOperationException();

    public ID3D11ShaderResourceView OutputRead => _outputRead ?? throw new InvalidOperationException();

    // Read back from the card, waiting for it: for tests and the rare frame that needs it, never once a frame.
    public (float R, float G, float B) Page
    {
        get
        {
            PageState state = ReadState();
            return (state.R, state.G, state.B);
        }
    }

    public bool AlreadyDark => ReadState().AlreadyDark != 0;

    public bool Light => ReadState().Light != 0;

    public void Resize(Size size)
    {
        if (size == Size && _output is not null) return;
        DisposeSized();
        Size = size;
        (int columns, int rows) = Tiles(size);
        _tiles = _device.CreateTexture2D(new Texture2DDescription(Format.R16G16B16A16_Float, (uint)columns, (uint)rows, 1, 1,
            BindFlags.UnorderedAccess | BindFlags.ShaderResource));
        _tilesView = _device.CreateUnorderedAccessView(_tiles);
        _tilesRead = _device.CreateShaderResourceView(_tiles);
        _output = _device.CreateTexture2D(new Texture2DDescription(Format.R8G8B8A8_UNorm, (uint)size.Width, (uint)size.Height, 1, 1,
            BindFlags.UnorderedAccess | BindFlags.ShaderResource));
        _outputView = _device.CreateUnorderedAccessView(_output);
        _outputRead = _device.CreateShaderResourceView(_output);
        ResetPage();
    }

    private static (int Columns, int Rows) Tiles(Size size) => (Math.Max(1, size.Width / Tile), Math.Max(1, size.Height / Tile));

    // The tiles wholly inside the part used, which the page is judged from; a part narrower than a tile counts the tiles it
    // touches. End exclusive.
    internal static (int Left, int Top, int Right, int Bottom) UsedTiles(Rectangle? used, int columns, int rows)
    {
        if (used is not { } part || part.Width <= 0 || part.Height <= 0) return (0, 0, columns, rows);
        (int left, int right) = Span(part.Left, part.Right, columns);
        (int top, int bottom) = Span(part.Top, part.Bottom, rows);
        return right > left && bottom > top ? (left, top, right, bottom) : (0, 0, columns, rows);

        static (int Start, int End) Span(int from, int to, int count)
        {
            int start = Math.Clamp((Math.Max(0, from) + Tile - 1) / Tile, 0, count), end = Math.Clamp(Math.Max(0, to) / Tile, 0, count);
            if (end > start) return (start, end);
            return (Math.Clamp(Math.Max(0, from) / Tile, 0, count), Math.Clamp((Math.Max(0, to) + Tile - 1) / Tile, 0, count));
        }
    }

    public void ResetPage()
    {
        var none = default(PageState);
        _context.UpdateSubresource(in none, _state);
    }

    public void Process(ID3D11ShaderResourceView source, EffectFrame frame)
    {
        (int columns, int rows) = Tiles(Size);
        _context.CSSetShader(_stats);
        _context.CSSetShaderResource(0, source);
        _context.CSSetUnorderedAccessView(0, _tilesView);
        _context.Dispatch((uint)(Size.Width / Tile), (uint)(Size.Height / Tile), 1);
        _context.CSSetUnorderedAccessView(0, null);

        (int left, int top, int right, int bottom) = UsedTiles(frame.Used, columns, rows);
        var grid = new Grid { Columns = (uint)columns, Rows = (uint)rows, Left = (uint)left, Top = (uint)top, Right = (uint)right, Bottom = (uint)bottom };
        _context.UpdateSubresource(in grid, _grid);
        _context.CSSetShader(_page);
        _context.CSSetConstantBuffer(0, _grid);
        _context.CSSetShaderResource(0, _tilesRead);
        _context.CSSetUnorderedAccessView(0, _countsView);
        _context.CSSetUnorderedAccessView(1, _stateView);
        _context.Dispatch(1, 1, 1);
        _context.CSSetUnorderedAccessView(0, null);
        _context.CSSetUnorderedAccessView(1, null);

        ContentLevels levels = frame.Levels;
        bool dark = frame.Look == ContentLook.Dark;
        float shadow = dark || levels.Plain ? 0 : levels.Shadow;
        bool halo = shadow > 0 && levels.Background < 0.9f;
        if (halo)
        {
            MakeEdgeMaps();
            _context.CSSetShader(_edges);
            _context.CSSetShaderResource(0, source);
            _context.CSSetShaderResource(1, _stateRead);
            _context.CSSetUnorderedAccessView(0, _edgeView);
            _context.CSSetUnorderedAccessView(1, _blocksView);
            _context.Dispatch((uint)(Size.Width + 15) / 16, (uint)(Size.Height + 15) / 16, 1);
            _context.CSSetUnorderedAccessView(0, null);
            _context.CSSetUnorderedAccessView(1, null);
        }

        var options = new Options
        {
            Background = dark ? levels.DarkPage : levels.Background, Text = dark ? levels.DarkText : levels.Text,
            FadeRange = dark ? levels.DarkColors : levels.FadeRange, Shadow = halo ? shadow : 0,
            Mode = dark ? 2 : levels.Plain ? 1 : 0, LeaveAlreadyDark = frame.LeaveAlreadyDark ? 1 : 0,
            TextColor = TextColorOf(frame.Look, levels),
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
        _context.CSSetShaderResource(1, _stateRead);
        _context.CSSetShaderResource(2, halo ? _edgeRead : null);
        _context.CSSetShaderResource(3, halo ? _blocksRead : null);
        _context.CSSetShader(_composite);
        _context.CSSetUnorderedAccessView(0, _outputView);
        _context.Dispatch((uint)(Size.Width + 15) / 16, (uint)(Size.Height + 15) / 16, 1);
        _context.CSSetUnorderedAccessView(0, null);
        _context.CSSetShaderResource(0, null);
        _context.CSSetShaderResource(1, null);
        _context.CSSetShaderResource(2, null);
        _context.CSSetShaderResource(3, null);
    }

    // Only for a window that has drawn with a text shadow: at 4K they are 8 MB.
    private void MakeEdgeMaps()
    {
        if (_edgeMap is not null) return;
        _edgeMap = _device.CreateTexture2D(new Texture2DDescription(Format.R8_UNorm, (uint)Size.Width, (uint)Size.Height, 1, 1,
            BindFlags.UnorderedAccess | BindFlags.ShaderResource));
        _edgeView = _device.CreateUnorderedAccessView(_edgeMap);
        _edgeRead = _device.CreateShaderResourceView(_edgeMap);
        _blocks = _device.CreateTexture2D(new Texture2DDescription(Format.R8_UNorm, (uint)(Size.Width + 7) / 8, (uint)(Size.Height + 7) / 8, 1, 1,
            BindFlags.UnorderedAccess | BindFlags.ShaderResource));
        _blocksView = _device.CreateUnorderedAccessView(_blocks);
        _blocksRead = _device.CreateShaderResourceView(_blocks);
    }

    // The window as drawn, over a picture placed at place (window pixels); outside it, the page colour.
    public void Combine(ID3D11ShaderResourceView picture, RectangleF place, bool tile, float detail, float brightness, int textColor,
        ID3D11UnorderedAccessView target)
    {
        var where = new Place
        {
            X = place.X, Y = place.Y, Width = place.Width, Height = place.Height,
            Tile = tile ? 1 : 0, Detail = detail, Brightness = brightness, TextColor = textColor,
        };
        _context.UpdateSubresource(in where, _place);
        _context.CSSetShader(_backdrop);
        _context.CSSetConstantBuffer(0, _place);
        _context.CSSetShaderResource(0, _outputRead);
        _context.CSSetShaderResource(1, picture);
        _context.CSSetShaderResource(2, _stateRead);
        _context.CSSetSampler(0, _edge);
        _context.CSSetSampler(1, _repeat);
        _context.CSSetUnorderedAccessView(0, target);
        _context.Dispatch((uint)(Size.Width + 15) / 16, (uint)(Size.Height + 15) / 16, 1);
        _context.CSSetUnorderedAccessView(0, null);
        _context.CSSetShaderResource(0, null);
        _context.CSSetShaderResource(1, null);
        _context.CSSetShaderResource(2, null);
    }

    // Light or Dark text, which flips the page when it is light or dark; never for Dark mode or plain Glass.
    public static int TextColorOf(ContentLook look, ContentLevels levels) =>
        look == ContentLook.Glass && !levels.Plain ? (int)levels.TextColor : 0;

    private PageState ReadState()
    {
        _context.CopyResource(_stateStaging, _state);
        MappedSubresource map = _context.Map(_stateStaging, 0, MapMode.Read);
        try { return *(PageState*)map.DataPointer; }
        finally { _context.Unmap(_stateStaging, 0); }
    }

    // Compiled once a run, not once a window: the code doesn't depend on the device.
    private static readonly Lazy<byte[]> StatsCode = new(() => Compiled(ContentShaders.Stats, "Stats", "stats")),
        CompositeCode = new(() => Compiled(ContentShaders.Composite, "Composite", "composite")),
        BackdropCode = new(() => Compiled(ContentShaders.Backdrop, "Backdrop", "backdrop")),
        PageCode = new(() => Compiled(ContentShaders.Page, "Page", "page")),
        EdgesCode = new(() => Compiled(ContentShaders.Edges, "Edges", "edges"));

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
        public float Tile, Detail, Brightness, Unused;
        public float TextColor, Unused2, Unused3, Unused4;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Grid
    {
        public uint Columns, Rows, Unused, Unused2, Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PageState
    {
        public float R, G, B, Known;
        public uint Key, AlreadyDark, Light, Kept;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Options
    {
        public float Background, Text, FadeRange, Shadow;
        public float Mode, LeaveAlreadyDark, KeptCount, ShadowWidth;
        public float TextColor, Unused, Unused2, Unused3;
        public fixed float Areas[MostAreas * 4];
    }

    private void DisposeSized()
    {
        foreach (IDisposable? item in new IDisposable?[] { _tilesView, _tilesRead, _tiles, _edgeView, _edgeRead, _edgeMap, _blocksView, _blocksRead, _blocks,
                     _outputView, _outputRead, _output })
            item?.Dispose();
        (_tilesView, _tilesRead, _tiles, _outputView, _outputRead, _output) = (null, null, null, null, null, null);
        (_edgeView, _edgeRead, _edgeMap, _blocksView, _blocksRead, _blocks) = (null, null, null, null, null, null);
        Size = Size.Empty;
    }

    public void Dispose()
    {
        DisposeSized();
        _options.Dispose();
        _place.Dispose();
        _grid.Dispose();
        _countsView.Dispose();
        _counts.Dispose();
        _stateView.Dispose();
        _stateRead.Dispose();
        _state.Dispose();
        _stateStaging.Dispose();
        _page.Dispose();
        _edges.Dispose();
        _edge.Dispose();
        _repeat.Dispose();
        _stats.Dispose();
        _composite.Dispose();
        _backdrop.Dispose();
    }
}
