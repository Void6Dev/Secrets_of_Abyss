// Чудовище в толще воды, на экран (DeepBeast.Render.cs). Цель с величинами рисует
// DeepBeastMesh.fx; здесь из них получается цвет: тон и материал — по палитре
// DeepBeastPalette.png, свет — цвет самой толщи (вершинный цвет), тот же, что на голове.
// Поверх медленно идут клубы мути, огни светятся сами. Голова — спрайт в своей цели,
// уже освещённый: ей нужны только дымка и те же клубы.

float uTime;

sampler uImage0 : register(s0);
sampler uNoise : register(s1);      // тайловый шум, wrap
sampler uPalette : register(s2);    // тон — по строке, материал — строка

float2 uWorldOrigin;    // px мира в левом верхнем углу цели
float2 uWorldSize;      // сколько px мира накрывает цель
float uVeil;            // 1 — за толщей, 0 — уже у самого стекла, мути между вами нет
float uHeadVis;         // насколько видно голову сквозь толщу
float uGlow;            // сила огней: днём у поверхности слабее
float3 uGlowColor;
float3 uFloor;          // свет, темнее которого тело не бывает: контур угадывается и в черноте
float uMurkLight;       // 1 — светит сама толща (море, у каждого окна свой цвет), 0 — только uFloor
float uGain;            // в логове светлее
float uNear;            // 1 — у самого стекла: цвета свои, а не толщи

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

// Дымка: тело непрозрачно, вдали оно тонет в цвете толщи, а не просвечивает
float4 Hazed(float3 color, float vis, float3 murk)
{
    float cover = 1.0 - (1.0 - vis) * (1.0 - vis);
    return float4(lerp(murk * 0.22, color, vis) * cover, cover);
}

float4 CompositePS(float4 murk : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float4 s = tex2D(uImage0, uv);
    float vis = saturate(s.a);
    float veil = Veil(uv, vis);
    float3 light = max((murk.rgb * 1.5 + murk.b * 0.35) * uMurkLight, uFloor) * uGain;
    light = min(lerp(light, 1.0, 0.45 * uNear), 1.0);
    float3 paint = tex2Dlod(uPalette, float4(s.r, s.g, 0.0, 0.0)).rgb * light;
    float4 body = Hazed(paint, vis * veil, murk.rgb) * step(0.004, vis);
    body.rgb += uGlowColor * (s.b * uGlow * veil);
    return body * murk.a;
}

float4 HeadPS(float4 murk : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float4 head = tex2D(uImage0, uv);
    float vis = uHeadVis * Veil(uv, uHeadVis);
    return Hazed(head.rgb / max(head.a, 0.004), vis, murk.rgb) * (head.a * murk.a);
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
