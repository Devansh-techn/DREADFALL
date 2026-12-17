// Original shader (AI Quest Generator P3). Built-in RP image effect: bloom (prefilter + dual downsample/upsample),
// then a composite pass with filmic tone curve, contrast/saturation grading, colour tint and vignette.
Shader "Hidden/Roguelite/PostFX"
{
    Properties { _MainTex ("", 2D) = "white" {} _BloomTex ("", 2D) = "black" {} }
    CGINCLUDE
    #include "UnityCG.cginc"
    sampler2D _MainTex; float4 _MainTex_TexelSize;
    sampler2D _BloomTex;
    float _Threshold, _Knee, _BloomIntensity, _Exposure, _Contrast, _Saturation, _Vignette;
    float4 _Tint, _Lift;
    struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
    v2f vert (appdata_img v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord; return o; }
    half3 Box4(float2 uv, float d)
    {
        float4 o = _MainTex_TexelSize.xyxy * float4(-d, -d, d, d);
        return (tex2D(_MainTex, uv + o.xy).rgb + tex2D(_MainTex, uv + o.zy).rgb + tex2D(_MainTex, uv + o.xw).rgb + tex2D(_MainTex, uv + o.zw).rgb) * 0.25;
    }
    half4 FragPrefilter (v2f i) : SV_Target
    {
        half3 c = Box4(i.uv, 1);
        // Guard: one NaN/Inf scene pixel would otherwise spread through the down/up chain as a black block.
        c = (any(isnan(c)) || any(isinf(c))) ? half3(0, 0, 0) : c;
        c = min(max(c, half3(0, 0, 0)), half3(64, 64, 64)); // D3D11 min/max return the non-NaN operand
        half br = max(c.r, max(c.g, c.b));
        half soft = clamp(br - _Threshold + _Knee, 0, 2 * _Knee);
        soft = soft * soft / (4 * _Knee + 1e-4);
        half contrib = max(soft, br - _Threshold) / max(br, 1e-4);
        return half4(c * contrib, 1);
    }
    half4 FragDown (v2f i) : SV_Target { return half4(Box4(i.uv, 1), 1); }
    half4 FragUp (v2f i) : SV_Target { return half4(Box4(i.uv, 0.5), 1); }
    half4 FragComposite (v2f i) : SV_Target
    {
        half3 c = tex2D(_MainTex, i.uv).rgb;
        if (any(isnan(c)) || any(isinf(c))) c = half3(0, 0, 0);
        half3 b = tex2D(_BloomTex, i.uv).rgb;
        if (any(isnan(b)) || any(isinf(b))) b = half3(0, 0, 0);
        c = min(max(c, half3(0, 0, 0)), half3(64, 64, 64));
        b = min(max(b, half3(0, 0, 0)), half3(64, 64, 64));
        c += b * _BloomIntensity;
        c *= _Exposure;
        c = c / (1 + c * 0.18) * 1.18;                  // gentle filmic shoulder (keeps LDR mids, rolls off highlights)
        c = saturate(c + _Lift.rgb * (1 - c));           // lift shadows toward the mood colour
        half l = dot(c, half3(0.2126, 0.7152, 0.0722));
        c = lerp(l.xxx, c, _Saturation);
        c = saturate((c - 0.5) * _Contrast + 0.5);
        c *= _Tint.rgb;
        float2 d = i.uv - 0.5;
        c *= 1 - _Vignette * smoothstep(0.25, 0.85, dot(d, d) * 2.2);
        return half4(c, 1);
    }
    ENDCG
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass { CGPROGRAM
            #pragma vertex vert
            #pragma fragment FragPrefilter
            ENDCG }
        Pass { CGPROGRAM
            #pragma vertex vert
            #pragma fragment FragDown
            ENDCG }
        Pass { Blend One One
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment FragUp
            ENDCG }
        Pass { CGPROGRAM
            #pragma vertex vert
            #pragma fragment FragComposite
            ENDCG }
    }
}
