// CRT look of the raster frame, ps_3_0 (the renderer falls back to managed when the GPU does not run 3.0).
// Ported from the wpf-app reference (Visualization/WpfApp.Framebuffer/Shaders/Crt.fx). Built by the RasterDisplay csproj
// target CompileRasterShaders with fxc; the .ps output is embedded, never committed.
// Used for the managed CRT settings: sharp-bilinear texel sampling, colour bleed (Look.z), saturation (Look.w), scanlines
// (Scanlines.x, period Scanlines.y texels). Curvature, bloom, glass and vignette are left at 0 (not in the managed look).
// Sampling: the input brush covers the picture rectangle only, so the sampler is addressed in picture UV via smp().
sampler2D S : register(s0);
float4 Dest : register(c0);   // x, y, w, h of the picture inside the element, in element UV
float4 P    : register(c1);   // texture width, height, display pixels per texel (x, y)
float4 Q    : register(c2);   // scanline strength, scanline period in texels, glow, glass/vignette
float4 R    : register(c3);   // curvature, brightness, colour bleed (chroma smear 0..1), saturation

float4 smp(float2 c) { return tex2D(S, Dest.xy + c * Dest.zw); }
float3 tap(float2 coord, float2 offset) { return smp(coord + offset).rgb; }

// antiderivative of b^2 with b = |2 frac(x) - 1| (the scanline profile); lets the profile be box-filtered per pixel
float scanIntegral(float x) { float v = 2 * frac(x) - 1; return floor(x) / 3 + (v * v * v + 1) / 6; }

float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float2 c = ((uv - Dest.xy) / Dest.zw) * 2 - 1;          // -1..1 across the picture
    float2 hs = 0.5 * P.xy * P.zw;                          // half the picture in display px
    // barrel distortion, edge midpoints unchanged. A curved tube bends a line by its physical distance from the centre,
    // so the x term is scaled by (height/width)^2; with plain -1..1 coordinates a 4:3 picture's sides bowed 1.78x too much.
    float2 kk = R.x * float2(hs.y * hs.y / (hs.x * hs.x), 1);
    float2 w = c * (1 + kk * c.yx * c.yx);
    float2 jd = 1 + kk * c.yx * c.yx;                       // Jacobian diagonal: dw.x/dc.x, dw.y/dc.y
    float2 jo = 2 * kk * c.x * c.y;                         // off-diagonal: dw.x/dc.y, dw.y/dc.x
    float2 grad = float2(length(float2(jd.x, jo.x) / hs), length(float2(jo.y, jd.y) / hs)); // |grad w| per display px
    float edge = 1 - max(abs(w.x), abs(w.y));               // 0 at the glass border, grows inwards
    float2 dist = (1 - abs(w)) / grad;                      // display px to the glass border, per axis
    float aa = saturate(min(dist.x, dist.y));               // 1 display pixel anti-aliased border on every side
    // underscan: shrink the content by the curvature so a black margin of glass surrounds the picture
    float2 wc = w * (1 + R.x);
    float2 t = (wc * 0.5 + 0.5) * P.xy;

    float2 s = max(P.zw / ((1 + R.x) * jd), 1);             // local display px per texel (the barrel compresses the edges)
    float2 r = 0.5 - 0.5 / s;
    float2 f = frac(t) - 0.5;
    float2 coord = (floor(t) + 0.5 + (f - clamp(f, -r, r)) * s) / P.xy;
    float3 sharp = smp(coord).rgb;

    float2 px = 1 / P.xy;                                   // one texel in texture UV
    // dot stretch: phosphor dots smear a little along the scan direction
    float3 smear = (tap(coord, float2(-px.x, 0)) + tap(coord, float2(px.x, 0))) * 0.5;
    float3 col = lerp(sharp, smear, 0.3 * Q.z);

    // composite video: chroma has far less bandwidth than luma, so colour smears horizontally (NTSC more than PAL)
    float3 chromaMix = sharp * 3 + (tap(coord, float2(-px.x, 0)) + tap(coord, float2(px.x, 0))) * 2
                     + tap(coord, float2(-2 * px.x, 0)) + tap(coord, float2(2 * px.x, 0));
    chromaMix /= 9;
    float3 yuvSharp = float3(dot(col, float3(0.299, 0.587, 0.114)), 0, 0);
    yuvSharp.y = 0.492 * (col.b - yuvSharp.x);
    yuvSharp.z = 0.877 * (col.r - yuvSharp.x);
    float ym = dot(chromaMix, float3(0.299, 0.587, 0.114));
    float2 uv2 = lerp(yuvSharp.yz, float2(0.492 * (chromaMix.b - ym), 0.877 * (chromaMix.r - ym)), R.z) * R.w;
    col = float3(yuvSharp.x + 1.140 * uv2.y, yuvSharp.x - 0.395 * uv2.x - 0.581 * uv2.y, yuvSharp.x + 2.032 * uv2.x);
    // bloom: bright texels light their surroundings (near halo and a wider, weaker one)
    float3 near = tap(coord, float2(px.x * 1.5, 0)) + tap(coord, float2(-px.x * 1.5, 0))
                + tap(coord, float2(0, px.y * 1.5)) + tap(coord, float2(0, -px.y * 1.5));
    float3 far = tap(coord, float2(px.x * 3.5, px.y * 2)) + tap(coord, float2(-px.x * 3.5, px.y * 2))
               + tap(coord, float2(px.x * 3.5, -px.y * 2)) + tap(coord, float2(-px.x * 3.5, -px.y * 2));
    col += near * 0.16 * Q.z + far * 0.09 * Q.z;

    // outside the picture (underscan margin) there is only glass; 1 px anti-aliased edge (a coloured border would stair-step)
    float2 inPic = saturate((1 - abs(wc)) / ((1 + R.x) * grad) + 0.5);
    col *= inPic.x * inPic.y;

    // scanlines: b^2 (b = 0 at scanline centre, 1 between lines) averaged over the pixel's height, so lines only 2-3 px
    // tall do not beat against the pixel grid (moire bands); fy = scanlines per display px at this point
    float fy = max((1 + R.x) * jd.y / (P.w * Q.y), 0.02);
    float y = t.y / Q.y;
    col *= 1 - Q.x * (scanIntegral(y + fy * 0.5) - scanIntegral(y - fy * 0.5)) / fy;
    col *= 1 - Q.w * dot(c, c) * 0.5;                       // vignette

    // glass: the raster is never pure black, the rim catches light, and a soft reflection sits top-left
    float2 rp = c - float2(-0.55, -0.65);
    float reflection = pow(saturate(1 - dot(rp, rp) * 1.4), 2);
    float rim = 1 - smoothstep(0, 0.045, edge);
    col += Q.w * (0.035 + 0.10 * rim + 0.07 * reflection);

    return float4(saturate(col * R.y) * aa, 1);             // opaque: the margin around the picture is black
}
