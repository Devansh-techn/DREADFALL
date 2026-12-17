// Original shader (AI Quest Generator P3). Unlit vertical gradient for the sky dome (horizon / zenith / ground) with a soft sun glow.
Shader "Roguelite/Sky"
{
    Properties
    {
        _Zenith ("Zenith", Color) = (0.1,0.15,0.3,1)
        _Horizon ("Horizon", Color) = (0.6,0.5,0.4,1)
        _Ground ("Below horizon", Color) = (0.05,0.05,0.06,1)
        _SunDir ("Sun direction", Vector) = (0.3,0.4,0.8,0)
        _SunColor ("Sun glow", Color) = (1,0.8,0.5,1)
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            fixed4 _Zenith, _Horizon, _Ground, _SunColor; float4 _SunDir;
            struct v2f { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };
            v2f vert (float4 v : POSITION) { v2f o; o.pos = UnityObjectToClipPos(v); o.dir = normalize(v.xyz); return o; }
            fixed4 frag (v2f i) : SV_Target
            {
                float y = i.dir.y;
                fixed3 c = y > 0 ? lerp(_Horizon.rgb, _Zenith.rgb, pow(saturate(y), 0.55)) : lerp(_Horizon.rgb, _Ground.rgb, saturate(-y * 4));
                float sun = pow(saturate(dot(normalize(i.dir), normalize(_SunDir.xyz))), 24);
                c += _SunColor.rgb * sun * 0.8;
                return fixed4(c, 1);
            }
            ENDCG
        }
    }
}
