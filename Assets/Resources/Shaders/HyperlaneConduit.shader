// Hyperlane conduit (2026-12-10) — one mesh per lane, built once by Visual/FtlVisuals.cs; everything that
// moves is done here from a few uniforms, so nothing is rebuilt or allocated per frame.
//
// MESH   a ribbon along the lane's curve: POSITION = the centre line (world; the renderer sits at the origin),
//        NORMAL = the side direction on the galactic plane, uv0 = (arc fraction 0..1 from end a, side -1..1),
//        uv1 = (arc length in world units, kind 0 = ribbon / 1 = gate glyph), colour alpha = fade under a
//        third system's ring disc. Two GLYPH quads (kind 1) sit on the anchors: NORMAL = the corner offset,
//        uv0 = the corner (-1..1).
// WIDTH  expanded in the vertex shader to a constant number of SCREEN PIXELS (world-per-pixel from clip w),
//        so the lane reads the same from galaxy to system zoom; the profile is a Gaussian core + haze that
//        falls to ~0 before the ribbon's edge, so there is no hard (aliased) edge.
// LOOK   charted: glowing core + haze with slow flowing pulses (faster, brighter in use); uncharted: faint
//        dashes; researching: shimmering fill up to the progress, a bright front, dashes beyond.
//        Highlights: a travelling SWEEP when a route is ordered, a gentle LIT route until departure, and a
//        small COMET at the ship on the lane with a short tail and the lane ahead faintly brighter.
// TIME   _LaneTime is set by FtlVisuals and stops while the game is paused. Pattern spacing (pulses, dashes)
//        uses _LaneWpp (world units per screen pixel at the camera's focus), so it is constant on screen.
// Additive, ZWrite Off, a little ahead of the default transparent queue; output is kept under the bloom
// threshold (PostFxController 1.05) so lanes never blow out.
Shader "FX/HyperlaneConduit"
{
    Properties
    {
        _Color ("Lane colour (a = strength)", Color) = (0.56, 0.72, 1, 1)
        _Params ("state, progress, in use, seed", Vector) = (0, 0, 0, 0)
        _Sweep ("sweep t0, duration, dir, lit", Vector) = (-100, 1, 1, 0)
        _Ship ("comet at, dir, strength, -", Vector) = (0, 1, 0, 0)
        _ShipCol ("Comet colour", Color) = (0.7, 1, 0.8, 1)
        _Len ("Lane length", Float) = 1000
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-20" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "HyperlaneConduit"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha One
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            #define HALF_PX 11.0
            #define GLYPH_PX 7.0

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv0 : TEXCOORD0; float2 uv1 : TEXCOORD1; half4 color : COLOR; };
            struct Varyings   { float4 positionHCS : SV_POSITION; float2 uv0 : TEXCOORD0; float2 uv1 : TEXCOORD1; half4 color : COLOR; };

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float4 _Params;
                float4 _Sweep;
                float4 _Ship;
                half4 _ShipCol;
                float _Len;
            CBUFFER_END
            float _LaneTime;
            float _LaneWpp;

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 pw = TransformObjectToWorld(v.positionOS.xyz);
                float4 hc = TransformWorldToHClip(pw);
                float wpp = abs(hc.w) * 2.0 / (abs(UNITY_MATRIX_P._m11) * _ScreenParams.y);
                float ext = v.uv1.y > 0.5 ? GLYPH_PX : HALF_PX;
                pw += v.normalOS * (ext * wpp);
                o.positionHCS = TransformWorldToHClip(pw);
                o.uv0 = v.uv0;
                o.uv1 = v.uv1;
                o.color = v.color;
                return o;
            }

            float Bump(float x, float w) { return exp(-(x * x) / (w * w)); }

            half4 frag(Varyings i) : SV_Target
            {
                float wpp = max(_LaneWpp, 1e-4);
                float time = _LaneTime;
                float state = _Params.x, prog = _Params.y, use = _Params.z;
                float strength = _Color.a * i.color.a;

                if (i.uv1.y > 0.5)
                {
                    // Gate glyph: a thin ring with a faint centre.
                    float r = length(i.uv0);
                    float g = Bump(r - 0.62, 0.13) + Bump(r, 0.25) * 0.35;
                    g *= (state > 0.5 && state < 1.5) ? 0.45 : 0.95;
                    g *= 1.0 + 0.5 * use;
                    float3 gc = min(_Color.rgb * g * strength, 0.95);
                    return half4(gc, 1);
                }

                float t = i.uv0.x;
                float s = i.uv1.x;
                float L = max(_Len, 1.0);
                float px = abs(i.uv0.y) * HALF_PX;
                float core = Bump(px, 1.35);
                float haze = Bump(px, 4.5);

                float dash = step(frac(s / (16.0 * wpp)), 0.55);
                float spacing = 130.0 * wpp;
                float speed = lerp(35.0, 140.0, use) * wpp;
                float ph = frac((s - time * speed) / spacing + _Params.w);
                float pulse = pow(saturate(1.0 - abs(ph * 2.0 - 1.0)), 8.0);

                float lane;
                if (state < 0.5)
                    lane = (core * 0.85 + haze * 0.28) * (0.75 + 0.9 * pulse) * (1.0 + 0.6 * use);
                else if (state < 1.5)
                    lane = (core * 0.5 + haze * 0.1) * dash * 0.55;
                else
                {
                    float filled = step(t, prog);
                    float shimmer = 0.7 + 0.3 * sin(s / (35.0 * wpp) - time * 5.0);
                    float front = Bump((t - prog) * L / wpp, 6.0) * 1.2;
                    lane = lerp((core * 0.5 + haze * 0.1) * dash * 0.55, (core * 0.8 + haze * 0.3) * shimmer, filled) + front * (core + haze * 0.5);
                }

                // Route ordered: one travelling highlight (lit lanes in sequence share the clock), then a gentle glow.
                float tt = _Sweep.z > 0 ? t : 1.0 - t;
                float h = (time - _Sweep.x) / max(_Sweep.y, 0.05);
                float sweep = (h > -0.1 && h < 1.15) ? Bump((tt - h) * L / wpp, 45.0) : 0.0;
                lane += (core * 0.8 + haze * 0.5) * sweep * 0.8 + (core * 0.25 + haze * 0.18) * _Sweep.w;

                // A ship on the lane: a small comet with a tail behind and the lane ahead faintly lit.
                float d = (t - _Ship.x) * _Ship.y * L / wpp;   // pixels along the lane, + = ahead of the ship
                float head = Bump(d, 7.0);
                float tail = d < 0.0 ? exp(d / 55.0) : 0.0;
                float ahead = d > 0.0 ? exp(-d / 400.0) * 0.22 : 0.0;
                float comet = ((head * 1.1 + tail * 0.45) * (core + haze * 0.9) + ahead * (core * 0.5 + haze * 0.15)) * _Ship.z;

                float3 c = _Color.rgb * lane * strength + _ShipCol.rgb * comet * i.color.a;
                return half4(min(c, 0.95), 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
