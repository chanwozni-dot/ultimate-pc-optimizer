namespace Upo.FrameGen;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // PerMonitorV2: la ventana superpuesta y la capturada se miden en los mismos píxeles físicos de pantalla.
        Native.SetProcessDpiAwarenessContext(new IntPtr(-4));

        LaunchOptions options;
        try { options = LaunchOptions.Parse(args); }
        catch (Exception ex) { TryWriteErrorFromArgs(args, "Argumentos inválidos: " + ex.Message); return 2; }

        try
        {
            if (!Windows.Graphics.Capture.GraphicsCaptureSession.IsSupported())
            {
                FrameGenStats.Write(options.StatsPath, new(FrameGenStats.Error, "Windows Graphics Capture no está disponible en este equipo (requiere Windows 10 1903 o superior)."));
                return 3;
            }
            var target = new IntPtr(options.Hwnd);
            if (!Native.IsWindow(target))
            {
                FrameGenStats.Write(options.StatsPath, new(FrameGenStats.Error, "La ventana del juego no existe o ya se cerró."));
                return 4;
            }

            FrameGenStats.Write(options.StatsPath, new(FrameGenStats.Starting));
            var overlay = new OverlayWindow(static () => { });
            overlay.RegisterStopHotkey();
            var runner = new FrameGenRunner(options, overlay);
            var thread = new Thread(runner.Run) { Name = "Upo.FrameGen", IsBackground = false };
            thread.Start();
            OverlayWindow.PumpMessages();
            thread.Join(3000);
            return 0;
        }
        catch (Exception ex)
        {
            try { FrameGenStats.Write(options.StatsPath, new(FrameGenStats.Error, "No se pudo iniciar: " + ex.Message)); } catch (Exception) { }
            return 5;
        }
    }

    private static void TryWriteErrorFromArgs(string[] args, string message)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] != "--stats") continue;
            try { FrameGenStats.Write(args[i + 1], new(FrameGenStats.Error, message)); } catch (Exception) { }
            return;
        }
    }
}
