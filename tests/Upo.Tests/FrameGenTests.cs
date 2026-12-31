using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Upo.FrameGen;

namespace Upo.Tests;

public class FrameGenTests
{
    // ---------- Lógica sin GPU: opciones y multiplicador universal ----------

    [Fact]
    public void Options_Read_Hex_And_Decimal_Handle()
    {
        var o = LaunchOptions.Parse(["--hwnd", "0x1A2B", "--stats", "s.json"]);
        Assert.Equal(0x1A2B, o.Hwnd); Assert.Equal("s.json", o.StatsPath); Assert.Equal(0, o.Seconds); Assert.Equal(2, o.Multiplier); Assert.Equal(0, o.Pid);
        var d = LaunchOptions.Parse(["--hwnd", "12345", "--stats", "x.json", "--seconds", "5", "--mult", "3", "--name", "Juego", "--pid", "77"]);
        Assert.Equal(12345, d.Hwnd); Assert.Equal(5, d.Seconds); Assert.Equal(3, d.Multiplier); Assert.Equal("Juego", d.WindowName); Assert.Equal(77, d.Pid);
    }

    [Theory]
    [InlineData("--stats", "s.json")]
    [InlineData("--hwnd", "0xZZ", "--stats", "s.json")]
    [InlineData("--hwnd", "0x10")]
    [InlineData("--hwnd", "0x10", "--stats", "s.json", "--mult", "1")]
    [InlineData("--hwnd", "0x10", "--stats", "s.json", "--mult", "5")]
    [InlineData("--hwnd", "0x10", "--stats", "s.json", "--mult", "dos")]
    [InlineData("--hwnd", "0x10", "--stats", "s.json", "--pid", "0")]
    [InlineData("--hwnd", "0x10", "--stats", "s.json", "--raro")]
    public void Options_Reject_Invalid_Arguments(params string[] args) => Assert.Throws<ArgumentException>(() => LaunchOptions.Parse(args));

    /// <summary>Simula un emparejador llamado en cada refresco; los fotogramas nuevos llegan en los refrescos indicados (1 = primero).</summary>
    private static List<PresentPlan> Run(FramePacer p, int multiplier, int totalTicks, params int[] frameTicks)
    {
        var plans = new List<PresentPlan>();
        var arrivals = new HashSet<int>(frameTicks);
        var seq = 0; var latest = 0;
        for (var tick = 1; tick <= totalTicks; tick++)
        {
            if (arrivals.Contains(tick)) latest = ++seq;
            plans.Add(p.Next(latest, multiplier));
        }
        return plans;
    }

    [Fact]
    public void Pacer_Doubles_30_To_60_With_Interleaved_Order()
    {
        // 30 FPS sobre pantalla de 60 Hz: capturas en los refrescos 1, 3, 5 y 7 → un intermedio por par.
        var p = new FramePacer();
        var k = Run(p, 2, 8, 1, 3, 5, 7);
        // refrescos:   0          1        2             3        4             5        6             7
        Assert.Equal(new PresentPlan(PresentKind.Real, 1, 1, 0), k[0]);
        Assert.Equal(PresentKind.Repeat, k[1].Kind);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 1, 2, 0.5f), k[2]);
        Assert.Equal(new PresentPlan(PresentKind.Real, 2, 2, 0), k[3]);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 2, 3, 0.5f), k[4]);
        Assert.Equal(new PresentPlan(PresentKind.Real, 3, 3, 0), k[5]);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 3, 4, 0.5f), k[6]);
        Assert.Equal(new PresentPlan(PresentKind.Real, 4, 4, 0), k[7]);
    }

    [Fact]
    public void Pacer_Universal_Multiplier_Does_Not_Depend_On_Refresh_Rate()
    {
        // Mismo juego a 30 FPS sobre una pantalla de 120 Hz (capturas cada 4 refrescos) con ×2: 60 imágenes nuevas por segundo.
        var p = new FramePacer();
        var k = Run(p, 2, 13, 1, 5, 9, 13);
        // En cada bloque de 4 refrescos sale un intermedio y luego el real; los otros dos son repeticiones.
        Assert.Equal(new PresentPlan(PresentKind.Real, 1, 1, 0), k[0]);
        Assert.Equal(PresentKind.Repeat, k[1].Kind);
        Assert.Equal(PresentKind.Repeat, k[2].Kind);
        Assert.Equal(PresentKind.Repeat, k[3].Kind);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 1, 2, 0.5f), k[4]);
        Assert.Equal(new PresentPlan(PresentKind.Real, 2, 2, 0), k[5]);
        Assert.Equal(PresentKind.Repeat, k[6].Kind);
        Assert.Equal(PresentKind.Repeat, k[7].Kind);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 2, 3, 0.5f), k[8]);
        Assert.Equal(new PresentPlan(PresentKind.Real, 3, 3, 0), k[9]);
        Assert.Equal(PresentKind.Repeat, k[10].Kind);
        Assert.Equal(PresentKind.Repeat, k[11].Kind);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 3, 4, 0.5f), k[12]);
        // 3 reales y 3 intermedios en 12 refrescos; en régimen son 2 imágenes nuevas por cada 4 refrescos = 60/s a 120 Hz.
        var unique = k.Count(x => x.Kind is PresentKind.Real or PresentKind.Interp);
        Assert.Equal(6, unique);
    }

    [Fact]
    public void Pacer_Triples_20_To_60_With_Two_Interps_At_Thirds()
    {
        // 20 FPS sobre 60 Hz (capturas cada 3 refrescos) con ×3: dos intermedios en 1/3 y 2/3, después el real.
        var p = new FramePacer();
        var k = Run(p, 3, 9, 1, 4, 7);
        Assert.Equal(new PresentPlan(PresentKind.Real, 1, 1, 0), k[0]);
        Assert.Equal(PresentKind.Repeat, k[1].Kind);
        Assert.Equal(PresentKind.Repeat, k[2].Kind);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 1, 2, 1f / 3), k[3]);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 1, 2, 2f / 3), k[4]);
        Assert.Equal(new PresentPlan(PresentKind.Real, 2, 2, 0), k[5]);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 2, 3, 1f / 3), k[6]);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 2, 3, 2f / 3), k[7]);
        Assert.Equal(new PresentPlan(PresentKind.Real, 3, 3, 0), k[8]);
    }

    [Fact]
    public void Pacer_Quadruples_15_To_60_With_Three_Interps_At_Quarters()
    {
        // 15 FPS sobre 60 Hz (capturas cada 4 refrescos) con ×4: tres intermedios en 1/4, 2/4 y 3/4, después el real.
        var p = new FramePacer();
        var k = Run(p, 4, 8, 1, 5);
        Assert.Equal(new PresentPlan(PresentKind.Real, 1, 1, 0), k[0]);
        Assert.Equal(PresentKind.Repeat, k[1].Kind);
        Assert.Equal(PresentKind.Repeat, k[2].Kind);
        Assert.Equal(PresentKind.Repeat, k[3].Kind);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 1, 2, 0.25f), k[4]);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 1, 2, 0.5f), k[5]);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 1, 2, 0.75f), k[6]);
        Assert.Equal(new PresentPlan(PresentKind.Real, 2, 2, 0), k[7]);
    }

    [Fact]
    public void Pacer_Keeps_Exact_Double_At_20_Fps_On_60_Hz()
    {
        // 20 FPS sobre 60 Hz con ×2: un intermedio en 1/2 y el resto del tiempo se repite; 2 imágenes nuevas cada 3 refrescos = 40 FPS.
        var p = new FramePacer();
        var k = Run(p, 2, 10, 1, 4, 7, 10);
        Assert.Equal(new PresentPlan(PresentKind.Real, 1, 1, 0), k[0]);
        Assert.Equal(PresentKind.Repeat, k[1].Kind);
        Assert.Equal(PresentKind.Repeat, k[2].Kind);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 1, 2, 0.5f), k[3]);
        Assert.Equal(new PresentPlan(PresentKind.Real, 2, 2, 0), k[4]);
        Assert.Equal(PresentKind.Repeat, k[5].Kind);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 2, 3, 0.5f), k[6]);
        Assert.Equal(new PresentPlan(PresentKind.Real, 3, 3, 0), k[7]);
        Assert.Equal(PresentKind.Repeat, k[8].Kind);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 3, 4, 0.5f), k[9]);
        var unique = k.Count(x => x.Kind is PresentKind.Real or PresentKind.Interp);
        Assert.Equal(6, unique); // 3 reales + 3 intermedios en 10 refrescos; en régimen 2 nuevas cada 3 refrescos = 40 FPS a 60 Hz
    }

    [Fact]
    public void Pacer_Caps_At_Screen_When_Multiplier_Exceeds_Refresh()
    {
        // 30 FPS sobre 60 Hz con ×4 daría 120, pero la pantalla solo da 60: se rellena el único hueco con un intermedio.
        var p = new FramePacer();
        var k = Run(p, 4, 6, 1, 3, 5);
        Assert.Equal(new PresentPlan(PresentKind.Real, 1, 1, 0), k[0]);
        Assert.Equal(PresentKind.Repeat, k[1].Kind);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 1, 2, 0.5f), k[2]);
        Assert.Equal(new PresentPlan(PresentKind.Real, 2, 2, 0), k[3]);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 2, 3, 0.5f), k[4]);
        Assert.Equal(new PresentPlan(PresentKind.Real, 3, 3, 0), k[5]);
        Assert.DoesNotContain(k, x => x.T is 0.25f or 0.75f);
    }

    [Fact]
    public void Pacer_Passes_Through_When_Frame_Arrives_Every_Tick_Or_Frames_Skipped()
    {
        var p = new FramePacer();
        Assert.Equal(PresentKind.Nothing, p.Next(0, 2).Kind);                      // refresco 1
        Assert.Equal(new PresentPlan(PresentKind.Real, 1, 1, 0), p.Next(1, 2));    // refresco 2: primer fotograma
        // Llegan fotogramas en refrescos consecutivos (el juego va al ritmo de la pantalla): no hay hueco para intermedios.
        Assert.Equal(new PresentPlan(PresentKind.Real, 2, 2, 0), p.Next(2, 4));
        Assert.Equal(new PresentPlan(PresentKind.Real, 3, 3, 0), p.Next(3, 4));
        // Salto de 2 (se perdió un fotograma en la captura): real directo.
        Assert.Equal(new PresentPlan(PresentKind.Real, 5, 5, 0), p.Next(5, 2));
        Assert.Equal(PresentKind.Repeat, p.Next(5, 2).Kind);
        // Vuelve el ritmo normal: dos refrescos después llega 6 y se interpola.
        var interp = p.Next(6, 2);
        Assert.Equal(new PresentPlan(PresentKind.Interp, 5, 6, 0.5f), interp);
        Assert.Equal(5, p.PrevSeq); Assert.Equal(6, p.PendingSeq);
        // Mientras se muestra el intermedio llega el 8: primero termina el par (5, 6) con el real 6, luego el 8 tal cual.
        Assert.Equal(new PresentPlan(PresentKind.Real, 6, 6, 0), p.Next(8, 2));
        Assert.Equal(0, p.PendingSeq);
        Assert.Equal(new PresentPlan(PresentKind.Real, 8, 8, 0), p.Next(8, 2));
    }

    [Fact]
    public void Pacer_Multiplier_One_Disables_Interpolation()
    {
        var p = new FramePacer();
        Assert.Equal(new PresentPlan(PresentKind.Real, 1, 1, 0), p.Next(1, 1));
        Assert.Equal(new PresentPlan(PresentKind.Real, 2, 2, 0), p.Next(2, 1));
        Assert.Equal(new PresentPlan(PresentKind.Real, 3, 3, 0), p.Next(3, 1));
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
