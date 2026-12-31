namespace Upo.FrameGen;

public enum PresentKind
{
    /// <summary>Todavía no llegó ningún fotograma del juego.</summary>
    Nothing,
    /// <summary>Se repite la última imagen presentada (el juego no ha dado un fotograma nuevo a tiempo).</summary>
    Repeat,
    /// <summary>Se muestra un fotograma real capturado del juego.</summary>
    Real,
    /// <summary>Se muestra un fotograma interpolado entre PrevSeq y CurSeq en el instante T (0..1).</summary>
    Interp,
}

/// <summary>Qué imagen toca presentar en este refresco de la pantalla.</summary>
public readonly record struct PresentPlan(PresentKind Kind, int PrevSeq, int CurSeq, float T);

/// <summary>
/// Decide, refresco a refresco de la pantalla, qué imagen presentar para insertar fotogramas intermedios entre los reales.
/// Secuencia por cada par (A, B) con n intermedios: A, interp(0.5), B, interp(0.5), C... (n = 1) o
/// A, interp(0.25), interp(0.5), interp(0.75), B... (n = 3). Sin estado de GPU: se prueba con enteros.
/// </summary>
public sealed class FramePacer
{
    private int _prevSeq;       // fotograma real que sirve de ancla (el último real presentado o la base del par en curso)
    private int _pendingReal;   // fotograma B del par en curso mientras se muestran sus intermedios (0 = ninguno)
    private int _interpShown;   // intermedios ya mostrados del par en curso
    private int _interpTotal;   // intermedios del par en curso
    private PresentPlan _last;  // última imagen efectiva (para Repeat)

    public int LastPresentedSeq { get; private set; }
    /// <summary>Fotograma real que sirve de ancla (A) del par en curso, o del último mostrado.</summary>
    public int PrevSeq => _prevSeq;
    /// <summary>Fotograma real B del par cuyos intermedios se están mostrando; 0 si no hay ninguno.</summary>
    public int PendingSeq => _pendingReal;

    public PresentPlan Next(int latestSeq, int interpCount)
    {
        if (_pendingReal != 0)
        {
            if (_interpShown < _interpTotal)
            {
                _interpShown++;
                _last = new(PresentKind.Interp, _prevSeq, _pendingReal, (float)_interpShown / (_interpTotal + 1));
                return _last;
            }
            // Ya se mostraron todos los intermedios: toca el fotograma real B.
            _prevSeq = _pendingReal; _pendingReal = 0; _interpShown = 0; _interpTotal = 0;
            LastPresentedSeq = _prevSeq;
            _last = new(PresentKind.Real, _prevSeq, _prevSeq, 0);
            return _last;
        }

        if (latestSeq == 0 || latestSeq <= _prevSeq)
        {
            if (_prevSeq == 0) return default; // Nothing
            return _last with { Kind = PresentKind.Repeat };
        }

        if (_prevSeq == 0 || latestSeq - _prevSeq >= 2 || interpCount <= 0)
        {
            // Primer fotograma, juego que ya va sobrado de FPS o que se saltó fotogramas: se muestra el último real tal cual.
            _prevSeq = latestSeq; _pendingReal = 0; _interpShown = 0; _interpTotal = 0;
            LastPresentedSeq = _prevSeq;
            _last = new(PresentKind.Real, _prevSeq, _prevSeq, 0);
            return _last;
        }

        // Par nuevo (A = _prevSeq, B = latestSeq): se empieza por el primer intermedio en este mismo refresco.
        _pendingReal = latestSeq; _interpTotal = interpCount; _interpShown = 1;
        _last = new(PresentKind.Interp, _prevSeq, _pendingReal, 1f / (interpCount + 1));
        return _last;
    }

    /// <summary>Cuántos fotogramas intermedios caben entre dos fotogramas reales según el refresco de la pantalla y el ritmo del juego.</summary>
    public static int InterpCount(TimeSpan tick, TimeSpan capture, int max)
    {
        if (max <= 0) return 0;
        var t = tick.TotalMilliseconds; var c = capture.TotalMilliseconds;
        if (t <= 0.01 || c <= 0.01) return 0;
        var n = (int)Math.Round(c / t, MidpointRounding.AwayFromZero) - 1;
        return Math.Clamp(n, 0, max);
    }
}
