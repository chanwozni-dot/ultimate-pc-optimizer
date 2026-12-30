using Upo.Windows;

namespace UpoTests;

public sealed class FortniteStatsTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("upo-fps");
    public void Dispose() { try { _dir.Delete(true); } catch (IOException) { } }

    [Fact] public void Lee_los_fps_que_Fortnite_anota_en_su_registro()
    {
        File.WriteAllText(Path.Combine(_dir.FullName, "FortniteGame.log"),
            "[2026.12.30-03.48.56:067][255]LogFortPerformance: Display: Overall: 16449 frames, 14.1 hitches/min, 54.4 avg FPS, 0.0 MVP30\r\n" +
            "linea cualquiera sin datos\r\n" +
            "[2026.12.30-04.07.19:656][341]LogFortPerformance: Display: Overall: 177493 frames, 0.2 hitches/min, 192.9 avg FPS, 0.0 MVP30\r\n");
        File.WriteAllText(Path.Combine(_dir.FullName, "FortniteGame-backup-2026.12.28-22.17.22.log"),
            "[2026.12.28-22.11.50:417][ 84]LogFortPerformance: Display: Overall: 163300 frames, 0.2 hitches/min, 119.8 avg FPS, 0.0 MVP30\n");
        File.WriteAllText(Path.Combine(_dir.FullName, "otro.log"), "[2026.12.28-22.11.50:417]LogFortPerformance: Display: Overall: 1 frames, 1 hitches/min, 999 avg FPS\n");
        var h = FortniteStats.History(_dir.FullName, 10);
        Assert.Equal(3, h.Count);
        // De la más reciente a la más vieja.
        Assert.Equal(192.9, h[0].AvgFps, 1); Assert.Equal(177493, h[0].Frames); Assert.Equal(0.2, h[0].HitchesPerMinute, 1);
        Assert.Equal("FortniteGame.log", h[0].File);
        Assert.Equal(54.4, h[1].AvgFps, 1); Assert.Equal(16449, h[1].Frames);
        Assert.Equal(119.8, h[2].AvgFps, 1);
        Assert.True(h[0].At > h[1].At); Assert.True(h[1].At > h[2].At);
        Assert.Equal(2, FortniteStats.History(_dir.FullName, 2).Count);
    }

    [Fact] public void Carpeta_sin_registros_devuelve_lista_vacia()
    {
        Assert.Empty(FortniteStats.History(Path.Combine(_dir.FullName, "no-existe")));
        Assert.Empty(FortniteStats.History(_dir.FullName));
    }
}
