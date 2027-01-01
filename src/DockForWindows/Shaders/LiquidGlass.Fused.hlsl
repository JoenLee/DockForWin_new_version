// The control-center plate in one pass: the refraction and chromatic split of LiquidGlass.hlsl, WPF's Gaussian
// frost, the plate outline and the control-center lighting, composited as the multi-pass chain did:
//   frost  = Gaussian blur of (refracted backdrop x outline coverage)        [image effect, source clip, BlurEffect]
//   glass  = frost x glass opacity x outline coverage                         [host opacity, outline clip]
//   light  = control-center lighting x glass opacity x outline coverage       [lighting overlay and its clip]
//   result = light + glass x (1 - light alpha)
// The blur is WPF's own kernel (sigma = floor(radius in pixels) / 3, measured), evaluated on the refracted image
// with every neighbour refracted at its own depth instead of on a separate surface, so a plate costs one effect
// instead of three. The control center uses it while that kernel fits five taps (sigma <= 1 pixel); wider frost keeps the
// multi-pass chain.
sampler2D Background : register(s0);
float2 SourceSize : register(c0);
float2 PlateOrigin : register(c1);
float2 PlateSize : register(c2);
float2 Shape : register(c3);       // radius percent, refraction strength
float2 Material : register(c4);    // physical pixels per DIP, unused
float2 Texture : register(c5);     // grain (unused), distortion
float2 Lighting : register(c7);    // strength, narrow feather width in DIP
float2 Tint : register(c10);       // tint opacity, glass opacity
float2 ControlProfile : register(c11); // unused, outline exponent
float4 Frost : register(c12);      // Gaussian weights at 0, 1 and 2 pixels (normalised over five taps); w > 0 when frosted

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 pixel = uv * SourceSize;
    float2 p = pixel - PlateOrigin - PlateSize * .5;
    float fraction = saturate(Shape.x / 100);
    float n = 3 - pow(fraction, 8);
    if (ControlProfile.y >= 2) n = ControlProfile.y;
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
            if (ax <= x0) { nLocal = float2(0, 1); distance = ay - h; }
            else if ((ax - xC) * ca - ay * sa >= 0) { float2 dC = float2(ax - xC, ay); float len = max(length(dC), .0001); nLocal = dC / len; distance = len - r; }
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
            float norm = pow(pow(abs(q.x), n) + pow(abs(q.y), n), 1 / n);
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
    float coverage = saturate(.5 - distance);
    // Nothing of the plate reaches pixels a frost radius beyond its outline.
    if (distance > 4) return 0;

    // Lens, as LiquidGlass.hlsl.
    float expandedRadius = min(radius * 1.5, min(PlateSize.x, PlateSize.y) * .5);
    float2 lensQ = abs(p) - PlateSize * .5 + expandedRadius;
    float2 gradient = max(lensQ, 0);
    float gradientLength = length(gradient);
    float2 straight = lensQ.x >= lensQ.y ? float2(1, 0) : float2(0, 1);
    float2 lensNormal = ((lensQ.x >= 0 || lensQ.y >= 0) && gradientLength > .00001)
        ? gradient / max(gradientLength, .00001) : straight;
    lensNormal *= float2(p.x < 0 ? -1 : 1, p.y < 0 ? -1 : 1);
    float distortion = saturate(Texture.y) / .65;
    float band = max(.001, min(24 * Material.x * (.5 + .5 * distortion), min(PlateSize.x, PlateSize.y) * .5));
    float depth = max(0, -distance);
    float t = saturate(1 - depth / band);
    float strength = 32 * Material.x * max(0, Shape.y) * distortion;
    float displacement = -(1 - sqrt(max(0, 1 - t * t))) * strength;
    float2 lensUv = uv + displacement * lensNormal / SourceSize;
    float displacementDip = abs(displacement) / max(Material.x, .001);
    float refracting = saturate(displacementDip / 8);
    float curvature = saturate(2 * abs(lensNormal.x * lensNormal.y));
    float splitDip = min(.75, displacementDip * .035) * refracting * refracting * (.65 + .35 * curvature);
    float2 splitUv = splitDip * Material.x * lensNormal / SourceSize;

    float4 frost;
    if (Frost.w > 0)
    {
        // Gaussian of the refracted, outline-clipped image around this pixel, each neighbour refracted on its own.
        // The displacement depends only on the depth below the outline, so a neighbour o pixels away sits at depth
        // (depth - normal . o) and is displaced exactly as LiquidGlass.hlsl displaces that depth, along the same
        // lens normal; this keeps the fold the lens makes near the rim, where the image changes fastest.
        frost = 0;
        [loop] for (int i = -2; i <= 2; i++)
        {
            float wi = abs(i) == 0 ? Frost.x : abs(i) == 1 ? Frost.y : Frost.z;
            [loop] for (int j = -2; j <= 2; j++)
            {
                float wj = abs(j) == 0 ? Frost.x : abs(j) == 1 ? Frost.y : Frost.z;
                float2 o = float2(i, j);
                float along = dot(normal, o);
                float cover = saturate(.5 - (distance + along));
                float tk = saturate(1 - max(0, depth - along) / band);
                float shift = -(1 - sqrt(max(0, 1 - tk * tk))) * strength;
                float2 at = uv + (o + shift * lensNormal) / SourceSize;
                float shiftDip = abs(shift) / max(Material.x, .001), bend = saturate(shiftDip / 8);
                float2 split = min(.75, shiftDip * .035) * bend * bend * (.65 + .35 * curvature) * Material.x * lensNormal / SourceSize;
                float weight = wi * wj * cover;
                frost.r += weight * tex2D(Background, saturate(at + split)).r;
                frost.g += weight * tex2D(Background, saturate(at)).g;
                frost.b += weight * tex2D(Background, saturate(at - split)).b;
                frost.a += weight;
            }
        }
    }
    else
    {
        frost = tex2D(Background, saturate(lensUv));
        frost.r = tex2D(Background, saturate(lensUv + splitUv)).r;
        frost.b = tex2D(Background, saturate(lensUv - splitUv)).b;
        frost = float4(frost.rgb, 1) * coverage;
    }

    // Control-center lighting, matching LiquidGlass.hlsl's inward-diffusing specular edge highlight.
    float px = max(1.0, Material.x);
    float hNorm = saturate(Lighting.y);
    float ny = abs(normal.y);
    float nx = abs(normal.x);
    float arcFrac = atan2(nx, ny) * .63661977;
    float arcFade = 1 - smoothstep(.25, .86, arcFrac);
    float topBottom = pow(arcFade, 1.30);
    float widthTaper = lerp(1.0, .42, smoothstep(.20, .86, arcFrac));
    float rimDecay = max(.55, lerp(.52, 1.75, pow(hNorm, .85)) * px * widthTaper);
    float bloomDecay = max(1.2, lerp(1.4, 7.2, pow(hNorm, .90)) * px * widthTaper);
    float crispRim = exp(-depth / rimDecay);
    float softBloom = exp(-depth / bloomDecay);
    float bloomWeight = lerp(.12, .34, hNorm);
    float sideBias = normal.y < 0 ? 1.12 : 1.00;
    float white = saturate((crispRim + bloomWeight * softBloom) * sideBias * Lighting.x * topBottom);
    float opacity = saturate(white + Tint.x * (1 - white));

    float4 light = float4(white, white, white, opacity) * Tint.y * coverage;
    float4 glass = frost * Tint.y * coverage;
    return light + glass * (1 - light.a);
}
