using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Vortice;
using WinScreen.Settings;
using Size = System.Drawing.Size;

namespace WinScreen.Pip;

// The one blur every cover has: views, windows and the screen, in the look Settings sets. At its default strength, text
// of any size under it can't be read (CoverBlurTests reads it back with Windows' text recognition), the same at any
// display scaling.
internal sealed class CoverBlur : IDisposable
{

    private const string Source = """
        Texture2D<float4> coverSource : register(t0);
        SamplerState coverSampler : register(s0);
        // from.xy: the source's point at the target's (0,0); from.zw: the source's size. level.x: the mip level a step
        // reads; level.y: 1 makes the result solid (a captured window), 0 keeps the source's alpha (a drawn effect);
        // level.z: 1 copies the source unblurred and solid, as the looks draw a window. tint: a colour (premultiplied by
        // nothing) and how much of it is mixed in.
        cbuffer CoverGeometry : register(b0) { float4 coverFrom; float4 coverLevel; float4 coverTint; };
        float4 CoverVS(uint id : SV_VertexID) : SV_Position {
            float2 p = float2((id << 1) & 2, id & 2);
            return float4(p * float2(2,-2) + float2(-1,1),0,1);
        }
        float4 CoverPS(float4 position : SV_Position) : SV_Target {
            float2 uv = (position.xy + coverFrom.xy) / coverFrom.zw;
            if (coverLevel.z == 1) return float4(coverSource.SampleLevel(coverSampler, uv, 0).rgb, 1);
            float level = coverLevel.x;
            float2 step = exp2(level) / coverFrom.zw;
            float4 sum = 0;
            float total = 0;
            [unroll] for (int y = -2; y <= 2; y++)
                [unroll] for (int x = -2; x <= 2; x++) {
                    float w = (3 - abs(x)) * (3 - abs(y));
                    sum += coverSource.SampleLevel(coverSampler, uv + float2(x, y) * step, level) * w;
                    total += w;
                }
            float4 c = lerp(sum / total, coverSource.SampleLevel(coverSampler, uv, level + 2), 0.35);
            if (coverLevel.y == 1) c.a = 1;
            c.rgb = lerp(c.rgb, coverTint.rgb * c.a, coverTint.a);
            return c;
        }
        """;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> Compiled = new(StringComparer.Ordinal);

    private static byte[] Compile(string entry, string profile)
    {
        D3D11Renderer.EnsureCompiler();
        return Compiled.GetOrAdd(entry, _ => Compiler.Compile(Source, entry, "CoverBlur", profile).ToArray());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Geometry
    {
        public System.Numerics.Vector4 From, Level, Tint;
    }

    private readonly ID3D11Device _device;
    private readonly ID3D11VertexShader _vertex;
    private readonly ID3D11PixelShader _pixel;
    private readonly ID3D11SamplerState _sampler;
    private readonly ID3D11Buffer _constants;
    private readonly ID3D11RasterizerState _clipped;
    private ID3D11Texture2D? _levels;
    private ID3D11ShaderResourceView? _levelsView;
    private Format _format;
    private Size _size;
    private int _levelCount;

    internal CoverBlur(ID3D11Device device)
    {
        _device = device;
        try
        {
            _vertex = device.CreateVertexShader(Compile("CoverVS", "vs_4_0"));
            _pixel = device.CreatePixelShader(Compile("CoverPS", "ps_4_0"));
            _sampler = device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear,
                TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp));
            _constants = device.CreateBuffer(new BufferDescription((uint)Marshal.SizeOf<Geometry>(), BindFlags.ConstantBuffer, ResourceUsage.Default));
            _clipped = device.CreateRasterizerState(new RasterizerDescription(CullMode.None, Vortice.Direct3D11.FillMode.Solid) { ScissorEnable = true });
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // The mip level one step reads for a picture at this scale (the window's DPI over 96).
    internal static float StepLevel(float scale, CoverLook look) => Math.Clamp(MathF.Log2(look.Step(scale)), 1, 7);

    // Draws the blur of source over each part of target. source's (0,0) is at from in target's pixels' terms: a part at
    // (x, y) in target reads source around (x + from.X, y + from.Y). The source is copied first, so it can be target.
    internal void Draw(ID3D11DeviceContext context, ID3D11Texture2D source, Size size, ID3D11RenderTargetView target, Size targetSize,
        IReadOnlyList<Rectangle> parts, Point from, float scale, bool solid, CoverLook look)
    {
        var inside = new List<RawRect>(parts.Count);
        var whole = new Rectangle(Point.Empty, targetSize);
        foreach (Rectangle part in parts)
        {
            Rectangle clipped = Rectangle.Intersect(part, whole);
            if (clipped.Width > 0 && clipped.Height > 0) inside.Add(new RawRect(clipped.Left, clipped.Top, clipped.Right, clipped.Bottom));
        }
        if (inside.Count == 0 || size.Width <= 0 || size.Height <= 0) return;
        Format format = source.Description.Format;
        if (_levels is null || _size != size || _format != format)
        {
            _levelsView?.Dispose(); _levelsView = null;
            _levels?.Dispose(); _levels = null;
            _levelCount = 1 + (int)Math.Floor(Math.Log2(Math.Max(size.Width, size.Height)));
            _levels = _device.CreateTexture2D(new Texture2DDescription(format, (uint)size.Width, (uint)size.Height, 1, 0,
                BindFlags.ShaderResource | BindFlags.RenderTarget, ResourceUsage.Default, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.GenerateMips));
            _levelsView = _device.CreateShaderResourceView(_levels);
            _size = size;
            _format = format;
        }
        context.CopySubresourceRegion(_levels, 0, 0, 0, 0, source, 0, new Box(0, 0, 0, size.Width, size.Height, 1));
        context.GenerateMips(_levelsView!);
        float level = Math.Min(StepLevel(scale, look), Math.Max(0, _levelCount - 3));
        var geometry = new Geometry
        {
            From = new(from.X, from.Y, size.Width, size.Height),
            Level = new(level, solid ? 1 : 0, 0, 0),
            Tint = new(look.Tint.R / 255f, look.Tint.G / 255f, look.Tint.B / 255f, look.TintAmount),
        };
        Run(context, geometry, _levelsView!, target, targetSize, inside);
    }

    // The source as it is, over the whole target, for a window drawn again by its cover's overlay.
    internal void Copy(ID3D11DeviceContext context, ID3D11ShaderResourceView source, Size size, ID3D11RenderTargetView target, Size targetSize)
    {
        if (size.Width <= 0 || size.Height <= 0) return;
        var geometry = new Geometry { From = new(0, 0, size.Width, size.Height), Level = new(0, 0, 1, 0) };
        Run(context, geometry, source, target, targetSize, [new RawRect(0, 0, targetSize.Width, targetSize.Height)]);
    }

    private void Run(ID3D11DeviceContext context, Geometry geometry, ID3D11ShaderResourceView source, ID3D11RenderTargetView target, Size targetSize,
        List<RawRect> inside)
    {
        context.UpdateSubresource(in geometry, _constants);
        context.OMSetRenderTargets(target);
        context.RSSetViewport(new Viewport(0, 0, targetSize.Width, targetSize.Height));
        context.RSSetState(_clipped);
        context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        context.VSSetShader(_vertex);
        context.PSSetShader(_pixel);
        context.PSSetConstantBuffer(0, _constants);
        context.PSSetShaderResource(0, source);
        context.PSSetSampler(0, _sampler);
        foreach (RawRect part in inside)
        {
            context.RSSetScissorRect(part);
            context.Draw(3, 0);
        }
        context.PSSetShaderResource(0, null!);
        context.RSSetState(null);
        context.OMSetRenderTargets(0, Array.Empty<ID3D11RenderTargetView>(), null);
    }

    // The same blur on the processor, for a picture made without the graphics card. parts are in picture's pixels.
    internal static void Blur(Bitmap picture, IEnumerable<Rectangle> parts, float scale, CoverLook look)
    {
        Rectangle[] inside = [.. parts.Select(part => Rectangle.Intersect(part, new Rectangle(Point.Empty, picture.Size))).Where(part => !part.IsEmpty)];
        if (inside.Length == 0) return;
        BitmapData data = picture.LockBits(new Rectangle(Point.Empty, picture.Size), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride / 4;
            int[] pixels = new int[stride * picture.Height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            foreach (Rectangle part in inside) CoverPixels.Blur(pixels, picture.Width, picture.Height, stride, part, scale, look);
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        }
        finally { picture.UnlockBits(data); }
    }

    public void Dispose()
    {
        _levelsView?.Dispose();
        _levels?.Dispose();
        _clipped?.Dispose();
        _constants?.Dispose();
        _sampler?.Dispose();
        _pixel?.Dispose();
        _vertex?.Dispose();
    }
}
