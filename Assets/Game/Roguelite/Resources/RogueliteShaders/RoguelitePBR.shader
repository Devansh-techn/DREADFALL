// P5 physically based surface shader (Built-in pipeline, Standard lighting model).
// Albedo x vertex colour (Quaternius trim sheets tint by vertex colour), tangent-space normal map,
// mask map (R metallic, G occlusion, A smoothness), emission, alpha clip (hair cards) and a faint
// view rim that keeps characters readable against dark backgrounds. Original code.
Shader "Roguelite/PBR"
{
    Properties
    {
        _Color ("Tint", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _BumpMap ("Normal", 2D) = "bump" {}
        _BumpScale ("Normal strength", Float) = 1
        _MaskMap ("Mask (R metal, G AO, A smooth)", 2D) = "white" {}
        _Glossiness ("Smoothness scale", Range(0,1.5)) = 1
        _Metallic ("Metallic scale", Range(0,1)) = 1
        _OcclusionStrength ("Occlusion", Range(0,1)) = 1
        _UseVertexColor ("Use vertex colour", Float) = 0
        _EmissionColor ("Emission", Color) = (0,0,0,0)
        _RimColor ("Rim", Color) = (0.35,0.38,0.45,1)
        _RimPower ("Rim power", Float) = 4
        _Cutoff ("Alpha clip", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 300
        Cull Back
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow
        #pragma target 3.0
        sampler2D _MainTex, _BumpMap, _MaskMap;
        fixed4 _Color, _EmissionColor, _RimColor;
        half _Glossiness, _Metallic, _OcclusionStrength, _UseVertexColor, _BumpScale, _RimPower, _Cutoff;
        struct Input { float2 uv_MainTex; float4 color : COLOR; float3 viewDir; };
        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            if (_UseVertexColor > 0.5) c.rgb *= IN.color.rgb;
            clip(c.a - _Cutoff);
            fixed4 m = tex2D(_MaskMap, IN.uv_MainTex);
            o.Albedo = c.rgb;
            o.Normal = UnpackScaleNormal(tex2D(_BumpMap, IN.uv_MainTex), _BumpScale);
            o.Metallic = saturate(m.r * _Metallic);
            o.Smoothness = saturate(m.a * _Glossiness);
            o.Occlusion = lerp(1, m.g, _OcclusionStrength);
            half rim = pow(1.0 - saturate(dot(normalize(IN.viewDir), o.Normal)), _RimPower);
            o.Emission = _EmissionColor.rgb + _RimColor.rgb * rim * 0.35 * c.rgb;
            o.Alpha = c.a;
        }
        ENDCG
    }
    FallBack "Standard"
}
