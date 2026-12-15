Shader "Hidden/SSMP/CloakTile" {
    Properties { _MainTex ("Art", 2D) = "white" {} }
    SubShader {
        Cull Off ZWrite Off ZTest Always
        Pass {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment paint
            #pragma target 3.0
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _Region;
            float _Linear;
            float3 _Shadow;
            float3 _Main;
            float3 _Light;
            float4 paint(v2f_img i) : SV_Target {
                float4 raw = tex2D(_MainTex, _Region.xy + i.uv * _Region.zw);
                if (raw.a == 0) return raw;
                float3 c = (_Linear > .5 ? LinearToGammaSpace(raw.rgb) : raw.rgb) * 255.;
                float chroma = c.r - c.g;
                if (chroma <= 1 || c.r <= c.b) return raw;
                float axis = (c.b - c.g) / max(2., chroma);
                float amount = smoothstep(1., 7., chroma) * smoothstep(-.48, -.13, axis) * (1. - smoothstep(.69, .96, axis));
                amount *= smoothstep(.14, .33, chroma / max(1., c.r));
                float shade = smoothstep(.24, .555, axis) * (1. - smoothstep(88., 124., c.r));
                float light = smoothstep(121., 168., c.r);
                float coverage = saturate(chroma / lerp(57., 49., shade));
                float3 delta = lerp(_Main - float3(121,64,75), _Shadow - float3(80,31,59), shade);
                delta = lerp(delta, _Light - float3(168,111,124), light);
                float3 mapped = saturate((c + delta * amount * coverage) / 255.);
                return float4(_Linear > .5 ? GammaToLinearSpace(mapped) : mapped,raw.a);
            }
            ENDCG
        }
    }
}
