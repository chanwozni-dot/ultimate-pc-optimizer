using Upo.Windows;

namespace UpoTests;

public sealed class PotatoTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("upo-potato");
    public void Dispose() { try { _dir.Delete(true); } catch (IOException) { } }

    private const string Game = "[/Script/FortniteGame.FortGameUserSettings]", Scale = "[ScalabilityGroups]";
    private const string Sample = ";METADATA=(Diff=true, UseCommands=true)\r\n[/Script/FortniteGame.FortGameUserSettings]\r\nSettingsId=ABC\r\nbShowGrass=True\r\nFrameRateLimit=120.000000\r\nbUseVSync=True\r\n\r\n[ScalabilityGroups]\r\nsg.ResolutionQuality=100\r\nsg.AntiAliasingQuality=1\r\nsg.TextureQuality=0\r\n\r\n[ChatSettings]\r\nShowTimeStamps=True\r\n";

    private string P(string name) => Path.Combine(_dir.FullName, name);

    [Fact] public void Rewrite_pone_todo_al_minimo_en_su_seccion_y_conserva_lo_demas()
    {
        var (text, changed, already) = FortnitePotato.Rewrite(Sample);
        Assert.True(changed > 25); Assert.True(already >= 1);
        Assert.Contains("SettingsId=ABC", text); Assert.Contains("[ChatSettings]\r\nShowTimeStamps=True", text);
        Assert.Contains("bShowGrass=False\r\n", text); Assert.Contains("FrameRateLimit=0.000000\r\n", text);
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

    [Fact] public void RewriteEngine_pone_los_ajustes_del_motor_y_es_idempotente()
    {
        var text = FortnitePotato.RewriteEngine("").Text;
        Assert.StartsWith("[SystemSettings]\n", text);
        Assert.Contains("r.MotionBlurQuality=0\n", text); Assert.Contains("r.OneFrameThreadLag=0\n", text);
        var (again, changed, already) = FortnitePotato.RewriteEngine(text);
        Assert.Equal(0, changed); Assert.Equal(FortnitePotato.EngineChanges.Count, already); Assert.Equal(text, again);
        // Conserva otras secciones y valores que ya existían.
        var custom = "[/Script/Engine.Engine]\nFoo=Bar\n[SystemSettings]\nr.MotionBlurQuality=0\nr.MyOwn=3\n";
        var (mixed, c, _) = FortnitePotato.RewriteEngine(custom);
        Assert.Contains("Foo=Bar\n", mixed); Assert.Contains("r.MyOwn=3\n", mixed); Assert.Contains("r.BloomQuality=0\n", mixed);
        Assert.Equal(FortnitePotato.EngineChanges.Count - 1, c);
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

    [Fact] public void Aplicar_guarda_copia_exacta_y_restaurar_deja_todo_igual()
    {
        var config = P("GameUserSettings.ini"); var state = P("potato.json"); var backup = P("bak\\original.bak");
        var engine = P("Engine.ini"); var engineBackup = P("bak\\engine.bak");
        File.WriteAllText(config, Sample);
        var p = new FortnitePotato(config, state, backup, engine, engineBackup, P("win.json"), system: false, checkGame: false);
        Assert.False(p.Applied);
        var r = p.Apply();
        Assert.Equal(config, r.ConfigPath); Assert.True(p.Applied); Assert.True(r.Changed > 25); Assert.NotNull(p.ReadState());
        Assert.Equal(Sample, File.ReadAllText(backup)); Assert.Contains("sg.ResolutionQuality=50", File.ReadAllText(config));
        // Crea Engine.ini y lo anota para poder quitararlo.
        Assert.True(File.Exists(engine)); Assert.Contains("r.MotionBlurQuality=0", File.ReadAllText(engine));
        Assert.True(p.ReadState()!.EngineApplied); Assert.False(p.ReadState()!.EngineExisted);
        // Aplicar dos veces no pisa la copia original ni cambia nada más.
        var second = p.Apply(); Assert.Equal(0, second.Changed); Assert.Equal(Sample, File.ReadAllText(backup)); Assert.Equal(0, FortnitePotato.RewriteEngine(File.ReadAllText(engine)).Changed);
        var notes = p.Restore();
        Assert.False(p.Applied); Assert.Equal(Sample, File.ReadAllText(config)); Assert.False(File.Exists(backup)); Assert.False(File.Exists(state)); Assert.NotEmpty(notes);
        // El Engine.ini que creó el modo se quita.
        Assert.False(File.Exists(engine));
        // Restaurar sin copia no rompe nada.
        Assert.NotEmpty(p.Restore()); Assert.False(p.Applied);
    }

    [Fact] public void Engine_ini_que_ya_existia_se_restaura_tal_cual()
    {
        var config = P("g.ini"); var state = P("s.json"); var backup = P("b.bak"); var engine = P("e.ini"); var engineBackup = P("eb.bak");
        File.WriteAllText(config, Sample); const string original = "[/Script/Engine.Engine]\nFoo=Bar\n";
        File.WriteAllText(engine, original);
        var p = new FortnitePotato(config, state, backup, engine, engineBackup, P("w.json"), system: false, checkGame: false);
        p.Apply();
        Assert.True(p.ReadState()!.EngineExisted); Assert.Contains("r.MotionBlurQuality=0", File.ReadAllText(engine)); Assert.Contains("Foo=Bar", File.ReadAllText(engine));
        Assert.Equal(original, File.ReadAllText(engineBackup));
        p.Restore();
        Assert.Equal(original, File.ReadAllText(engine)); Assert.False(File.Exists(engineBackup));
    }

    [Fact] public void Preferencia_grafica_conserva_lo_demas_y_fuerza_la_grafica_potente()
    {
        Assert.Equal("GpuPreference=2;SwapEffectUpgradeEnable=1;", FortnitePotato.MergeGpuPreference(null));
        Assert.Equal("GpuPreference=2;SwapEffectUpgradeEnable=1;", FortnitePotato.MergeGpuPreference("GpuPreference=1;SwapEffectUpgradeEnable=0;"));
        Assert.Equal("Other=1;GpuPreference=2;SwapEffectUpgradeEnable=1;", FortnitePotato.MergeGpuPreference("Other=1;GpuPreference=1;"));
    }

    [Fact] public void Sin_archivo_de_configuracion_avisa()
    {
        var p = new FortnitePotato(P("no-existe.ini"), P("s.json"), P("b.bak"), P("e.ini"), P("eb.bak"), P("w.json"), system: false);
        if (!FortnitePotato.IsRunning()) Assert.Throws<FileNotFoundException>(() => p.Apply());
        Assert.False(p.Applied);
    }

    [Fact] public void Los_cambios_son_unicos_y_no_tocan_seguridad_ni_archivos_de_instalacion()
    {
        Assert.Equal(FortnitePotato.Changes.Count, FortnitePotato.Changes.Select(c => (c.Section, c.Key)).Distinct().Count());
        Assert.All(FortnitePotato.Changes, c => { Assert.True(c.Section is Game or Scale); Assert.NotEmpty(c.Name); Assert.DoesNotContain(" ", c.Key); });
        Assert.DoesNotContain(FortnitePotato.Changes, c => c.Key.Contains("ResolutionSize", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(FortnitePotato.EngineChanges.Count, FortnitePotato.EngineChanges.Select(c => (c.Section, c.Key)).Distinct().Count());
        Assert.All(FortnitePotato.EngineChanges, c => { Assert.Equal("[SystemSettings]", c.Section); Assert.NotEmpty(c.Name); Assert.DoesNotContain(" ", c.Key); });
        Assert.DoesNotContain(FortnitePotato.EngineChanges, c => c.Key.Contains("MaxFPS", StringComparison.OrdinalIgnoreCase));
    }
}
