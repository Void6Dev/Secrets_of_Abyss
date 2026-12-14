// Чудовище в толще воды, на экран (DeepBeast.Render.cs). Цель с величинами рисует
// DeepBeastMesh.fx; здесь из них получается цвет: основа — цвет самой толщи (вершинный цвет),
// поверх тела медленно идут клубы мути, огни светятся сами. Голова — спрайт в своей цели,
// уже освещённый: ей нужны только дымка и те же клубы.

float uTime;

sampler uImage0 : register(s0);
sampler uNoise : register(s1);  // тайловый шум, wrap

float2 uWorldOrigin;    // px мира в левом верхнем углу цели
float2 uWorldSize;      // сколько px мира накрывает цель
float uVeil;            // 1 — за толщей, 0 — уже у самого стекла, мути между вами нет
float uHeadVis;         // насколько видно голову сквозь толщу
float uGlow;            // сила огней: днём у поверхности слабее
float3 uGlowColor;

static const float DarkTone = 0.10;     // цвет тела: доля цвета толщи за ним
static const float SheenGain = 0.60;    // свет на спине, в цвете толщи
static const float3 SheenFloor = float3(0.09, 0.26, 0.44);  // и в черноте он не гаснет совсем: контур угадывается
static const float3 SheenClose = float3(0.13, 0.21, 0.30);  // вплотную чешуя серее: цвет ей давала толща
static const float VeilFar = 0.55;      // клубы мути: насколько закрывают дальнее
static const float VeilNear = 0.30;     // и ближнее

// Клубы мути между зрителем и телом: два слоя шума, ползут в разные стороны.
// Ближнее закрывают слабо, дальнее — почти целиком
float Veil(float2 uv, float vis)
{
    float2 world = uWorldOrigin + uv * uWorldSize;
    float n = tex2Dlod(uNoise, float4(world / 1500.0 + float2(frac(uTime * 0.006), frac(uTime * 0.002)), 0.0, 0.0)).r * 0.6
            + tex2Dlod(uNoise, float4(world / 640.0 - float2(frac(uTime * 0.009), frac(uTime * 0.004)), 0.0, 0.0)).r * 0.4;
    float clear = smoothstep(0.42, 0.66, n);
    return 1.0 - lerp(VeilFar, VeilNear, saturate(vis * 1.6)) * (1.0 - clear) * uVeil;
}

float4 CompositePS(float4 murk : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float4 s = tex2D(uImage0, uv);
    float veil = Veil(uv, s.r);
    float dark = s.r * veil * murk.a;
    float3 color = murk.rgb * dark * DarkTone + max(murk.rgb * SheenGain, lerp(SheenClose, SheenFloor, uVeil) * murk.a) * (s.g * veil);
    color += uGlowColor * (s.b * uGlow * veil * murk.a);
    return float4(color, dark);
}

float4 HeadPS(float4 murk : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    return tex2D(uImage0, uv) * (uHeadVis * Veil(uv, uHeadVis) * murk.a);
}

technique Technique1
{
    pass CompositePass
    {
        PixelShader = compile ps_3_0 CompositePS();
    }
    pass HeadPass
    {
        PixelShader = compile ps_3_0 HeadPS();
    }
}
