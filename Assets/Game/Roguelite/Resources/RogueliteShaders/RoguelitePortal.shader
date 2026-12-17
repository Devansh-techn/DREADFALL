// Original shader (AI Quest Generator P3). Animated swirling portal veil: two scrolling, rotating noise layers, emissive, additive edge glow.
Shader "Roguelite/Portal"
{
    Properties
    {
        _Noise ("Noise", 2D) = "white" {}
        _ColorA ("Core colour", Color) = (1,0.6,0.2,1)
        _ColorB ("Edge colour", Color) = (0.2,0.05,0.4,1)
        _Speed ("Swirl speed", Float) = 0.6
        _Intensity ("Intensity", Float) = 1.6
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Blend One One ZWrite Off Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _Noise; fixed4 _ColorA, _ColorB; float _Speed, _Intensity;
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert (appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord.xy; return o; }
            float2 rot(float2 p, float a) { float s = sin(a), c = cos(a); return float2(c * p.x - s * p.y, s * p.x + c * p.y); }
            fixed4 frag (v2f i) : SV_Target
            {
                float2 p = i.uv * 2 - 1;
                p.x *= 0.85;
                float r = length(p);
                float t = _Time.y * _Speed;
                float a1 = tex2D(_Noise, rot(p, t + r * 2.5) * 0.6 + 0.5).r;
                float a2 = tex2D(_Noise, rot(p * 1.7, -t * 1.3 + r * 4) * 0.5 + 0.5).r;
                float swirl = a1 * 0.6 + a2 * 0.6;
                float edge = smoothstep(1.05, 0.55, r);
                float core = smoothstep(0.9, 0.0, r);
                fixed3 c = lerp(_ColorB.rgb, _ColorA.rgb, saturate(core + swirl * 0.5)) * (swirl * 0.8 + core * 0.7) * edge * _Intensity;
                return fixed4(c, 1);
            }
            ENDCG
        }
    }
}
