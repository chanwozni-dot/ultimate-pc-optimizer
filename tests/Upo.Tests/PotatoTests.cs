using Upo.Windows;

namespace UpoTests;

public sealed class PotatoTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("upo-potato");
    public void Dispose() { try { _dir.Delete(true); } catch (IOException) { } }

    private const string Game = "[/Script/FortniteGame.FortGameUserSettings]", Scale = "[ScalabilityGroups]";
    private const string Sample = ";METADATA=(Diff=true, UseCommands=true)\r\n[/Script/FortniteGame.FortGameUserSettings]\r\nSettingsId=ABC\r\nbShowGrass=True\r\nFrameRateLimit=120.000000\r\nbUseVSync=True\r\n\r\n[ScalabilityGroups]\r\nsg.ResolutionQuality=100\r\nsg.AntiAliasingQuality=1\r\nsg.TextureQuality=0\r\n\r\n[ChatSettings]\r\nShowTimeStamps=True\r\n";

    [Fact] public void Rewrite_pone_todo_al_minimo_en_su_seccion_y_conserva_lo_demas()
    {
        var (text, changed, already) = FortnitePotato.Rewrite(Sample);
        Assert.True(changed > 25); Assert.True(already >= 1);
        Assert.Contains("SettingsId=ABC", text); Assert.Contains("[ChatSettings]\r\nShowTimeStamps=True", text);
        Assert.Contains("bShowGrass=False\r\n", text); Assert.Contains("FrameRateLimit=60.000000\r\n", text);
        Assert.Contains("sg.ResolutionQuality=50\r\n", text); Assert.Contains("sg.AntiAliasingQuality=0\r\n", text);
        // Cada clave queda en su sección: ChatSettings no recibe nada y ScalabilityGroups no recibe claves del juego.
        var chat = text[text.IndexOf("[ChatSettings]", StringComparison.Ordinal)..];
        Assert.DoesNotContain("sg.", chat); Assert.DoesNotContain("bUseVSync", chat); Assert.DoesNotContain("LowInputLatencyModeIsEnabled", chat);
        var game = text[text.IndexOf(Game, StringComparison.Ordinal)..text.IndexOf(Scale, StringComparison.Ordinal)];
        Assert.DoesNotContain("sg.", game);
        // Las claves que no estaban se añaden dentro de su sección, no al final del archivo.
        Assert.Contains("LowInputLatencyModeIsEnabled=True", game); Assert.Contains("sg.ShadowQuality=0", text[text.IndexOf(Scale, StringComparison.Ordinal)..]);
        // Idempotente: la segunda vez no cambia nada.
        var (again, changed2, already2) = FortnitePotato.Rewrite(text);
        Assert.Equal(0, changed2); Assert.Equal(already2, already + changed); Assert.Equal(text, again);
    }

    [Fact] public void Respeta_los_saltos_de_linea_LF_y_las_secciones_que_faltan()
    {
        var lf = "[ScalabilityGroups]\n# comentario\nsg.ShadowQuality=0\n\n[ChatSettings]\nShowTimeStamps=True\n";
        var (text, changed, _) = FortnitePotato.Rewrite(lf);
        Assert.Contains("[ScalabilityGroups]\n# comentario\nsg.ShadowQuality=0\n", text);
        Assert.Contains("sg.ResolutionQuality=50\n", text); Assert.Contains("sg.ViewDistanceQuality=0\n", text);
        Assert.Contains("\n[/Script/FortniteGame.FortGameUserSettings]\n", text);
        Assert.Contains("[ChatSettings]\nShowTimeStamps=True\n", text);
        Assert.DoesNotContain("\r", text); Assert.Equal(FortnitePotato.Changes.Count - 1, changed);
    }

    [Fact] public void Aplicar_guarda_copia_exacta_y_restaurar_deja_el_archivo_identico()
    {
        var config = Path.Combine(_dir.FullName, "GameUserSettings.ini"); var state = Path.Combine(_dir.FullName, "potato.json"); var backup = Path.Combine(_dir.FullName, "bak", "original.bak");
        File.WriteAllText(config, Sample); var p = new FortnitePotato(config, state, backup);
        Assert.False(p.Applied);
        var r = p.Apply();
        Assert.Equal(config, r.ConfigPath); Assert.True(p.Applied); Assert.True(r.Changed > 25); Assert.NotNull(p.ReadState());
        Assert.Equal(Sample, File.ReadAllText(backup)); Assert.Contains("sg.ResolutionQuality=50", File.ReadAllText(config));
        // Aplicar dos veces no pisa la copia original ni cambia nada más.
        var second = p.Apply(); Assert.Equal(0, second.Changed); Assert.Equal(Sample, File.ReadAllText(backup));
        var notes = p.Restore();
        Assert.False(p.Applied); Assert.Equal(Sample, File.ReadAllText(config)); Assert.False(File.Exists(backup)); Assert.False(File.Exists(state)); Assert.NotEmpty(notes);
        // Restaurar sin copia no rompe nada.
        Assert.NotEmpty(p.Restore()); Assert.False(p.Applied);
    }

    [Fact] public void Sin_archivo_de_configuracion_avisa()
    {
        var p = new FortnitePotato(Path.Combine(_dir.FullName, "no-existe.ini"), Path.Combine(_dir.FullName, "s.json"), Path.Combine(_dir.FullName, "b.bak"));
        if (!FortnitePotato.IsRunning()) Assert.Throws<FileNotFoundException>(() => p.Apply());
        Assert.False(p.Applied);
    }

    [Fact] public void Los_cambios_son_unicos_y_no_tocan_seguridad_ni_archivos_de_instalacion()
    {
        Assert.Equal(FortnitePotato.Changes.Count, FortnitePotato.Changes.Select(c => (c.Section, c.Key)).Distinct().Count());
        Assert.All(FortnitePotato.Changes, c => { Assert.True(c.Section is Game or Scale); Assert.NotEmpty(c.Name); Assert.DoesNotContain(" ", c.Key); });
        Assert.DoesNotContain(FortnitePotato.Changes, c => c.Key.Contains("ResolutionSize", StringComparison.OrdinalIgnoreCase));
    }
}
