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
            float3 _Trim;
            float4 _Down;

            float cloth(float2 uv) {
                float4 c = tex2Dlod(_MainTex, float4(uv, 0, 0));
                float red = min(c.r - c.g, c.r - c.b);
                return c.a * smoothstep(.008, _Linear > .5 ? .035 : .075, red);
            }

            float edging(float2 uv) {
                float2 d = _Down.xy;
                float hem = cloth(uv + 2. * d) * (1. - cloth(uv + 4.5 * d)) * (1. - cloth(uv + 9. * d));
                if (_Down.w > .5) {
                    float4 face = tex2Dlod(_MainTex, float4(uv - 9. * d, 0, 0));
                    float collar = cloth(uv - 1.5 * d) * (1. - cloth(uv - 3.5 * d));
                    hem = max(hem, collar * face.a * smoothstep(.35, .65, face.g));
                }
                return hem;
            }

            float4 paint(v2f_img i) : SV_Target {
                float2 uv = _Region.xy + i.uv * _Region.zw;
                float4 raw = tex2D(_MainTex, uv);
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
                if (_Down.z > .5) {
                    mapped = lerp(mapped, _Trim / 255., edging(uv) * amount * coverage);
                }
                return float4(_Linear > .5 ? GammaToLinearSpace(mapped) : mapped,raw.a);
            }
            ENDCG
        }
    }
}
