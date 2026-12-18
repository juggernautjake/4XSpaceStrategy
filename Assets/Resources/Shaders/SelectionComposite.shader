// SelectionHighlight composite: one full-screen triangle that reads the silhouette mask (R selected, G hovered)
// round each pixel and draws a crisp outline just outside the selected shape and a soft glow fading out round
// the hovered one (plus a faint sheen over it). Premultiplied output: the glow adds light, the outline covers.
Shader "Hidden/SelectionComposite"
{
    Properties
    {
        _OutlineColor ("Outline", Color) = (0.7, 1.6, 1.35, 1)
        _GlowColor ("Glow", Color) = (0.85, 0.93, 1, 0.85)
        _OutlinePx ("Outline width (px)", Float) = 2.2
        _GlowPx ("Glow reach (px)", Float) = 14
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "Composite"
            ZTest Always ZWrite Off Cull Off
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_SelMask);
            SAMPLER(sampler_SelMask);
            float4 _OutlineColor;
            float4 _GlowColor;
            float _OutlinePx;
            float _GlowPx;

            struct V { float4 pos : SV_POSITION; };
            V vert(uint id : SV_VertexID)
            {
                V o;
                float2 uv = float2((id << 1) & 2, id & 2);
                o.pos = float4(uv * 2.0 - 1.0, 0.0, 1.0);
                return o;
            }

            #define DIRS 16
            half4 frag(V i) : SV_Target
            {
                float2 texel = 1.0 / _ScaledScreenParams.xy;
                float2 uv = i.pos.xy * texel;
                float2 here = SAMPLE_TEXTURE2D_LOD(_SelMask, sampler_SelMask, uv, 0).rg;

                float outl = 0.0, back = 0.0, glow = 0.0;
                [unroll] for (int k = 0; k < DIRS; k++)
                {
                    float a = (k + 0.5) * (6.2831853 / DIRS);
                    float2 d = float2(cos(a), sin(a)) * texel;
                    // Outline: is the selected shape within the outline width? Two radii, bilinear = smooth edge.
                    outl = max(outl, SAMPLE_TEXTURE2D_LOD(_SelMask, sampler_SelMask, uv + d * (_OutlinePx * 0.5), 0).r);
                    outl = max(outl, SAMPLE_TEXTURE2D_LOD(_SelMask, sampler_SelMask, uv + d * _OutlinePx, 0).r);
                    // A dark edge just past the outline, so it reads on a bright star or a blue world alike.
                    back = max(back, SAMPLE_TEXTURE2D_LOD(_SelMask, sampler_SelMask, uv + d * (_OutlinePx + 2.0), 0).r);
                    // Glow: the nearest hovered pixel in this direction, nearer = brighter (a distance falloff).
                    [unroll] for (int s = 1; s <= 6; s++)
                    {
                        float r = _GlowPx * s / 6.0;
                        float m = SAMPLE_TEXTURE2D_LOD(_SelMask, sampler_SelMask, uv + d * r, 0).g;
                        glow = max(glow, m * (1.0 - (s - 1) / 6.0));
                    }
                }
                glow = glow * glow * (3.0 - 2.0 * glow);          // smooth fade
                outl *= 1.0 - here.r;                             // only outside the shape
                // The selected shape's own edge (1-2 px inside) gets the dark band too.
                float inner = here.r * (1.0 - min(min(
                    SAMPLE_TEXTURE2D_LOD(_SelMask, sampler_SelMask, uv + float2(1.5, 0) * texel, 0).r,
                    SAMPLE_TEXTURE2D_LOD(_SelMask, sampler_SelMask, uv - float2(1.5, 0) * texel, 0).r), min(
                    SAMPLE_TEXTURE2D_LOD(_SelMask, sampler_SelMask, uv + float2(0, 1.5) * texel, 0).r,
                    SAMPLE_TEXTURE2D_LOD(_SelMask, sampler_SelMask, uv - float2(0, 1.5) * texel, 0).r)));
                float dark = saturate(max(back * (1.0 - here.r), inner) - outl) * _OutlineColor.a;
                float g = glow * (1.0 - here.g) + here.g * 0.12;  // halo outside, faint sheen on the object
                g *= 1.0 - outl;

                float oa = outl * _OutlineColor.a;
                float ga = g * _GlowColor.a;
                float3 rgb = _OutlineColor.rgb * oa + _GlowColor.rgb * ga;
                float alpha = saturate(oa + ga * 0.5 + dark * 0.7);   // the glow mostly adds light; the dark band darkens
                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
}
