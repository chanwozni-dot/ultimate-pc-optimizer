using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace Upo.FrameGen;

/// <summary>
/// Interpolador de fotogramas sobre Direct3D 11. <see cref="Analyze"/> calcula una vez el campo de movimiento entre dos
/// fotogramas consecutivos; <see cref="DrawInterpolated"/> dibuja el intermedio en el instante t (0..1) y
/// <see cref="DrawBlit"/> copia un fotograma real escalándolo al destino.
/// </summary>
public sealed class FrameInterpolator : IDisposable
{
    /// <summary>Error medio por píxel (0..1) a partir del cual se deja de confiar en el movimiento.</summary>
    public const float ErrorLo = 0.04f, ErrorHi = 0.10f;
    private const int Block = 8;

    private readonly ID3D11Device _device;
    private readonly ID3D11VertexShader _vs;
    private readonly ID3D11PixelShader _psBlit, _psInterp;
    private readonly ID3D11ComputeShader _csLuma, _csCoarse, _csRefine, _csSmooth;
    private readonly ID3D11SamplerState _linear;
    private readonly ID3D11Buffer _geo, _interpParams;

    private ID3D11Texture2D? _lumaPrev, _lumaCur, _mvCoarse, _mvFine, _mvSmooth;
    private ID3D11ShaderResourceView? _lumaPrevSrv, _lumaCurSrv, _mvCoarseSrv, _mvFineSrv, _mvSmoothSrv;
    private ID3D11UnorderedAccessView? _lumaPrevUav, _lumaCurUav, _mvCoarseUav, _mvFineUav, _mvSmoothUav;
    private int _w, _h, _qw, _qh, _cbw, _cbh, _fw, _fh;

    public int Width => _w;
    public int Height => _h;

    public FrameInterpolator(ID3D11Device device, int width, int height)
    {
        _device = device;
        _vs = device.CreateVertexShader(Compile(Shaders.FullscreenVS, "VSMain", "vs_5_0"));
        _psBlit = device.CreatePixelShader(Compile(Shaders.BlitPS, "PSMain", "ps_5_0"));
        _psInterp = device.CreatePixelShader(Compile(Shaders.InterpPS, "PSMain", "ps_5_0"));
        _csLuma = device.CreateComputeShader(Compile(Shaders.Luma, "CSLuma", "cs_5_0"));
        _csCoarse = device.CreateComputeShader(Compile(Shaders.Coarse, "CSCoarse", "cs_5_0"));
        _csRefine = device.CreateComputeShader(Compile(Shaders.Refine, "CSRefine", "cs_5_0"));
        _csSmooth = device.CreateComputeShader(Compile(Shaders.Smooth, "CSSmooth", "cs_5_0"));
        _linear = device.CreateSamplerState(new SamplerDescription
        {
            Filter = Filter.MinMagMipLinear, AddressU = TextureAddressMode.Clamp, AddressV = TextureAddressMode.Clamp, AddressW = TextureAddressMode.Clamp,
            MipLODBias = 0, MaxAnisotropy = 1, ComparisonFunc = ComparisonFunction.Never, MinLOD = 0, MaxLOD = float.MaxValue,
        });
        _geo = device.CreateBuffer(48, BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write, ResourceOptionFlags.None, 0);
        _interpParams = device.CreateBuffer(32, BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write, ResourceOptionFlags.None, 0);
        Resize(width, height);
    }

    private static Blob Compile(string source, string entry, string profile)
    {
        var result = Compiler.Compile(source, entry, "framegen.hlsl", profile, out Blob blob, out Blob errors);
        if (!result.Success || blob is null)
        {
            var detail = errors?.AsString()?.Trim() ?? result.ToString();
            errors?.Dispose();
            throw new InvalidOperationException($"No se pudo compilar {entry} ({profile}): {detail}");
        }
        errors?.Dispose();
        return blob;
    }

    /// <summary>Rehace los recursos internos cuando cambia el tamaño de la ventana capturada.</summary>
    public void Resize(int width, int height)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "El tamaño debe ser positivo.");
        ReleaseResources();
        _w = width; _h = height;
        _qw = Math.Max(1, (width + 3) / 4); _qh = Math.Max(1, (height + 3) / 4);
        _cbw = Math.Max(1, (_qw + Block - 1) / Block); _cbh = Math.Max(1, (_qh + Block - 1) / Block);
        _fw = Math.Max(1, (width + Block - 1) / Block); _fh = Math.Max(1, (height + Block - 1) / Block);
        _lumaPrev = Make(Format.R32_Float, _qw, _qh); _lumaCur = Make(Format.R32_Float, _qw, _qh);
        _mvCoarse = Make(Format.R16G16B16A16_Float, _cbw, _cbh);
        _mvFine = Make(Format.R16G16B16A16_Float, _fw, _fh); _mvSmooth = Make(Format.R16G16B16A16_Float, _fw, _fh);
        _lumaPrevSrv = _device.CreateShaderResourceView(_lumaPrev, null); _lumaCurSrv = _device.CreateShaderResourceView(_lumaCur, null);
        _mvCoarseSrv = _device.CreateShaderResourceView(_mvCoarse, null); _mvFineSrv = _device.CreateShaderResourceView(_mvFine, null); _mvSmoothSrv = _device.CreateShaderResourceView(_mvSmooth, null);
        _lumaPrevUav = _device.CreateUnorderedAccessView(_lumaPrev, null); _lumaCurUav = _device.CreateUnorderedAccessView(_lumaCur, null);
        _mvCoarseUav = _device.CreateUnorderedAccessView(_mvCoarse, null); _mvFineUav = _device.CreateUnorderedAccessView(_mvFine, null); _mvSmoothUav = _device.CreateUnorderedAccessView(_mvSmooth, null);
    }

    private ID3D11Texture2D Make(Format format, int w, int h) => _device.CreateTexture2D(new Texture2DDescription
    {
        Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = format, SampleDescription = new SampleDescription(1, 0),
        Usage = ResourceUsage.Default, BindFlags = BindFlags.ShaderResource | BindFlags.UnorderedAccess, CPUAccessFlags = CpuAccessFlags.None, MiscFlags = ResourceOptionFlags.None,
    });

    /// <summary>Calcula el campo de movimiento de Prev a Cur. Prev y Cur son vistas SRV de texturas BGRA del mismo tamaño.</summary>
    public void Analyze(ID3D11DeviceContext ctx, ID3D11ShaderResourceView prev, ID3D11ShaderResourceView cur)
    {
        WriteGeo(ctx);
        ctx.CSSetConstantBuffer(0, _geo);

        ctx.CSSetShader(_csLuma);
        ctx.CSSetShaderResource(0, prev); ctx.CSSetShaderResource(1, cur);
        ctx.CSSetUnorderedAccessView(0, _lumaPrevUav!, uint.MaxValue); ctx.CSSetUnorderedAccessView(1, _lumaCurUav!, uint.MaxValue);
        ctx.Dispatch((uint)((_qw + 7) / 8), (uint)((_qh + 7) / 8), 1);
        UnbindCompute(ctx);

        ctx.CSSetShader(_csCoarse);
        ctx.CSSetShaderResource(0, _lumaPrevSrv!); ctx.CSSetShaderResource(1, _lumaCurSrv!);
        ctx.CSSetUnorderedAccessView(0, _mvCoarseUav!, uint.MaxValue);
        ctx.Dispatch((uint)((_cbw + 7) / 8), (uint)((_cbh + 7) / 8), 1);
        UnbindCompute(ctx);

        ctx.CSSetShader(_csRefine);
        ctx.CSSetShaderResource(0, prev); ctx.CSSetShaderResource(1, cur); ctx.CSSetShaderResource(2, _mvCoarseSrv!);
        ctx.CSSetUnorderedAccessView(0, _mvFineUav!, uint.MaxValue);
        ctx.Dispatch((uint)((_fw + 7) / 8), (uint)((_fh + 7) / 8), 1);
        UnbindCompute(ctx);

        ctx.CSSetShader(_csSmooth);
        ctx.CSSetShaderResource(0, _mvFineSrv!);
        ctx.CSSetUnorderedAccessView(0, _mvSmoothUav!, uint.MaxValue);
        ctx.Dispatch((uint)((_fw + 7) / 8), (uint)((_fh + 7) / 8), 1);
        UnbindCompute(ctx);
        ctx.CSSetShader(null!);
    }

    private void WriteGeo(ID3D11DeviceContext ctx)
    {
        Span<float> g = stackalloc float[12];
        g[0] = _w; g[1] = _h; g[2] = 1f / _w; g[3] = 1f / _h;
        g[4] = _qw; g[5] = _qh; g[6] = _cbw; g[7] = _cbh;
        g[8] = _fw; g[9] = _fh; g[10] = 0; g[11] = 0;
        WriteFloats(ctx, _geo, g);
    }

    private static void UnbindCompute(ID3D11DeviceContext ctx)
    {
        ctx.CSSetShaderResource(0, null!); ctx.CSSetShaderResource(1, null!); ctx.CSSetShaderResource(2, null!);
        ctx.CSSetUnorderedAccessView(0, null!, 0); ctx.CSSetUnorderedAccessView(1, null!, 0);
    }

    /// <summary>Copia un fotograma real en el destino (la ventana superpuesta), escalándolo si hace falta.</summary>
    public void DrawBlit(ID3D11DeviceContext ctx, ID3D11ShaderResourceView source, ID3D11RenderTargetView target, int targetWidth, int targetHeight)
    {
        BeginDraw(ctx, target, targetWidth, targetHeight);
        ctx.PSSetShader(_psBlit);
        ctx.PSSetShaderResource(0, source);
        ctx.Draw(3, 0);
        EndDraw(ctx);
    }

    /// <summary>Dibuja el fotograma intermedio t (0..1) entre Prev y Cur usando el último campo de movimiento de <see cref="Analyze"/>.</summary>
    public void DrawInterpolated(ID3D11DeviceContext ctx, ID3D11ShaderResourceView prev, ID3D11ShaderResourceView cur, float t, ID3D11RenderTargetView target, int targetWidth, int targetHeight)
    {
        Span<float> p = stackalloc float[8];
        p[0] = t; p[1] = 1f / _w; p[2] = 1f / _h; p[3] = 0;
        p[4] = ErrorLo; p[5] = ErrorHi; p[6] = 0; p[7] = 0;
        WriteFloats(ctx, _interpParams, p);
        BeginDraw(ctx, target, targetWidth, targetHeight);
        ctx.PSSetConstantBuffer(0, _interpParams);
        ctx.PSSetShader(_psInterp);
        ctx.PSSetShaderResource(0, prev); ctx.PSSetShaderResource(1, cur); ctx.PSSetShaderResource(2, _mvSmoothSrv!);
        ctx.Draw(3, 0);
        EndDraw(ctx);
    }

    private void BeginDraw(ID3D11DeviceContext ctx, ID3D11RenderTargetView target, int width, int height)
    {
        ctx.OMSetRenderTargets(target, null);
        ctx.RSSetViewport(new Viewport(0, 0, width, height, 0, 1));
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.VSSetShader(_vs);
        ctx.PSSetSampler(0, _linear);
    }

    private static void EndDraw(ID3D11DeviceContext ctx)
    {
        ctx.PSSetShaderResource(0, null!); ctx.PSSetShaderResource(1, null!); ctx.PSSetShaderResource(2, null!);
        ctx.PSSetConstantBuffer(0, null!);
    }

    private static unsafe void WriteFloats(ID3D11DeviceContext ctx, ID3D11Buffer buffer, ReadOnlySpan<float> values)
    {
        var mapped = ctx.Map(buffer, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        var p = (float*)mapped.DataPointer;
        for (var i = 0; i < values.Length; i++) p[i] = values[i];
        ctx.Unmap(buffer, 0);
    }

    private void ReleaseResources()
    {
        _lumaPrevSrv?.Dispose(); _lumaCurSrv?.Dispose(); _mvCoarseSrv?.Dispose(); _mvFineSrv?.Dispose(); _mvSmoothSrv?.Dispose();
        _lumaPrevUav?.Dispose(); _lumaCurUav?.Dispose(); _mvCoarseUav?.Dispose(); _mvFineUav?.Dispose(); _mvSmoothUav?.Dispose();
        _lumaPrev?.Dispose(); _lumaCur?.Dispose(); _mvCoarse?.Dispose(); _mvFine?.Dispose(); _mvSmooth?.Dispose();
        _lumaPrevSrv = _lumaCurSrv = _mvCoarseSrv = _mvFineSrv = _mvSmoothSrv = null;
        _lumaPrevUav = _lumaCurUav = _mvCoarseUav = _mvFineUav = _mvSmoothUav = null;
        _lumaPrev = _lumaCur = _mvCoarse = _mvFine = _mvSmooth = null;
    }

    public void Dispose()
    {
        ReleaseResources();
        _vs.Dispose(); _psBlit.Dispose(); _psInterp.Dispose();
        _csLuma.Dispose(); _csCoarse.Dispose(); _csRefine.Dispose(); _csSmooth.Dispose();
        _linear.Dispose(); _geo.Dispose(); _interpParams.Dispose();
    }
}
