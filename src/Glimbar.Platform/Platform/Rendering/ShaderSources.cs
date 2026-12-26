namespace Glimbar.Rendering;

internal static class ShaderSources
{
    internal const string Chroma = """
        uniform float4 rect;      // the rounded rectangle, device pixels
        uniform float radius;
        uniform float rim;        // the rounded edge's width, device pixels
        uniform float scale;      // device pixels per DIP
        uniform float time;       // seconds; every speed below is a multiple of 0.01, so it starts again unseen after 628.3
        uniform float light;      // the room it mirrors: 0 a dark one, 1 a bright one
        uniform float hold;       // how far the face is held back for the words on it
        uniform float part;       // 0 the metal whole; 1 only what flows, for a small picture stretched over a window; 2 only its still bright edge, to lie over that
        uniform float flare;      // a notch: the radius of the curves joining it to the screen's edge, device pixels; 0 otherwise
        uniform float edge;       // a notch: the screen's edge it hangs from (a y for the top or bottom, an x for a side)
        uniform float side;       // which edge: 0 the top, 1 the left side, 2 the right side, 3 the bottom

        float box(float2 p) {
            float2 c = (rect.xy + rect.zw) * 0.5;
            float2 q = abs(p - c) - (rect.zw - rect.xy) * 0.5 + radius;
            return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
        }

        // the shape: the rounded rectangle, or for a notch the rectangle joined to the screen's edge by round curves
        float sdf(float2 p) {
            float a = box(p);
            if (flare <= 0.0) return a;
            float b = side < 0.5 ? p.y - edge : (side < 1.5 ? p.x - edge : (side < 2.5 ? edge - p.x : edge - p.y));
            float2 u = max(float2(flare - a, flare - b), 0.0);
            return max(flare, min(a, b)) - length(u);
        }

        // the liquid's height: a slow swell folded over itself four times, each fold finer and turning its own way
        float liquid(float2 q) {
            float2 w = q;
            w += 0.90 * float2(sin(0.80 * q.y + 0.31 * time + 1.7), cos(0.70 * q.x - 0.27 * time + 0.4));
            w += 0.55 * float2(sin(1.70 * w.y - 0.38 * time + 4.1), cos(1.50 * w.x + 0.33 * time + 2.2));
            w += 0.30 * float2(sin(2.90 * w.y + 0.46 * time + 0.9), cos(2.60 * w.x - 0.41 * time + 5.3));
            return 0.60 * sin(w.x * 1.15 + 0.6) * cos(w.y * 0.95 - 0.2) + 0.28 * sin(1.9 * w.y + 1.3 * w.x);
        }

        // the room the metal mirrors, by the height of the mirrored ray (-1 the floor, 1 the sky)
        float3 room(float2 r) {
            float y = r.y + 0.22 * r.x;
            // black: a dark room with a long lamp high up, a thin one near the floor and a faint sky
            float lampA = smoothstep(0.26, 0.40, y) * (1.0 - smoothstep(0.52, 0.86, y));
            float lampB = smoothstep(-0.66, -0.52, y) * (1.0 - smoothstep(-0.46, -0.20, y));
            float3 k = float3(0.018, 0.020, 0.025) + float3(0.085, 0.092, 0.105) * smoothstep(-0.4, 1.0, y);
            k += float3(0.94, 0.965, 1.0) * lampA + float3(0.34, 0.38, 0.45) * lampB;
            // silver: a sky brightest half way up, grey above and towards a hard dark horizon, and a floor that lightens away from it
            float3 sky = mix(float3(0.52, 0.55, 0.61), float3(0.99, 0.995, 1.0), smoothstep(0.02, 0.40, y));
            sky = mix(sky, float3(0.66, 0.69, 0.75), smoothstep(0.50, 0.99, y));
            float3 ground = mix(float3(0.13, 0.14, 0.17), float3(0.86, 0.88, 0.91), smoothstep(0.02, -0.50, y));
            ground = mix(ground, float3(0.50, 0.53, 0.58), smoothstep(-0.55, -0.98, y));
            float3 s = mix(ground, sky, smoothstep(-0.015, 0.045, y));
            return mix(k, s, light);
        }

        half4 main(float2 p) {
            float d = sdf(p);
            float inside = max(-d, 0.0);
            float2 g = float2(sdf(p + float2(1, 0)) - sdf(p - float2(1, 0)), sdf(p + float2(0, 1)) - sdf(p - float2(0, 1))) * 0.5;
            g = length(g) > 0.0001 ? normalize(g) : float2(0, -1);
            float u = 1.0 - clamp(inside / rim, 0.0, 1.0);
            // the rounded edge: a thin bright line all round it, brightest at the top left, and a shade at its very end
            float lit = 0.5 - 0.5 * dot(g, normalize(float2(0.45, 0.9)));
            float line = smoothstep(0.55, 0.80, u) * (1.0 - smoothstep(0.86, 1.0, u)) * mix(0.16 + 0.55 * lit, 0.25 + 0.65 * lit, light);
            float shade = smoothstep(0.80, 1.0, u) * mix(0.25, 0.38 * (1.0 - lit), light);
            if (part > 1.5) return half4(half3(line * (1.0 - shade)), 1.0 - (1.0 - line) * (1.0 - shade));
            if (part > 0.5) { line = 0.0; shade = 0.0; }

            float2 q = p / (58.0 * scale);
            float e = 0.03;
            float h = liquid(q);
            float2 slope = float2(liquid(q + float2(e, 0)) - h, liquid(q + float2(0, e)) - h) / e;
            // the liquid's own swell, and the rounded edge it ends in
            float3 n = normalize(float3(-slope * 0.62 * (1.0 - 0.6 * u) + g * 1.9 * u * u, 1.0));
            float3 r = reflect(float3(0, 0, -1), n);
            float3 c = room(float2(r.x, -r.y));
            float glow = dot(c, float3(0.2126, 0.7152, 0.0722));
            // held back where words stand: light pressed under a limit on black, dark over one on silver
            float face = smoothstep(1.0, 0.35, u);
            float3 heldK = c / (1.0 + glow * hold);
            float3 heldS = 1.0 - (1.0 - c) / (1.0 + (1.0 - glow) * hold);
            c = mix(c, mix(heldK, heldS, light), face);
            float calm = 1.0 / (1.0 + face * max(hold - 2.6, 0.0));   // 1, less where words need the metal quiet
            // the hollows of the liquid lie a little in shade
            c *= 1.0 + 0.10 * h * mix(1.0, 0.8 * calm, light);
            c = mix(c, float3(1.0), line) * (1.0 - shade);
            // one lamp straight on the swell's shoulders
            float3 hv = normalize(float3(-0.42, -0.62, 1.35));
            float nh = max(dot(n, hv), 0.0);
            c += (pow(nh, 220.0) * 0.9 + pow(nh, 24.0) * 0.06) * (1.0 - 0.55 * face) * calm;
            return half4(half3(clamp(c, 0.0, 1.0)), 1.0);
        }
        """;

    internal const string LiquidGlass = """
        uniform shader backdrop;
        uniform float4 rect;      // the island's rounded rectangle, device pixels
        uniform float radius;
        uniform float bend;       // how far the rim pulls the image, device pixels
        uniform float4 tint;      // the surface colour, alpha = how thick the tint is
        uniform float scale;      // device pixels per DIP
        uniform float flare;      // a notch: the radius of the curves joining it to the screen's edge, device pixels; 0 otherwise
        uniform float edge;       // a notch: the screen's edge it hangs from, device pixels (a y for the top, an x for a side)
        uniform float side;       // which edge: 0 the top, 1 the left side, 2 the right side, 3 the bottom (the taskbar)
        uniform float2 light;     // where the light comes from: the top-left, turned with the edge the glass hangs from
        uniform float rimk;       // how strongly the rim catches it: less on a thin strip, which is nearly all rim

        float box(float2 p) {
            float2 c = (rect.xy + rect.zw) * 0.5;
            float2 q = abs(p - c) - (rect.zw - rect.xy) * 0.5 + radius;
            return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
        }

        // The shape the glass is: the rounded rectangle, or for a notch the rectangle joined to the
        // screen's edge by curves of the notch's own radius (a round union with the space beyond
        // the edge), so the glass bends and catches the light along those curves too.
        float sdf(float2 p) {
            float a = box(p);
            if (flare <= 0.0) return a;
            float b = side < 0.5 ? p.y - edge : (side < 1.5 ? p.x - edge : (side < 2.5 ? edge - p.x : edge - p.y));   // how far inside the screen
            float2 u = max(float2(flare - a, flare - b), 0.0);
            return max(flare, min(a, b)) - length(u);
        }

        half4 main(float2 p) {
            float d = sdf(p);                                   // < 0 inside
            float e = 1.0;
            float2 g = float2(sdf(p + float2(e, 0)) - sdf(p - float2(e, 0)), sdf(p + float2(0, e)) - sdf(p - float2(0, e)));
            g = length(g) > 0.0001 ? normalize(g) : float2(0, -1);   // outward normal

            // A thick pane: flat in the middle, curving over the last stretch to the rim.
            float band = bend * 2.4;
            float t = clamp(1.0 + d / band, 0.0, 1.0);          // 0 inside the flat part, 1 at the rim
            float curve = t * t * t;
            float2 shift = -g * bend * curve;                   // sample toward the centre: the rim magnifies

            half4 col;
            col.r = backdrop.eval(p + shift * 1.16).r;          // a little colour fringing at the rim
            col.g = backdrop.eval(p + shift).g;
            col.b = backdrop.eval(p + shift * 0.84).b;
            col.a = 1.0;

            // The tint, a shade thicker toward the rim where the glass is deepest.
            half k = half(clamp(tint.a + 0.12 * curve, 0.0, 0.95));
            col.rgb = mix(col.rgb, half3(tint.rgb), k);

            // Light catching the rim, brightest where it faces the light.
            float rim = smoothstep(-2.2 * scale, -0.2 * scale, d) * (1.0 - smoothstep(-0.2 * scale, 0.6 * scale, d));
            float facing = 0.35 + 0.65 * clamp(dot(g, light), 0.0, 1.0);
            col.rgb += half3(rim * facing * 0.38 * rimk);
            // and a soft inner glow along the edge it hangs from
            float fromEdge = side < 0.5 ? p.y - rect.y : (side < 1.5 ? p.x - rect.x : (side < 2.5 ? rect.z - p.x : rect.w - p.y));
            float top = clamp(1.0 - fromEdge / (14.0 * scale), 0.0, 1.0);
            col.rgb += half3(0.05 * top * top * rimk);

            // A bright patch can sit under a label even when the rest of the capture is dark.
            // Roll off highlights locally, without clipping their detail or changing the refracted rim.
            float inset = min(-d, fromEdge - (flare > 0.0 ? radius : 0.0));
            float face = smoothstep(2.0 * scale, 9.0 * scale, inset);
            float luma = sqrt(dot(float3(col.rgb * col.rgb), float3(0.2126, 0.7152, 0.0722)));
            float bright = max(luma - 0.37, 0.0);
            col.rgb *= half(1.0 - face * bright * bright / ((0.09 + bright) * max(luma, 0.37)));
            return col;
        }
        """;

    internal const string GlassLens = """
        uniform shader backdrop;
        uniform float4 rect;
        uniform float radius;
        uniform float bend;
        uniform float4 tint;
        uniform float scale;

        half4 main(float2 p) {
            float2 v = p - (rect.xy + rect.zw) * 0.5;
            float2 q = abs(v) - (rect.zw - rect.xy) * 0.5 + radius;
            float2 m = max(q, 0.0);
            float l = length(m);
            float d = l + min(max(q.x, q.y), 0.0) - radius;
            float2 s = float2(v.x < 0.0 ? -1.0 : 1.0, v.y < 0.0 ? -1.0 : 1.0);
            float2 g = l > 0.0001 ? s * m / l : (q.x > q.y ? float2(s.x, 0.0) : float2(0.0, s.y));

            float t = clamp(1.0 + d / (bend * 2.4), 0.0, 1.0);
            float curve = t * t * t;
            float2 shift = -g * bend * curve;

            half4 col;
            col.r = backdrop.eval(p + shift * 1.16).r;
            col.g = backdrop.eval(p + shift).g;
            col.b = backdrop.eval(p + shift * 0.84).b;
            col.a = 1.0;

            half k = half(clamp(tint.a + 0.12 * curve, 0.0, 0.95));
            col.rgb = mix(col.rgb, half3(tint.rgb), k);

            float rim = smoothstep(-2.2 * scale, -0.2 * scale, d) * (1.0 - smoothstep(-0.2 * scale, 0.6 * scale, d));
            float facing = 0.35 + 0.65 * clamp(dot(g, float2(-0.55, -0.85)), 0.0, 1.0);
            col.rgb += half3(rim * facing * 0.38);
            float top = clamp(1.0 - (p.y - rect.y) / (14.0 * scale), 0.0, 1.0);
            col.rgb += half3(0.05 * top * top);
            return col;
        }
        """;

    // The same pane as LiquidGlass, with Windows' live backdrop already behind the window.
    // It keeps the tint, the thicker rim, and the light catching the edge without sampling a capture.
    internal const string NativeGlass = """
        uniform float4 rect;
        uniform float radius;
        uniform float bend;
        uniform float4 tint;
        uniform float scale;
        uniform float flare;
        uniform float edge;
        uniform float side;
        uniform float2 light;
        uniform float rimk;

        float box(float2 p) {
            float2 c = (rect.xy + rect.zw) * 0.5;
            float2 q = abs(p - c) - (rect.zw - rect.xy) * 0.5 + radius;
            return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
        }

        float sdf(float2 p) {
            float a = box(p);
            if (flare <= 0.0) return a;
            float b = side < 0.5 ? p.y - edge : (side < 1.5 ? p.x - edge : (side < 2.5 ? edge - p.x : edge - p.y));
            float2 u = max(float2(flare - a, flare - b), 0.0);
            return max(flare, min(a, b)) - length(u);
        }

        half4 main(float2 p) {
            float d = sdf(p);
            float e = 1.0;
            float2 g = float2(sdf(p + float2(e, 0)) - sdf(p - float2(e, 0)), sdf(p + float2(0, e)) - sdf(p - float2(0, e)));
            g = length(g) > 0.0001 ? normalize(g) : float2(0, -1);

            float band = bend * 2.4;
            float t = clamp(1.0 + d / band, 0.0, 1.0);
            float curve = t * t * t;
            float k = clamp(tint.a + 0.12 * curve, 0.0, 0.95);

            float rim = smoothstep(-2.2 * scale, -0.2 * scale, d) * (1.0 - smoothstep(-0.2 * scale, 0.6 * scale, d));
            float facing = 0.35 + 0.65 * clamp(dot(g, light), 0.0, 1.0);
            float light_k = rim * facing * 0.38 * rimk;
            float fromEdge = side < 0.5 ? p.y - rect.y : (side < 1.5 ? p.x - rect.x : (side < 2.5 ? rect.z - p.x : rect.w - p.y));
            float top = clamp(1.0 - fromEdge / (14.0 * scale), 0.0, 1.0);
            float light_a = min(light_k + 0.05 * top * top * rimk, 0.95 - k);

            // Shade the reading area behind the tint. Leave the premultiplied colour and rim intact.
            // Attached panes extend one radius beyond the screen edge.
            float extension = flare > 0.0 ? radius : 0.0;
            float span = min(rect.z - rect.x, rect.w - rect.y) - extension;
            float inset = min(-d, fromEdge - extension);
            float face = smoothstep(2.0 * scale, clamp(0.24 * span, 4.0 * scale, 12.0 * scale), inset);
            // Windows owns the live backdrop: protect white type even over white, without sampling it.
            // Keep the full slider range on the rim and a gentler, monotonic ramp under text.
            float shade = (0.205 + 0.095 * clamp((0.40 - tint.a) / 0.12, 0.0, 1.0)) * face;
            half a = half(clamp(k + light_a + shade, 0.0, 1.0));
            half3 rgb = half3(tint.rgb * k) + half3(light_a);
            rgb = min(rgb, half3(a));
            return half4(rgb, a);
        }
        """;

    internal const string LiquidMorph = """
        uniform float4 islandBox;   // centre x, centre y, half width, half height
        uniform float islandRadius;
        uniform float4 dropBox;
        uniform float dropRadius;
        uniform float goo;          // how far apart the two still join
        uniform float4 fill;        // straight colour, alpha = opacity
        uniform float fade;
        uniform float underIsland;  // 1: the island's window covers this one, so its shape is filled too

        float box(float2 p, float4 b, float r) {
            float2 q = abs(p - b.xy) - b.zw + r;
            return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
        }

        float join(float a, float b, float k) {
            if (k < 0.001) return min(a, b);
            float h = max(k - abs(a - b), 0.0) / k;
            return min(a, b) - h * h * k * 0.25;
        }

        half4 main(float2 p) {
            float di = box(p, islandBox, islandRadius);
            float dd = box(p, dropBox, dropRadius);
            float d = join(di, dd, goo);
            float a = clamp(0.5 - d, 0.0, 1.0);
            // Over the island (no window to sit under): only what lies outside it is drawn here,
            // starting just off its edge, so its outline is never traced over.
            a *= mix(smoothstep(0.75, 2.0, di), 1.0, underIsland);
            // a little light along the liquid's edge
            float rim = clamp(1.0 - abs(d + 1.5) / 1.5, 0.0, 1.0) * 0.16;
            half alpha = half(a * fill.a * fade);
            return half4(half3(fill.rgb + rim) * alpha, alpha);
        }
        """;

    internal const string WaveStroke = """
        uniform float4 geo;    // left, head, centerY, amplitude
        uniform float3 wave;   // angular frequency, phase radians, taper length
        uniform float2 style;  // half stroke width, device pixel footprint in logical units
        uniform float4 tint;   // straight RGB + alpha

        half4 main(float2 p) {
            float x0 = geo.x;
            float x1 = geo.y;
            float cy = geo.z;
            float amp = geo.w;
            float k = wave.x;
            float phase = wave.y;
            float taperLength = wave.z;
            float halfW = style.x;
            float mark = style.y;
            float x = p.x;
            float inside = (x >= x0 && x <= x1) ? 1.0 : 0.0;
            float seg = floor((x - x0) / 5.0);
            float xi = x0 + seg * 5.0;
            float xj = min(xi + 5.0, x1);
            float h = max(xj - xi, 0.0001);
            float ti = clamp((x1 - xi) / taperLength, 0.0, 1.0);
            float tj = clamp((x1 - xj) / taperLength, 0.0, 1.0);
            float ai = phase + k * (xi - x0);
            float aj = phase + k * (xj - x0);
            float si = sin(ai);
            float ci = cos(ai);
            float sj = sin(aj);
            float cj = cos(aj);
            float yi = cy + amp * ti * si;
            float yj = cy + amp * tj * sj;
            float mi = amp * (k * ci * ti + (xi > x1 - taperLength ? -si / taperLength : 0.0));
            float mj = amp * (k * cj * tj + (xj > x1 - taperLength ? -sj / taperLength : 0.0));
            float t = clamp((x - xi) / h, 0.0, 1.0);
            float t2 = t * t;
            float t3 = t2 * t;
            float y = (2.0 * t3 - 3.0 * t2 + 1.0) * yi + (t3 - 2.0 * t2 + t) * h * mi
                + (-2.0 * t3 + 3.0 * t2) * yj + (t3 - t2) * h * mj;
            float slope = ((6.0 * t2 - 6.0 * t) * yi + (3.0 * t2 - 4.0 * t + 1.0) * h * mi
                + (-6.0 * t2 + 6.0 * t) * yj + (3.0 * t2 - 2.0 * t) * h * mj) / h;
            float y0 = cy + amp * sin(phase);
            float halfHeight = halfW * sqrt(1.0 + slope * slope);
            float coverage = inside * clamp((halfHeight + 0.5 * mark - abs(p.y - y)) / mark, 0.0, 1.0);
            coverage = max(coverage, clamp((halfW + 0.5 * mark - length(p - float2(x0, y0))) / mark, 0.0, 1.0));
            coverage = max(coverage, clamp((halfW + 0.5 * mark - length(p - float2(x1, cy))) / mark, 0.0, 1.0));
            float a = tint.a * coverage;
            return half4(half3(tint.r * a, tint.g * a, tint.b * a), half(a));
        }
        """;
}
