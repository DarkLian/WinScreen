using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using WinScreen.Glass;
using static Vortice.Direct3D11.D3D11;

namespace WinScreen.Tests.Support;

/// <summary>
/// Dark's and Glass's compute passes on Windows' software renderer (WARP), so what the shaders compute can be checked in
/// a logic run, in the VM and in CI, which have no graphics card. WinScreen itself refuses WARP for its effects.
/// </summary>
internal sealed unsafe class WarpPasses : IDisposable
{
    public readonly ID3D11Device Device;
    public readonly ID3D11DeviceContext Context;
    public readonly EffectPasses Passes;
    private readonly List<IDisposable> _made = [];

    public WarpPasses()
    {
        D3D11CreateDevice(null, DriverType.Warp, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_0],
            out ID3D11Device? device, out _, out ID3D11DeviceContext? context).CheckError();
        Device = device!;
        Context = context!;
        Passes = new EffectPasses(Device, Context);
    }

    /// <summary>A picture as the capture hands it in (B8G8R8A8), from a colour per pixel.</summary>
    public ID3D11ShaderResourceView Picture(Color[,] pixels, bool mips = false)
    {
        int width = pixels.GetLength(0), height = pixels.GetLength(1);
        var data = new uint[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                data[y * width + x] = (uint)pixels[x, y].ToArgb();
        ID3D11Texture2D texture;
        fixed (uint* start = data)
            texture = Device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.ShaderResource),
                [new SubresourceData((nint)start, (uint)width * 4)]);
        ID3D11ShaderResourceView view = Device.CreateShaderResourceView(texture);
        _made.Add(view);
        _made.Add(texture);
        return view;
    }

    public static Color[,] Filled(int width, int height, Color color, Func<int, int, Color?>? at = null)
    {
        var pixels = new Color[width, height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                pixels[x, y] = at?.Invoke(x, y) ?? color;
        return pixels;
    }

    /// <summary>The window as Dark or Glass draws it: premultiplied red, green, blue and alpha per pixel.</summary>
    public Rgba[,] Process(Color[,] window, EffectFrame frame)
    {
        ID3D11ShaderResourceView source = Picture(window);
        Passes.Resize(new Size(window.GetLength(0), window.GetLength(1)));
        Passes.Process(source, frame);
        return Read(Passes.Output);
    }

    /// <summary>The last processed window over a picture, as Present does it.</summary>
    public Rgba[,] Combine(ID3D11ShaderResourceView picture, RectangleF place, bool tile, float brightness, int textColor = 0)
    {
        Size size = Passes.Size;
        using ID3D11Texture2D final = Device.CreateTexture2D(new Texture2DDescription(Format.R8G8B8A8_UNorm, (uint)size.Width, (uint)size.Height, 1, 1,
            BindFlags.UnorderedAccess));
        using ID3D11UnorderedAccessView view = Device.CreateUnorderedAccessView(final);
        Passes.Combine(picture, place, tile, 0, brightness, textColor, view);
        return Read(final);
    }

    public Rgba[,] Read(ID3D11Texture2D texture)
    {
        Texture2DDescription description = texture.Description;
        using ID3D11Texture2D staging = Device.CreateTexture2D(new Texture2DDescription(description.Format, description.Width, description.Height, 1, 1,
            BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
        Context.CopyResource(staging, texture);
        MappedSubresource map = Context.Map(staging, 0, MapMode.Read);
        try
        {
            var result = new Rgba[description.Width, description.Height];
            for (int y = 0; y < description.Height; y++)
            {
                byte* row = (byte*)map.DataPointer + y * map.RowPitch;
                for (int x = 0; x < description.Width; x++)
                    result[x, y] = new Rgba(row[x * 4], row[x * 4 + 1], row[x * 4 + 2], row[x * 4 + 3]);
            }
            return result;
        }
        finally
        {
            Context.Unmap(staging, 0);
        }
    }

    public void Dispose()
    {
        Passes.Dispose();
        foreach (IDisposable made in _made) made.Dispose();
        Context.ClearState();
        Context.Dispose();
        Device.Dispose();
    }
}

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct Rgba(byte R, byte G, byte B, byte A)
{
    public override string ToString() => $"({R},{G},{B},{A})";
}
