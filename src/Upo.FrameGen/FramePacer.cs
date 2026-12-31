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
/// Decide, refresco a refresco de la pantalla, qué imagen presentar para multiplicar los FPS del juego por un factor
/// entero universal (×2, ×3 o ×4), sea cual sea el monitor, la gráfica o el juego. Entre dos fotogramas reales
/// consecutivos A y B separados por n refrescos inserta (factor − 1) intermedios en k/factor; si la pantalla no tiene
/// refrescos libres suficientes para todos (el resultado pedido supera los Hz del monitor), rellena los huecos que hay:
/// el resultado queda limitado por la pantalla. Sin estado de GPU: se prueba con enteros.
/// </summary>
public sealed class FramePacer
{
    public const int MinMultiplier = 2, MaxMultiplier = 4;

    private int _prevSeq;       // fotograma real que sirve de ancla (el último real presentado o la base del par en curso)
    private int _pendingReal;   // fotograma B del par en curso mientras se muestran sus intermedios (0 = ninguno)
    private int _interpShown;   // intermedios ya mostrados del par en curso
    private int _interpTotal;   // intermedios del par en curso
    private PresentPlan _last;  // última imagen efectiva (para Repeat)
    private int _tick;          // refrescos vistos desde que se creó el emparejador
    private int _seenLatest;    // último seq de captura observado
    private int _lastNewTick;   // refresco en el que se observó por última vez un seq nuevo

    public int LastPresentedSeq { get; private set; }
    /// <summary>Fotograma real que sirve de ancla (A) del par en curso, o del último mostrado.</summary>
    public int PrevSeq => _prevSeq;
    /// <summary>Fotograma real B del par cuyos intermedios se están mostrando; 0 si no hay ninguno.</summary>
    public int PendingSeq => _pendingReal;

    /// <summary>
    /// Se llama una vez por refresco de la pantalla mientras el juego está en primer plano.
    /// <paramref name="latestSeq"/> es el último fotograma real capturado (0 si aún no hay ninguno) y
    /// <paramref name="multiplier"/> el factor entero (2 = duplicar, 3 = triplicar, 4 = cuadruplicar).
    /// </summary>
    public PresentPlan Next(int latestSeq, int multiplier)
    {
        var tick = ++_tick;
        var gap = 0; // refrescos entre la llegada del fotograma anterior y la de este
        if (latestSeq != _seenLatest)
        {
            if (_seenLatest != 0) gap = tick - _lastNewTick;
            _seenLatest = latestSeq; _lastNewTick = tick;
        }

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

        // Huecos libres entre la llegada de A y la de B: el último es para B, los demás (gap − 1) pueden llevar intermedios.
        var wanted = multiplier - 1;
        var slots = gap - 1;
        if (_prevSeq == 0 || latestSeq - _prevSeq >= 2 || wanted <= 0 || slots <= 0)
        {
            // Primer fotograma, fotogramas saltados, sin multiplicador o juego más rápido que la pantalla: real tal cual.
            _prevSeq = latestSeq; _pendingReal = 0; _interpShown = 0; _interpTotal = 0;
            LastPresentedSeq = _prevSeq;
            _last = new(PresentKind.Real, _prevSeq, _prevSeq, 0);
            return _last;
        }

        // Par nuevo (A = _prevSeq, B = latestSeq): se empieza por el primer intermedio en este mismo refresco.
        var count = Math.Min(wanted, slots);
        _pendingReal = latestSeq; _interpTotal = count; _interpShown = 1;
        _last = new(PresentKind.Interp, _prevSeq, _pendingReal, 1f / (count + 1));
        return _last;
    }
}
