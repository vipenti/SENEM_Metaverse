// Contorno "a guscio" (inverted hull) per evidenziare uno studente.
// Disegna le facce posteriori della mesh spinte in fuori lungo le normali, di uno spessore
// costante in pixel: il modello originale copre l'interno e resta visibile solo il bordo.
// Built-in Render Pipeline; compatibile con VR single-pass instanced e multi-pass.
Shader "SENEM/Outline"
{
    Properties
    {
        _OutlineColor ("Colore", Color) = (1, 0.78, 0.15, 1)
        _OutlineWidth ("Spessore (pixel)", Range(0, 10)) = 1.2
    }
    SubShader
    {
        Tags { "Queue" = "Geometry+10" "RenderType" = "Opaque" }

        Pass
        {
            Name "OUTLINE"
            Cull Front
            ZWrite On

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _OutlineColor;
            float _OutlineWidth;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                o.pos = UnityObjectToClipPos(v.vertex);
                // normale in spazio vista -> direzione sullo schermo
                float3 viewNormal = mul((float3x3)UNITY_MATRIX_IT_MV, v.normal);
                float2 dir = TransformViewToProjection(viewNormal.xy);
                dir = normalize(dir + 1e-5);
                // * w / risoluzione: lo spessore resta uguale in pixel a qualsiasi distanza
                o.pos.xy += dir * _OutlineWidth * 2.0 * o.pos.w / _ScreenParams.xy;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                return _OutlineColor;
            }
            ENDCG
        }
    }
    Fallback Off
}
