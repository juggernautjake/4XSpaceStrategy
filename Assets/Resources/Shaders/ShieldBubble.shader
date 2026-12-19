// The shield shell round a hull (ShieldBubble.cs).
//
// 2026-12-18 (A5, docs/battle-theatres.md §1, Jacob: "Think through the space battles..."): the cells are a
// real HEX grid now, and a hit's ripple spreads cell by cell: every pixel of a cell reads the ripple at its
// cell's centre, so the ring steps outward one hex at a time, and the struck hexes light up whole. Bigger
// hits make a wider, brighter, faster ring (strength travels in the hit vector's LENGTH, see below). A
// nearly-spent shield (_Low) drops random hexes out and flickers; a collapse (_Collapse) whites the whole
// shell out for a moment before it stutters away.
//
//   rest      a faint fresnel rim (_Rest), only while the ship is in a fight
//   hit       the whole shell brightens (_Flash) and the hex pattern shows through, and up to EIGHT
//             ripple rings spread from impact points (_Hits: xyz = object-space direction scaled to length
//             1 + 3 x strength (0..1), w = age in seconds, < 0 = unused)
//   low       _Low 0..1: hexes blink out at random (re-rolled ~12x a second), more as the screen fails
//   collapse  _Collapse 0..1 white-out; _Flicker drops the shell out in stutters as it fails
//   regen     _Regen sweeps a bright band up the shell from the keel; above it nothing is drawn yet
//
// The hex grid is laid out in latitude/longitude (BigWings' two-offset-grid trick), so cells stretch toward
// the poles; _Cells is a whole number so the grid wraps round the waist without a seam. Additive blend.
Shader "FX/ShieldBubble"
{
    Properties
    {
        [HDR] _Color ("Colour", Color) = (0.4, 0.7, 1, 1)
        _Rest ("Rest alpha", Range(0, 1)) = 0.12
        _Flash ("Flash", Range(0, 6)) = 0
        _Regen ("Regen sweep", Range(0, 1)) = 1
        _Flicker ("Flicker", Range(0, 1)) = 1
        _Cells ("Cells round the equator", Float) = 18
        _Low ("Low-shield breakup", Range(0, 1)) = 0
        _Collapse ("Collapse white-out", Range(0, 1)) = 0
        _FxTime ("Time", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "ShieldBubble"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 dirOS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Rest;
                half _Flash;
                half _Regen;
                half _Flicker;
                float _Cells;
                half _Low;
                half _Collapse;
                float _FxTime;
            CBUFFER_END
            float4 _Hits[8];

            Varyings vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionHCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.dirOS = v.positionOS.xyz;
                return o;
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            // Lat/lon (0..1 each) back to a unit direction, the inverse of the mapping in frag.
            float3 DirOf(float lat, float lon)
            {
                float phi = (lat - 0.5) * PI;
                float th = (lon - 0.5) * 2.0 * PI;
                float c = cos(phi);
                return float3(c * cos(th), sin(phi), c * sin(th));
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 d = normalize(i.dirOS);
                float3 n = normalize(i.normalWS);
                float3 viewDir = normalize(GetCameraPositionWS() - i.positionWS);
                half fres = pow(1.0h - saturate(dot(n, viewDir)), 3.0h);

                // ---- the hex cells ----
                float lat = asin(clamp(d.y, -1.0, 1.0)) / PI + 0.5;          // 0..1 keel to crown
                float lon = atan2(d.z, d.x) / (2.0 * PI) + 0.5;               // 0..1 round the waist
                float rows = max(4.0, floor(_Cells * 0.5));
                const float2 s = float2(1.0, 1.7320508);
                float2 p = float2(lon * _Cells, lat * rows * s.y * 0.5);
                float4 hc = floor(float4(p, p - s * 0.5) / s.xyxy) + 0.5;
                float4 h = float4(p - hc.xy * s, p - (hc.zw + 0.5) * s);
                bool first = dot(h.xy, h.xy) < dot(h.zw, h.zw);
                float2 local = first ? h.xy : h.zw;                           // offset from the cell centre
                float2 cellId = first ? hc.xy : hc.zw + 0.5;
                float2 centre = cellId * s;                                    // the cell centre, in p
                float2 a2 = abs(local);
                float hexD = max(dot(a2, s * 0.5), a2.x);                     // 0 centre .. 0.5 edge
                half edge = hexD > 0.42 ? 1.0h : 0.0h;                        // a one-"pixel" border per hex
                half pattern = 0.35h + 0.65h * edge;
                float3 dc = DirOf(saturate(centre.y / (rows * s.y * 0.5)), centre.x / _Cells);

                // ---- a failing screen: hexes blink out at random ----
                float roll = Hash21(cellId + floor(_FxTime * 12.0) * 0.37);
                half alive = roll < _Low * 0.55 ? 0.0h : 1.0h;

                // ---- ripples from the last few impacts, stepped cell by cell ----
                half ripple = 0.0h, splash = 0.0h;
                [unroll] for (int k = 0; k < 8; k++)
                {
                    float4 hit = _Hits[k];
                    // A mask rather than `continue` (see the old note: not every backend likes early-outs).
                    half live = (hit.w >= 0.0 && hit.w <= 1.3) ? 1.0h : 0.0h;
                    float len = max(length(hit.xyz), 1e-4);
                    float3 hd = hit.xyz / len;
                    float str = saturate((len - 1.0) / 3.0);                   // 0 a graze .. 1 a heavy blow
                    float age = max(hit.w, 0.0);
                    float angC = acos(clamp(dot(dc, hd), -1.0, 1.0));         // at the cell centre: stepped
                    float angP = acos(clamp(dot(d, hd), -1.0, 1.0));          // at this pixel: smooth
                    float r = age * lerp(2.2, 3.2, str);                       // radians the ring has spread
                    float life = saturate(1.0 - age / lerp(0.9, 1.3, str));
                    float w = lerp(0.14, 0.3, str);
                    float rc = (angC - r) / w;
                    float rp = (angP - r) / (w * 0.6);
                    half bright = lerp(0.7h, 1.8h, str);
                    ripple += (exp(-rc * rc) * 0.75 + exp(-rp * rp) * 0.35) * life * live * bright;
                    splash += exp(-angC * lerp(9.0, 4.5, str)) * saturate(1.0 - age * 3.0) * live * bright;
                }

                // ---- regen sweep ----
                half below = lat <= _Regen ? 1.0h : 0.0h;
                float bz = (lat - _Regen) / 0.05;   // squared by hand: pow() of a negative base is NaN on some GPUs
                half band = (_Regen < 0.999h) ? exp(-bz * bz) : 0.0h;

                half a = _Rest * fres
                       + _Flash * (0.35h * fres + 0.25h) * pattern
                       + ripple * (0.45h + 0.9h * pattern)
                       + splash * (1.0h + 0.8h * pattern);
                a *= alive;
                a = a * below + band * (0.9h * pattern + 0.3h);
                a += _Collapse * (0.6h + 0.8h * pattern + fres);
                a *= _Flicker;
                half3 col = lerp(_Color.rgb, half3(1.6h, 1.6h, 1.7h), saturate(_Collapse * 0.8h + splash * 0.15h));
                return half4(col * a, 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
