using System.Diagnostics;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Upo.FrameGen;

/// <summary>
/// Bucle de captura, interpolación y presentación. Corre en su propio hilo: captura la ventana del juego con Windows
/// Graphics Capture, decide en cada refresco de la pantalla si toca un fotograma real, uno intermedio o repetir el
/// último, lo dibuja en la ventana superpuesta y escribe estado y FPS en el archivo de estadísticas.
/// </summary>
internal sealed class FrameGenRunner
{
    private const int Ring = 6;
    private const int MinSize = 16;
    private const double ReattachMs = 4000;

    private readonly LaunchOptions _o;
    private readonly OverlayWindow _overlay;
    private readonly ManualResetEventSlim _stop = new(false);
    private IntPtr _target;

    public FrameGenRunner(LaunchOptions options, OverlayWindow overlay)
    {
        _o = options; _overlay = overlay; _target = new IntPtr(options.Hwnd);
        _overlay.HotkeyPressed = RequestStop;
    }

    public void RequestStop() => _stop.Set();

    public void Run()
    {
        try { RunCore(); }
        catch (Exception ex)
        {
            WriteError(ex);
            _overlay.RequestClose();
        }
    }

    private void WriteError(Exception ex)
    {
        var message = ex.Message;
        if (ex.InnerException is { Message: { Length: > 0 } inner } && !message.Contains(inner, StringComparison.Ordinal)) message += " " + inner;
        try { FrameGenStats.Write(_o.StatsPath, new(FrameGenStats.Error, message)); } catch (Exception) { }
    }

    private void RunCore()
    {
        using var device = D3D11.D3D11CreateDevice(DriverType.Hardware, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0]);
        var ctx = device.ImmediateContext;
        using var dxgiDevice = device.QueryInterface<IDXGIDevice1>();
        dxgiDevice.SetMaximumFrameLatency(1);

        var capture = new CaptureSession(device, _target);
        int w = capture.ItemWidth, h = capture.ItemHeight;
        if (w < MinSize || h < MinSize) throw new InvalidOperationException("La ventana del juego es demasiado pequeña para capturarla.");

        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory2>();
        using var swap = factory.CreateSwapChainForHwnd(device, _overlay.Handle, new SwapChainDescription1
        {
            Width = (uint)w, Height = (uint)h, Format = Format.B8G8R8A8_UNorm, Stereo = false,
            SampleDescription = new SampleDescription(1, 0), BufferUsage = Usage.RenderTargetOutput, BufferCount = 2,
            Scaling = Scaling.Stretch, SwapEffect = SwapEffect.FlipSequential, AlphaMode = AlphaMode.Ignore, Flags = SwapChainFlags.None,
        }, null, null);

        ID3D11Texture2D? backBuffer = null;
        ID3D11RenderTargetView? rtv = null;
        void BindBackBuffer() { backBuffer = swap.GetBuffer<ID3D11Texture2D>(0); rtv = device.CreateRenderTargetView(backBuffer, null); }
        void ReleaseBackBuffer() { rtv?.Dispose(); rtv = null; backBuffer?.Dispose(); backBuffer = null; }
        BindBackBuffer();

        var ring = new ID3D11Texture2D[Ring];
        var ringSrv = new ID3D11ShaderResourceView[Ring];
        void DisposeRing()
        {
            for (var i = 0; i < Ring; i++) { ringSrv[i]?.Dispose(); ringSrv[i] = null!; ring[i]?.Dispose(); ring[i] = null!; }
        }
        void CreateRing(int rw, int rh)
        {
            DisposeRing();
            for (var i = 0; i < Ring; i++)
            {
                ring[i] = device.CreateTexture2D(new Texture2DDescription
                {
                    Width = (uint)rw, Height = (uint)rh, MipLevels = 1, ArraySize = 1, Format = Format.B8G8R8A8_UNorm,
                    SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Default,
                    BindFlags = BindFlags.ShaderResource, CPUAccessFlags = CpuAccessFlags.None, MiscFlags = ResourceOptionFlags.None,
                });
                ringSrv[i] = device.CreateShaderResourceView(ring[i], null);
            }
        }
        CreateRing(w, h);
        var interp = new FrameInterpolator(device, w, h);

        var pacer = new FramePacer();
        var clock = Stopwatch.StartNew();
        double tickEma = 1000.0 / 60.0, lastLoopMs = -1, lostSince = -1;
        var seq = 0;
        int analyzedPrev = -1, analyzedCur = -1, interpTotal = 0;
        var lastDraw = default(PresentPlan);
        var overlayShown = false;
        var statsWatch = Stopwatch.StartNew();
        int srcCount = 0, outCount = 0;
        double srcFps = 0, outFps = 0;
        string? pauseMessage = null;
        string? exitMessage = null;
        // Si la interfaz que lo lanzó desaparece (se cerró o se mató), el proceso se detiene en vez de dejar la superposición huérfana.
        Process? parent = null;
        if (_o.ParentPid > 0) { try { parent = Process.GetProcessById(_o.ParentPid); } catch (Exception) { parent = null; } }

        try
        {
            while (true)
            {
                if (_stop.IsSet) break;
                if (_o.Seconds > 0 && clock.Elapsed.TotalSeconds >= _o.Seconds) { exitMessage = "Tiempo de prueba terminado."; break; }
                var nowMs = clock.Elapsed.TotalMilliseconds;

                // Si el juego recrea su ventana (cambio de resolución o de modo de pantalla), se busca la nueva del mismo proceso.
                if (!Native.IsWindow(_target))
                {
                    var next = _o.Pid > 0 ? Native.FindWindowForProcess(_o.Pid, _target) : IntPtr.Zero;
                    if (next != IntPtr.Zero)
                    {
                        _target = next;
                        capture.Dispose();
                        capture = new CaptureSession(device, _target);
                        lostSince = -1;
                        pacer = new FramePacer(); lastDraw = default; analyzedPrev = analyzedCur = -1; lastLoopMs = -1;
                        pauseMessage = null;
                    }
                    else if (lostSince < 0) lostSince = nowMs;
                }
                else if (lostSince >= 0) lostSince = -1;

                var waitingWindow = !Native.IsWindow(_target);
                if (waitingWindow)
                {
                    if (_o.Pid <= 0 || nowMs - lostSince > ReattachMs) { exitMessage = "La ventana del juego se cerró."; break; }
                    if (overlayShown) { _overlay.Hide(); overlayShown = false; }
                    pauseMessage = "Reconectando con la ventana del juego…";
                    Thread.Sleep(40);
                }
                else
                {
                    // 1. Captura: se toman todos los fotogramas disponibles y se guarda solo el más reciente en el anillo.
                    using (var frame = capture.TryGetLatest())
                    {
                        if (frame is not null)
                        {
                            srcCount++;
                            if ((frame.Width != w || frame.Height != h) && frame.Width >= MinSize && frame.Height >= MinSize)
                            {
                                w = frame.Width; h = frame.Height;
                                ReleaseBackBuffer();
                                var rr = swap.ResizeBuffers(2, (uint)w, (uint)h, Format.B8G8R8A8_UNorm, SwapChainFlags.None);
                                if (rr.Failure) throw new InvalidOperationException("No se pudo redimensionar la ventana superpuesta: " + rr);
                                BindBackBuffer(); CreateRing(w, h); interp.Resize(w, h);
                                pacer = new FramePacer(); lastDraw = default; analyzedPrev = analyzedCur = -1;
                            }
                            if (frame.Width == w && frame.Height == h)
                            {
                                var next = seq + 1; var slot = next % Ring;
                                // Nunca se pisa un fotograma que el emparejador todavía usa como ancla o como destino.
                                if (!((pacer.PrevSeq != 0 && slot == pacer.PrevSeq % Ring) || (pacer.PendingSeq != 0 && slot == pacer.PendingSeq % Ring)))
                                {
                                    ctx.CopyResource(ring[slot], frame.Texture);
                                    seq = next;
                                }
                            }
                        }
                    }

                    if (!Native.IsForeground(_target) || Native.IsIconic(_target))
                    {
                        // El juego no está en primer plano: se oculta la ventana, se reinicia el emparejado y se sigue capturando.
                        if (overlayShown) { _overlay.Hide(); overlayShown = false; }
                        pacer = new FramePacer(); lastDraw = default; analyzedPrev = analyzedCur = -1; lastLoopMs = -1;
                        pauseMessage = "En pausa: el juego no está en primer plano.";
                        Thread.Sleep(4);
                    }
                    else if (Native.IsExclusiveFullscreen())
                    {
                        // En pantalla completa exclusiva Windows no deja superponer ninguna ventana: se avisa en vez de mostrar nada.
                        if (overlayShown) { _overlay.Hide(); overlayShown = false; }
                        pacer = new FramePacer(); lastDraw = default; analyzedPrev = analyzedCur = -1; lastLoopMs = -1;
                        pauseMessage = "El juego está en pantalla completa exclusiva: cámbialo a «Ventana sin bordes» (o a ventana) para ver la superposición.";
                        Thread.Sleep(4);
                    }
                    else
                    {
                        pauseMessage = null;
                        var plan = pacer.Next(seq, _o.Multiplier);
                        if (plan.Kind is PresentKind.Real or PresentKind.Interp) lastDraw = plan;
                        var draw = plan.Kind == PresentKind.Repeat ? lastDraw : plan;

                        if (draw.Kind == PresentKind.Nothing)
                        {
                            Thread.Sleep(2);
                        }
                        else
                        {
                            var bounds = Native.VisibleBounds(_target);
                            if (overlayShown) _overlay.MoveTo(bounds.Left, bounds.Top, w, h);
                            else { _overlay.ShowAt(bounds.Left, bounds.Top, w, h); overlayShown = true; }

                            if (draw.Kind == PresentKind.Interp)
                            {
                                if (draw.PrevSeq != analyzedPrev || draw.CurSeq != analyzedCur)
                                {
                                    interp.Analyze(ctx, ringSrv[draw.PrevSeq % Ring], ringSrv[draw.CurSeq % Ring]);
                                    analyzedPrev = draw.PrevSeq; analyzedCur = draw.CurSeq;
                                }
                                interp.DrawInterpolated(ctx, ringSrv[draw.PrevSeq % Ring], ringSrv[draw.CurSeq % Ring], draw.T, rtv!, w, h);
                                interpTotal++;
                            }
                            else
                            {
                                interp.DrawBlit(ctx, ringSrv[draw.CurSeq % Ring], rtv!, w, h);
                            }

                            // Present sincronizado con el refresco de la pantalla: es a la vez el reloj del bucle.
                            swap.Present(1, 0);
                            // Solo cuentan como FPS mostrados las imágenes nuevas (reales o interpoladas), no las repeticiones.
                            if (plan.Kind is PresentKind.Real or PresentKind.Interp) outCount++;
                            if (lastLoopMs >= 0)
                            {
                                var dt = nowMs - lastLoopMs;
                                if (dt is > 2 and < 100) tickEma = tickEma * 0.9 + dt * 0.1;
                            }
                            lastLoopMs = nowMs;
                        }
                    }
                }

                if (parent is not null)
                {
                    bool gone;
                    try { gone = parent.HasExited; } catch (Exception) { gone = true; }
                    if (gone) { exitMessage = "La aplicación que lo lanzó se cerró."; break; }
                }

                if (statsWatch.ElapsedMilliseconds >= 500)
                {
                    var secs = statsWatch.Elapsed.TotalSeconds;
                    srcFps = srcCount / secs; outFps = outCount / secs;
                    srcCount = 0; outCount = 0; statsWatch.Restart();
                    var message = pauseMessage;
                    if (message is null && _o.Multiplier > 1 && srcFps >= 1)
                    {
                        var displayHz = tickEma > 0.01 ? 1000.0 / tickEma : 60.0;
                        var wanted = srcFps * _o.Multiplier;
                        if (wanted > displayHz * 1.12)
                            message = $"Limitado por la pantalla ({displayHz:0} Hz): ×{_o.Multiplier} daría {wanted:0} FPS; se muestran hasta {displayHz:0} FPS.";
                    }
                    FrameGenStats.Write(_o.StatsPath, new(FrameGenStats.Running, message, Math.Round(srcFps, 1), Math.Round(outFps, 1), w, h, interpTotal, _o.Multiplier, seq));
                }
            }
        }
        finally
        {
            parent?.Dispose();
            capture.Dispose();
            ReleaseBackBuffer(); DisposeRing(); interp.Dispose();
        }

        FrameGenStats.Write(_o.StatsPath, new(FrameGenStats.Stopped, exitMessage ?? "Detenido.", Math.Round(srcFps, 1), 0, w, h, interpTotal, _o.Multiplier, seq));
        _overlay.RequestClose();
    }
}
