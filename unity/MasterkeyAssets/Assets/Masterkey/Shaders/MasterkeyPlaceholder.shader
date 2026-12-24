// 佔位 shader：建置時讓材質有 shader，改寫後由遊戲的 shader 取代。
Shader "Hidden/Masterkey/Placeholder"
{
    Properties
    {
        _Color ("Color", Color) = (0.1, 0.1, 0.1, 1)
        // 自製材質的貼圖欄位，名稱同 870 的 shader；改寫時保留（tools/unity/relink_bundle.py apply_shader）。
        _MainTex ("Diffuse (A = specular)", 2D) = "white" {}
        _BumpMap ("Normal (DXT5nm)", 2D) = "bump" {}
        _SpecMap ("Gloss", 2D) = "white" {}
    }
    SubShader
    {
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _Color;
            float4 vert(float4 v : POSITION) : SV_POSITION { return UnityObjectToClipPos(v); }
            fixed4 frag() : SV_Target { return _Color; }
            ENDCG
        }
    }
}
