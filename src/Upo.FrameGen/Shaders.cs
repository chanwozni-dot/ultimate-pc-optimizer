namespace Upo.FrameGen;

/// <summary>
/// Código HLSL del interpolador. Cuatro pasadas de cómputo calculan el campo de movimiento entre dos fotogramas
/// (luma a 1/4 → búsqueda gruesa por bloques → refinado a resolución completa → suavizado que respeta bordes de movimiento)
/// y una pasada de píxel mezcla los dos fotogramas compensando el movimiento en el instante t.
/// </summary>
internal static class Shaders
{
    /// <summary>Estructuras y constantes comunes: SrcSize = (ancho, alto, 1/ancho, 1/alto).</summary>
    private const string Common = """
        cbuffer Geo : register(b0) { float4 SrcSize; float4 GridA; float4 GridB; }
        static const float3 LumaW = float3(0.299, 0.587, 0.114);
        """;

    /// <summary>Baja los dos fotogramas a 1/4 de resolución en gris (media de 4×4). GridA.xy = tamaño a 1/4.</summary>
    public const string Luma = Common + """

        Texture2D<float4> PrevFull : register(t0);
        Texture2D<float4> CurFull : register(t1);
        RWTexture2D<float> LumaPrev : register(u0);
        RWTexture2D<float> LumaCur : register(u1);

        [numthreads(8, 8, 1)]
        void CSLuma(uint3 id : SV_DispatchThreadID)
        {
            int2 q = (int2)id.xy;
            if (q.x >= (int)GridA.x || q.y >= (int)GridA.y) return;
            int w = (int)SrcSize.x, h = (int)SrcSize.y;
            float sp = 0, sc = 0;
            for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
            {
                int2 p = clamp(q * 4 + int2(x, y), int2(0, 0), int2(w - 1, h - 1));
                int3 pp = int3(p, 0);
                sp += dot(PrevFull.Load(pp).rgb, LumaW);
                sc += dot(CurFull.Load(pp).rgb, LumaW);
            }
            LumaPrev[q] = sp * (1.0 / 16.0);
            LumaCur[q] = sc * (1.0 / 16.0);
        }
        """;

    /// <summary>
    /// Búsqueda gruesa: cada bloque de 8×8 a 1/4 (32×32 píxeles reales) recorre ±10 píxeles a 1/4 (±40 reales por fotograma)
    /// y se queda con el desplazamiento de menor SAD. GridA = (qw, qh, bloquesX, bloquesY).
    /// </summary>
    public const string Coarse = Common + """

        Texture2D<float> LumaPrev : register(t0);
        Texture2D<float> LumaCur : register(t1);
        RWTexture2D<float4> MvCoarse : register(u0);
        static const int SEARCH_Q = 10;
        static const int BLOCK_Q = 8;

        [numthreads(8, 8, 1)]
        void CSCoarse(uint3 id : SV_DispatchThreadID)
        {
            int bx = (int)id.x, by = (int)id.y;
            if (bx >= (int)GridA.z || by >= (int)GridA.w) return;
            int qw = (int)GridA.x, qh = (int)GridA.y;
            int2 org = int2(bx * BLOCK_Q, by * BLOCK_Q);
            float best = 1e9; int bdx = 0, bdy = 0;
            for (int dy = -SEARCH_Q; dy <= SEARCH_Q; dy++)
            for (int dx = -SEARCH_Q; dx <= SEARCH_Q; dx++)
            {
                float sad = 0;
                for (int y = 0; y < BLOCK_Q; y++)
                for (int x = 0; x < BLOCK_Q; x++)
                {
                    int2 pc = clamp(org + int2(x, y), int2(0, 0), int2(qw - 1, qh - 1));
                    int2 pp = clamp(pc - int2(dx, dy), int2(0, 0), int2(qw - 1, qh - 1));
                    sad += abs(LumaCur.Load(int3(pc, 0)) - LumaPrev.Load(int3(pp, 0)));
                }
                sad += (abs(dx) + abs(dy)) * 0.02;
                if (sad < best) { best = sad; bdx = dx; bdy = dy; }
            }
            MvCoarse[uint2(bx, by)] = float4(bdx, bdy, best / (BLOCK_Q * BLOCK_Q), 1);
        }
        """;

    /// <summary>
    /// Refinado a resolución completa en bloques de 8×8: parte del vector grueso (×4) y prueba ±2 píxeles alrededor.
    /// GridA.zw = bloques gruesos (para leer el vector de partida); GridB.xy = bloques finos.
    /// </summary>
    public const string Refine = Common + """

        Texture2D<float4> PrevFull : register(t0);
        Texture2D<float4> CurFull : register(t1);
        Texture2D<float4> MvCoarseTex : register(t2);
        RWTexture2D<float4> MvFine : register(u0);
        static const int BLOCK = 8;
        static const int REFINE = 2;

        [numthreads(8, 8, 1)]
        void CSRefine(uint3 id : SV_DispatchThreadID)
        {
            int bx = (int)id.x, by = (int)id.y;
            if (bx >= (int)GridB.x || by >= (int)GridB.y) return;
            int w = (int)SrcSize.x, h = (int)SrcSize.y;
            int2 cb = clamp(int2(bx * BLOCK + BLOCK / 2, by * BLOCK + BLOCK / 2) / 32, int2(0, 0), int2((int)GridA.z - 1, (int)GridA.w - 1));
            float2 c = MvCoarseTex.Load(int3(cb, 0)).xy;
            int2 d0 = int2(round(c.x), round(c.y)) * 4;
            int2 org = int2(bx * BLOCK, by * BLOCK);
            float best = 1e9; int2 bd = d0;
            for (int oy = -REFINE; oy <= REFINE; oy++)
            for (int ox = -REFINE; ox <= REFINE; ox++)
            {
                int2 d = d0 + int2(ox, oy);
                float sad = 0;
                for (int y = 0; y < BLOCK; y++)
                for (int x = 0; x < BLOCK; x++)
                {
                    int2 pc = clamp(org + int2(x, y), int2(0, 0), int2(w - 1, h - 1));
                    int2 pp = clamp(pc - d, int2(0, 0), int2(w - 1, h - 1));
                    sad += dot(abs(CurFull.Load(int3(pc, 0)).rgb - PrevFull.Load(int3(pp, 0)).rgb), LumaW);
                }
                sad += (abs(ox) + abs(oy)) * 0.01;
                if (sad < best) { best = sad; bd = d; }
            }
            MvFine[uint2(bx, by)] = float4(bd.x, bd.y, best / (BLOCK * BLOCK), 1);
        }
        """;

    /// <summary>
    /// Suavizado 3×3 que da más peso a los vecinos con un vector parecido y con poco error: quita el aspecto de bloques
    /// sin mezclar objetos que se mueven distinto. Conserva el error del bloque central para detectar oclusiones.
    /// </summary>
    public const string Smooth = Common + """

        Texture2D<float4> MvFineTex : register(t0);
        RWTexture2D<float4> MvOut : register(u0);

        [numthreads(8, 8, 1)]
        void CSSmooth(uint3 id : SV_DispatchThreadID)
        {
            int bx = (int)id.x, by = (int)id.y;
            int gw = (int)GridB.x, gh = (int)GridB.y;
            if (bx >= gw || by >= gh) return;
            float4 c = MvFineTex.Load(int3(int2(bx, by), 0));
            float2 sum = 0; float wsum = 0;
            for (int oy = -1; oy <= 1; oy++)
            for (int ox = -1; ox <= 1; ox++)
            {
                int2 p = clamp(int2(bx + ox, by + oy), int2(0, 0), int2(gw - 1, gh - 1));
                float4 n = MvFineTex.Load(int3(p, 0));
                float2 diff = n.xy - c.xy;
                float w = 1.0 / (1.0 + dot(diff, diff) * 0.02 + n.z * 30.0);
                sum += n.xy * w; wsum += w;
            }
            MvOut[uint2(bx, by)] = float4(sum / wsum, c.z, 1);
        }
        """;

    /// <summary>Triángulo a pantalla completa: sin búfer de vértices, se generan las tres esquinas con SV_VertexID.</summary>
    public const string FullscreenVS = """
        struct VSOut { float4 Pos : SV_POSITION; float2 Uv : TEXCOORD0; };
        VSOut VSMain(uint id : SV_VertexID)
        {
            float2 p = float2((id << 1) & 2, id & 2);
            VSOut o;
            o.Pos = float4(p.x * 2.0 - 1.0, 1.0 - p.y * 2.0, 0, 1);
            o.Uv = p;
            return o;
        }
        """;

    public const string BlitPS = """
        Texture2D<float4> Src : register(t0);
        SamplerState Smp : register(s0);
        float4 PSMain(float4 pos : SV_POSITION, float2 uv : TEXCOORD0) : SV_Target
        {
            return float4(Src.SampleLevel(Smp, uv, 0).rgb, 1);
        }
        """;

    /// <summary>
    /// Fotograma intermedio en el instante t: cada píxel toma el anterior en (x − d·t) y el actual en (x + d·(1−t)).
    /// Donde el emparejamiento tiene mucho error (oclusión, algo que aparece) se mezcla sin movimiento.
    /// Params = (t, 1/ancho, 1/alto, 0); ErrorRange = (error bajo, error alto, 0, 0).
    /// </summary>
    public const string InterpPS = """
        cbuffer InterpParams : register(b0) { float4 Params; float4 ErrorRange; }
        Texture2D<float4> Prev : register(t0);
        Texture2D<float4> Cur : register(t1);
        Texture2D<float4> Mv : register(t2);
        SamplerState Smp : register(s0);
        float4 PSMain(float4 pos : SV_POSITION, float2 uv : TEXCOORD0) : SV_Target
        {
            float t = Params.x;
            float2 inv = Params.yz;
            float4 m = Mv.SampleLevel(Smp, uv, 0);
            float2 d = m.xy;
            float3 a = Prev.SampleLevel(Smp, uv - d * t * inv, 0).rgb;
            float3 b = Cur.SampleLevel(Smp, uv + d * (1.0 - t) * inv, 0).rgb;
            float3 mc = lerp(a, b, t);
            float3 naive = lerp(Prev.SampleLevel(Smp, uv, 0).rgb, Cur.SampleLevel(Smp, uv, 0).rgb, t);
            float w = saturate((m.z - ErrorRange.x) / (ErrorRange.y - ErrorRange.x));
            return float4(lerp(mc, naive, w), 1);
        }
        """;
}
