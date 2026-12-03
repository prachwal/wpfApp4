// Sharp bilinear scaling of the raster frame, ps_2_0 (WPF's software fallback runs 2.0).
// Ported from the wpf-app reference (Visualization/WpfApp.Framebuffer/Shaders/SharpScale.fx). Built by the RasterDisplay
// csproj target CompileRasterShaders with fxc; the .ps output is embedded, never committed.
// Sampling: the input brush covers the picture rectangle only, so the sampler is addressed in picture UV via smp().
sampler2D S : register(s0);
float4 Dest : register(c0);   // x, y, w, h of the picture inside the element, in element UV
float4 P    : register(c1);   // texture width, height, display pixels per texel (x, y)
float4 Q    : register(c2);   // scanline strength, scanline period in texels, unused, unused

float4 smp(float2 c) { return tex2D(S, Dest.xy + c * Dest.zw); }

float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float2 local = (uv - Dest.xy) / Dest.zw;
    float2 o = step(0, local) * step(local, 1);
    float inside = o.x * o.y;

    float2 t = local * P.xy;
    float2 s = max(P.zw, 1);
    float2 r = 0.5 - 0.5 / s;                 // sharp (unfiltered) part of each texel
    float2 f = frac(t) - 0.5;
    float2 coord = (floor(t) + 0.5 + (f - clamp(f, -r, r)) * s) / P.xy;
    float4 c = smp(coord);

    float d = abs(frac(t.y / Q.y) - 0.5) * 2;  // 0 at band centre, 1 at band edge
    c.rgb *= 1 - Q.x * d * d;
    return float4(c.rgb * inside, 1);          // opaque: the margin around the picture is black
}
