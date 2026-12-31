using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Upo.FrameGen;

namespace Upo.Tests;

public class FrameGenTests
{
    // ---------- Lógica sin GPU: opciones y ritmo de presentación ----------

    [Fact]
    public void Options_Read_Hex_And_Decimal_Handle()
    {
        var o = LaunchOptions.Parse(["--hwnd", "0x1A2B", "--stats", "s.json"]);
        Assert.Equal(0x1A2B, o.Hwnd); Assert.Equal("s.json", o.StatsPath); Assert.Equal(0, o.Seconds); Assert.Equal(3, o.MaxInterp);
        var d = LaunchOptions.Parse(["--hwnd", "12345", "--stats", "x.json", "--seconds", "5", "--interp", "1", "--name", "Fortnite"]);
        Assert.Equal(12345, d.Hwnd); Assert.Equal(5, d.Seconds); Assert.Equal(1, d.MaxInterp); Assert.Equal("Fortnite", d.WindowName);
    }

    [Theory]
    [InlineData("--stats", "s.json")]
    [InlineData("--hwnd", "0xZZ", "--stats", "s.json")]
    [InlineData("--hwnd", "0x10")]
    [InlineData("--hwnd", "0x10", "--stats", "s.json", "--interp", "9")]
    [InlineData("--hwnd", "0x10", "--stats", "s.json", "--raro")]
    public void Options_Reject_Invalid_Arguments(params string[] args) => Assert.Throws<ArgumentException>(() => LaunchOptions.Parse(args));

    [Theory]
    [InlineData(16.7, 33.3, 3, 1)]   // 30 FPS en pantalla de 60 Hz → un intermedio
    [InlineData(8.33, 33.3, 3, 3)]   // 30 FPS en 120 Hz → tres intermedios
    [InlineData(16.7, 16.7, 3, 0)]   // el juego ya va al ritmo de la pantalla → sin intermedios
    [InlineData(16.7, 22.2, 3, 0)]   // 45 FPS en 60 Hz → se presenta tal cual
    [InlineData(16.7, 50.0, 3, 2)]   // 20 FPS en 60 Hz → dos intermedios
    [InlineData(16.7, 200.0, 3, 3)]  // tope de tres
    [InlineData(16.7, 33.3, 0, 0)]   // desactivado
    public void InterpCount_Follows_Capture_Rate_And_Refresh(double tickMs, double captureMs, int max, int expected) =>
        Assert.Equal(expected, FramePacer.InterpCount(TimeSpan.FromMilliseconds(tickMs), TimeSpan.FromMilliseconds(captureMs), max));

    [Fact]
    public void Pacer_Doubles_30_To_60_With_Interleaved_Order()
    {
        var p = new FramePacer(); var kinds = new List<PresentPlan>();
        // Capturas en los refrescos 0, 2, 4 y 6 (juego a 30 FPS sobre pantalla de 60 Hz); n = 1 intermedio.
        for (var tick = 0; tick < 8; tick++)
        {
            var latest = tick == 0 ? 1 : tick == 2 ? 2 : tick == 4 ? 3 : tick == 6 ? 4 : 0;
            var seq = latest > 0 ? latest : p.LastPresentedSeq;
            kinds.Add(p.Next(seq, 1));
        }
        // refrescos:   0        1        2             3        4             5        6             7
        Assert.Equal(PresentKind.Real, kinds[0].Kind); Assert.Equal(1, kinds[0].CurSeq);
        Assert.Equal(PresentKind.Repeat, kinds[1].Kind);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 1, 2, 0.5f), kinds[2]);
        Assert.Equal(new PresentPlan(PresentKind.Real, 2, 2, 0), kinds[3]);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 2, 3, 0.5f), kinds[4]);
        Assert.Equal(new PresentPlan(PresentKind.Real, 3, 3, 0), kinds[5]);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 3, 4, 0.5f), kinds[6]);
        Assert.Equal(new PresentPlan(PresentKind.Real, 4, 4, 0), kinds[7]);
    }

    [Fact]
    public void Pacer_Three_Interps_Run_At_Quarter_Steps()
    {
        var p = new FramePacer();
        var first = p.Next(1, 3);           // primer fotograma real
        var i1 = p.Next(2, 3); var i2 = p.Next(2, 3); var i3 = p.Next(2, 3); var real = p.Next(2, 3);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 1, 2, 0.25f), i1);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 1, 2, 0.5f), i2);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 1, 2, 0.75f), i3);
        Assert.Equal(new PresentPlan(PresentKind.Real, 2, 2, 0), real);
        Assert.Equal(PresentKind.Real, first.Kind);
        // Tras mostrar el real 2, llega el 3: el siguiente intermedio usa el par (2, 3).
        Assert.Equal(new PresentPlan(PresentKind.Interp, 2, 3, 0.25f), p.Next(3, 3));
        // Si mientras se muestran los intermedios ya llegó el 4, primero termina el par (2, 3) y luego sale el 4 tal cual.
        Assert.Equal(new PresentPlan(PresentKind.Interp, 2, 3, 0.5f), p.Next(4, 3));
        Assert.Equal(new PresentPlan(PresentKind.Interp, 2, 3, 0.75f), p.Next(4, 3));
        Assert.Equal(new PresentPlan(PresentKind.Real, 3, 3, 0), p.Next(4, 3));
        Assert.Equal(new PresentPlan(PresentKind.Interp, 3, 4, 0.25f), p.Next(4, 3));
    }

    [Fact]
    public void Pacer_Passes_Through_When_No_Interp_Or_Frames_Skipped()
    {
        var p = new FramePacer();
        Assert.Equal(PresentKind.Nothing, p.Next(0, 1).Kind);
        Assert.Equal(new PresentPlan(PresentKind.Real, 1, 1, 0), p.Next(1, 0));
        Assert.Equal(PresentKind.Repeat, p.Next(1, 0).Kind);
        Assert.Equal(new PresentPlan(PresentKind.Real, 2, 2, 0), p.Next(2, 0));
        Assert.Equal(new PresentPlan(PresentKind.Real, 5, 5, 0), p.Next(5, 1)); // salto de 2 → real directo
        var interp = p.Next(6, 1);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 5, 6, 0.5f), interp);
        // Mientras se muestra el intermedio llega el 8: primero termina el par (5, 6) con el real 6, luego el 8.
        Assert.Equal(new PresentPlan(PresentKind.Real, 6, 6, 0), p.Next(8, 1));
        Assert.Equal(new PresentPlan(PresentKind.Real, 8, 8, 0), p.Next(8, 1));
    }

    // ---------- GPU (WARP, funciona sin tarjeta gráfica real) ----------

    private const int W = 480, H = 270;

    private static ID3D11Device Warp() => D3D11.D3D11CreateDevice(DriverType.Warp, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_0]);

    private static Texture2DDescription Desc(int w, int h, Format fmt, BindFlags bind, ResourceUsage usage = ResourceUsage.Default, CpuAccessFlags cpu = CpuAccessFlags.None) => new()
    {
        Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = fmt, SampleDescription = new SampleDescription(1, 0),
        Usage = usage, BindFlags = bind, CPUAccessFlags = cpu, MiscFlags = ResourceOptionFlags.None,
    };

    /// <summary>Textura BGRA con fondo oscuro y un cuadrado claro de 40×40 centrado en (cx, cy).</summary>
    private static unsafe ID3D11Texture2D FrameWithSquare(ID3D11Device dev, int w, int h, int cx, int cy)
    {
        var bytes = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var inside = Math.Abs(x - cx) <= 20 && Math.Abs(y - cy) <= 20;
            var i = (y * w + x) * 4;
            bytes[i] = (byte)(inside ? 40 : 16); bytes[i + 1] = (byte)(inside ? 200 : 16); bytes[i + 2] = (byte)(inside ? 240 : 16); bytes[i + 3] = 255;
        }
        return Upload(dev, w, h, bytes);
    }

    private static unsafe ID3D11Texture2D Upload(ID3D11Device dev, int w, int h, byte[] bgra)
    {
        using var up = dev.CreateTexture2D(Desc(w, h, Format.B8G8R8A8_UNorm, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Write));
        var ctx = dev.ImmediateContext;
        var m = ctx.Map(up, 0, MapMode.Write, Vortice.Direct3D11.MapFlags.None);
        for (var y = 0; y < h; y++) Marshal.Copy(bgra, y * w * 4, m.DataPointer + y * (int)m.RowPitch, w * 4);
        ctx.Unmap(up, 0);
        var tex = dev.CreateTexture2D(Desc(w, h, Format.B8G8R8A8_UNorm, BindFlags.ShaderResource | BindFlags.RenderTarget));
        ctx.CopyResource(tex, up);
        return tex;
    }

    private static unsafe (byte B, byte G, byte R) Pixel(ID3D11Device dev, ID3D11Texture2D tex, int x, int y)
    {
        var d = tex.Description; var w = (int)d.Width; var h = (int)d.Height;
        using var st = dev.CreateTexture2D(Desc(w, h, Format.B8G8R8A8_UNorm, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
        var ctx = dev.ImmediateContext; ctx.CopyResource(st, tex);
        var m = ctx.Map(st, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        var p = (byte*)m.DataPointer + y * (int)m.RowPitch + x * 4;
        var r = (p[0], p[1], p[2]);
        ctx.Unmap(st, 0);
        return r;
    }

    [Fact]
    public void Gpu_Static_Frame_Is_Preserved_At_Midpoint()
    {
        using var dev = Warp();
        using var a = FrameWithSquare(dev, W, H, 200, 135);
        using var b = FrameWithSquare(dev, W, H, 200, 135);
        using var srvA = dev.CreateShaderResourceView(a, null); using var srvB = dev.CreateShaderResourceView(b, null);
        using var rt = dev.CreateTexture2D(Desc(W, H, Format.B8G8R8A8_UNorm, BindFlags.RenderTarget));
        using var rtv = dev.CreateRenderTargetView(rt, null);
        using var interp = new FrameInterpolator(dev, W, H);
        var ctx = dev.ImmediateContext;
        interp.Analyze(ctx, srvA, srvB);
        interp.DrawInterpolated(ctx, srvA, srvB, 0.5f, rtv, W, H);
        var c = Pixel(dev, rt, 200, 135); var bg = Pixel(dev, rt, 60, 60);
        Assert.InRange(c.R, 225, 255); Assert.InRange(c.G, 185, 215); Assert.InRange(c.B, 25, 55);
        Assert.InRange(bg.R, 8, 24); Assert.InRange(bg.B, 8, 24);
    }

    [Fact]
    public void Gpu_Moving_Square_Is_Interpolated_At_The_Midpoint()
    {
        using var dev = Warp();
        // El cuadrado pasa de centro 300 a centro 316 en un fotograma (16 píxeles a la derecha): el intermedio debe caer en 308.
        using var a = FrameWithSquare(dev, W, H, 300, 135);
        using var b = FrameWithSquare(dev, W, H, 316, 135);
        using var srvA = dev.CreateShaderResourceView(a, null); using var srvB = dev.CreateShaderResourceView(b, null);
        using var rt = dev.CreateTexture2D(Desc(W, H, Format.B8G8R8A8_UNorm, BindFlags.RenderTarget));
        using var rtv = dev.CreateRenderTargetView(rt, null);
        using var interp = new FrameInterpolator(dev, W, H);
        var ctx = dev.ImmediateContext;
        interp.Analyze(ctx, srvA, srvB);
        interp.DrawInterpolated(ctx, srvA, srvB, 0.5f, rtv, W, H);
        var middle = Pixel(dev, rt, 308, 135);   // dentro del cuadrado en el punto medio
        var rightEdge = Pixel(dev, rt, 334, 135); // solo existe en el fotograma actual: sin compensar saldría al 50 %
        var leftEdge = Pixel(dev, rt, 282, 135);  // solo existe en el anterior
        var outside = Pixel(dev, rt, 250, 135);
        Assert.InRange(middle.R, 215, 255);
        Assert.InRange(rightEdge.R, 0, 70);
        Assert.InRange(leftEdge.R, 0, 70);
        Assert.InRange(outside.R, 8, 26);
    }

    [Fact]
    public void Gpu_Blit_And_Resize_Work()
    {
        using var dev = Warp();
        using var a = FrameWithSquare(dev, 320, 180, 160, 90);
        using var srvA = dev.CreateShaderResourceView(a, null);
        using var rt = dev.CreateTexture2D(Desc(320, 180, Format.B8G8R8A8_UNorm, BindFlags.RenderTarget));
        using var rtv = dev.CreateRenderTargetView(rt, null);
        using var interp = new FrameInterpolator(dev, W, H);
        interp.Resize(320, 180);
        Assert.Equal(320, interp.Width); Assert.Equal(180, interp.Height);
        var ctx = dev.ImmediateContext;
        interp.DrawBlit(ctx, srvA, rtv, 320, 180);
        var c = Pixel(dev, rt, 160, 90); var bg = Pixel(dev, rt, 20, 20);
        Assert.InRange(c.R, 225, 255); Assert.InRange(bg.R, 8, 24);
        interp.Analyze(ctx, srvA, srvA);
        interp.DrawInterpolated(ctx, srvA, srvA, 0.5f, rtv, 320, 180);
        c = Pixel(dev, rt, 160, 90);
        Assert.InRange(c.R, 225, 255);
    }
}
