// Compact lens/expanded-radius gradient and chromatic split adapted from
// iishen717/GlassDesk, commit 737b8dc1737e029b292c4348f7d2254b290da971,
// src/GlassDesk.UI/Effects/TransitionGlass.hlsl and AndroidLiquidGlassRenderer.cs.
// Original lens: Kyant0/AndroidLiquidGlass, Copyright 2025 Kyant, Apache-2.0.
// See docs/third-party/glassdesk/NOTICE.md for provenance and local changes.
// The existing outline, lighting pass, Gaussian post-filter and live capture
// remain owned by DockForWindows. This pass changes background optics only.
sampler2D Background : register(s0);
sampler2D ClearBackground : register(s1);
float2 SourceSize : register(c0);
float2 PlateOrigin : register(c1);
float2 PlateSize : register(c2);
float2 Shape : register(c3); // radius percent, refraction strength
float2 Material : register(c4); // physical pixels per DIP, soft frosting
float2 Texture : register(c5);
float2 WorldOrigin : register(c6);
float2 Lighting : register(c7); // strength, narrow feather width in DIP
float2 Sides : register(c8);
#ifdef CONTROL_CENTER_LIGHTING
static const float LightingOnly = 1;
#else
float LightingOnly : register(c9);
#endif
float2 Tint : register(c10);
float2 ControlProfile : register(c11); // settings controls: padded input flag, outline exponent
float4 BubbleTail : register(c13); // x: edge (0=none,1=bottom,2=top,3=left,4=right), y: centerPx, z: halfWidthPx, w: heightPx

float4 main(float2 uv : TEXCOORD) : COLOR
{
    if (ControlProfile.x > .5) uv = (PlateOrigin + uv * PlateSize) / SourceSize;
    float2 pixel = uv * SourceSize;
    float2 p = pixel - PlateOrigin - PlateSize * .5;
    float fraction = saturate(Shape.x / 100);
    float n = 3 - pow(fraction, 8);
    if (ControlProfile.y >= 2) n = ControlProfile.y;
    else if (ControlProfile.x > .5) n = 3;
    float radius = min(PlateSize.x, PlateSize.y) * .5 * fraction;
    float2 q = abs(p) - (PlateSize * .5 - radius);
    float2 normal;
    float distance;
    if (ControlProfile.y == 1.25 && fraction >= .995)
    {
        bool horiz = PlateSize.x >= PlateSize.y;
        float w = (horiz ? PlateSize.x : PlateSize.y) * .5;
        float h = (horiz ? PlateSize.y : PlateSize.x) * .5;
        float ax = horiz ? abs(p.x) : abs(p.y);
        float ay = horiz ? abs(p.y) : abs(p.x);
        const float ca = 0.81411552, sa = 0.58070296;
        float r = h * 0.98600000;
        float join = h * 1.06515985;
        float ah = h * 0.22663936, bh = h * -0.02935726;
        float reach = r * (1.0 - sa) + join;
        float2 nLocal;
        if (w <= reach + .01)
        {
            float xC0 = max(0, w - h);
            if (ax <= xC0) { nLocal = float2(0, 1); distance = ay - h; }
            else { float2 d0 = float2(ax - xC0, ay); float l0 = max(length(d0), .0001); nLocal = d0 / l0; distance = l0 - h; }
        }
        else
        {
            float x0 = w - reach, xC = w - r;
            if (ax <= x0)
            {
                nLocal = float2(0, 1);
                distance = ay - h;
            }
            else if ((ax - xC) * ca - ay * sa >= 0)
            {
                float2 dC = float2(ax - xC, ay);
                float len = max(length(dC), .0001);
                nLocal = dC / len;
                distance = len - r;
            }
            else
            {
                float invJ = 1.0 / max(join, 1e-4);
                float s = saturate((ax - x0) * invJ);
                [unroll] for (int it = 0; it < 4; it++)
                {
                    float s2 = s * s, s3 = s2 * s, s4 = s2 * s2;
                    float cy = h - (ah * s4 + bh * s4 * s);
                    float yp = (4.0 * ah * s3 + 5.0 * bh * s4) * invJ;
                    float ypp = (12.0 * ah * s2 + 20.0 * bh * s3) * (invJ * invJ);
                    float f = (ax - (x0 + join * s)) - yp * (ay - cy);
                    float df = (-1.0 - ypp * (ay - cy) - yp * yp) * join;
                    s = saturate(s - f / min(-0.25 * join, df));
                }
                float s2 = s * s, s3 = s2 * s, s4 = s2 * s2;
                float cy = h - (ah * s4 + bh * s4 * s);
                float yp = (4.0 * ah * s3 + 5.0 * bh * s4) * invJ;
                float2 g = float2(yp, 1.0);
                nLocal = g / length(g);
                distance = dot(float2(ax - (x0 + join * s), ay - cy), nLocal);
            }
        }
        float sx = p.x < 0 ? -1 : 1, sy = p.y < 0 ? -1 : 1;
        normal = horiz ? float2(nLocal.x * sx, nLocal.y * sy) : float2(nLocal.y * sx, nLocal.x * sy);
    }
    else
    {
        if (q.x > 0 && q.y > 0)
        {
            float norm = pow(pow(q.x, n) + pow(q.y, n), 1 / n);
            normal = pow(max(q / max(norm, .001), .0001), n - 1);
            float len = max(length(normal), .001);
            normal /= len;
            distance = (norm - radius) / len;
        }
        else if (q.x > q.y) { normal = float2(1, 0); distance = q.x - radius; }
        else { normal = float2(0, 1); distance = q.y - radius; }
        if (ControlProfile.y == 1.5 && q.x > 0 && q.y > 0)
        {
            float a=.055,s=tan(a),r=radius*s/(3*(1-cos(a))+s*(1-sin(a)));
            float join=radius-r+r*sin(a),b=r*(1-cos(a)),k=b/max(join*join*join,.00001);
            if(min(q.x,q.y)<join){float t=min(q.x,q.y),slope=3*k*t*t;
                float2 g=q.x<q.y?float2(slope,1):float2(1,slope);float len=length(g);
                normal=g/len;distance=(max(q.x,q.y)-radius+k*t*t*t)/len;
            }else{float2 g=q-(radius-r);normal=normalize(g);distance=length(g)-r;}
        }
        normal *= sign(p);
    }
    float sideMask = 1;
    if (BubbleTail.x > .5 && BubbleTail.z > .5 && BubbleTail.w > .5)
    {
        float edge = BubbleTail.x;
        float hw = BubbleTail.z, th = BubbleTail.w;
        float u, v;
        float2 eU, eV;
        if (edge < 1.5)      { u = pixel.x - BubbleTail.y; v = pixel.y - (PlateOrigin.y + PlateSize.y); eU = float2(1, 0); eV = float2(0, 1); }
        else if (edge < 2.5) { u = pixel.x - BubbleTail.y; v = PlateOrigin.y - pixel.y;                 eU = float2(1, 0); eV = float2(0, -1); }
        else if (edge < 3.5) { u = pixel.y - BubbleTail.y; v = PlateOrigin.x - pixel.x;                 eU = float2(0, 1); eV = float2(-1, 0); }
        else                 { u = pixel.y - BubbleTail.y; v = pixel.x - (PlateOrigin.x + PlateSize.x); eU = float2(0, 1); eV = float2(1, 0); }
        float rt = min(1.85 * Material.x, min(hw * .16, th * .22));
        float w0 = hw * .44;
        float tipY = max(.001, th - rt);
        float fnLen = length(float2(tipY, w0));
        float fnu = tipY / fnLen, fnv = w0 / fnLen;
        float k = max(.5 * Material.x, hw * fnu - tipY * fnv - rt);
        float au = abs(u), su = u < 0 ? -1 : 1;
        float dv = v - tipY;
        float along = au * fnv - dv * fnu;
        float dCone;
        float2 gLocal;
        if (along <= 0)
        {
            float2 tv = float2(au, dv);
            float tl = max(length(tv), .0001);
            dCone = tl - rt;
            gLocal = tv / tl;
        }
        else
        {
            dCone = au * fnu + dv * fnv - rt;
            gLocal = float2(fnu, fnv);
        }
        float dBase = -v - k * 1.15;
        float dTail = max(dCone, dBase);
        float2 nTail = dBase > dCone ? -eV : (su * gLocal.x * eU + gLocal.y * eV);
        float hs = saturate(.5 + .5 * (dTail - distance) / k);
        distance = lerp(dTail, distance, hs) - k * hs * (1 - hs);
        float2 blended = lerp(nTail, normal, hs);
        float bl = length(blended);
        if (bl > .0001) normal = blended / bl;
        if (edge < 2.5) sideMask = hs;
    }
    if (LightingOnly > .5)
    {
        // Smooth 1.3-physical-pixel analytical SDF coverage eliminates polygonal clip jaggies and moire.
        float edgeAA = smoothstep(.65, -.65, distance);
        if (edgeAA <= .0001) return 0;
        float depth = max(0, -distance);
        float px = max(1.0, Material.x);
        float hNorm = saturate(Lighting.y);
        float ny = abs(normal.y);
        float nx = abs(normal.x);
        // Exact arc progress from top/bottom straight edge (0) to left/right midpoint (1):
        // full brightness on straight edge + first 1/4 of arc, then fades smoothly while width tapers thinner.
        float arcFrac = atan2(nx, ny) * .63661977;
        float arcFade = 1 - smoothstep(.25, .86, arcFrac);
        float topBottom = Sides.y > .5 ? arcFade * arcFade : pow(arcFade, 1.30);
        float widthTaper = lerp(1.0, .42, smoothstep(.20, .86, arcFrac));
        // Integrated optical highlight: brightest crisp specular peak right at the outer edge (depth = 0),
        // diffusing smoothly inward via two-stage exponential falloff whose spread grows naturally with strength.
        float rimDecay = max(.55, lerp(.52, 1.75, pow(hNorm, .85)) * px * widthTaper);
        float bloomDecay = max(1.2, lerp(1.4, 7.2, pow(hNorm, .90)) * px * widthTaper);
        float crispRim = exp(-depth / rimDecay);
        float softBloom = exp(-depth / bloomDecay);
        float bloomWeight = lerp(.12, .34, hNorm);
        float sideBias = normal.y < 0 ? 1.12 : 1.00;
        float white = saturate((crispRim + bloomWeight * softBloom) * sideBias * Lighting.x * topBottom);
        #ifdef CONTROL_CENTER_LIGHTING
        float black = 0;
        #else
        // Single-sided outer dark rim: solid at depth=0 (antialiased smoothly by edgeAA alone -> zero dotted burrs!),
        // fading cleanly before the white specular peak so it frames the white line without muddying it.
        float darkInner0 = max(.40, .30 * px);
        float darkInner1 = darkInner0 + max(1.15, .90 * px);
        float darkLine = 1 - smoothstep(darkInner0, darkInner1, depth);
        float sideDarkWeight = pow(nx, .82) + (Sides.y > .5 ? 0 : .20 * ny);
        float black = .42 * Sides.x * sideDarkWeight * darkLine * sideMask * (1 - .85 * crispRim * topBottom);
        #endif
        float opacity = saturate(white + black + Tint.x * (1 - white - black));
        return float4(white, white, white, opacity) * edgeAA;
    }
    // GlassDesk's compact lens uses an expanded-radius gradient so the bend
    // turns smoothly around corners. Keep the existing exact outline distance
    // above (continuous exponent 3 -> 2) rather than importing its 2.6 outline.
    float expandedRadius = min(radius * 1.5, min(PlateSize.x, PlateSize.y) * .5);
    float2 lensQ = abs(p) - PlateSize * .5 + expandedRadius;
    float2 gradient = max(lensQ, 0);
    float gradientLength = length(gradient);
    float2 straight = lensQ.x >= lensQ.y ? float2(1, 0) : float2(0, 1);
    float2 lensNormal = ((lensQ.x >= 0 || lensQ.y >= 0) && gradientLength > .00001)
        ? gradient / max(gradientLength, .00001) : straight;
    lensNormal *= float2(p.x < 0 ? -1 : 1, p.y < 0 ? -1 : 1);

    // Preserve both existing controls. Default distortion (.65) reproduces
    // GlassDesk's 24 DIP band / 32 DIP displacement at unit refraction strength.
    // Distortion also changes the shoulder depth; zero disables the lens.
    float distortion = saturate(Texture.y) / .65;
    float band = max(.001, min(24 * Material.x * (.5 + .5 * distortion), min(PlateSize.x, PlateSize.y) * .5));
    float depth = max(0, -distance);
    float t = saturate(1 - depth / band);
    float displacement = -(1 - sqrt(max(0, 1 - t * t))) * 32 * Material.x * max(0, Shape.y) * distortion;
    float2 lensUv = uv + displacement * lensNormal / SourceSize;
    float4 color = tex2D(Background, saturate(lensUv));

    // Upstream's subpixel chromatic split belongs to transmitted light only.
    // No tint/saturation/highlight is coupled to the refraction control.
    float displacementDip = abs(displacement) / max(Material.x, .001);
    float refracting = saturate(displacementDip / 8);
    float curvature = saturate(2 * abs(lensNormal.x * lensNormal.y));
    float splitDip = min(.75, displacementDip * .035) * refracting * refracting * (.65 + .35 * curvature);
    float2 splitUv = splitDip * Material.x * lensNormal / SourceSize;
    color.r = tex2D(Background, saturate(lensUv + splitUv)).r;
    color.b = tex2D(Background, saturate(lensUv - splitUv)).b;
    return color;
}
