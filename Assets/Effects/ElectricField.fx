// Электрическое поле — телеграф разряда (медуза-тень). Круг ровно в радиус удара:
//   • кромка — рваное искрящее кольцо, по мере заряда смыкается из обрывков в целое;
//   • внутри — трескучие нити по гребням шума, их становится больше к концу заряда;
//   • излом нитей и кромки меняется рывками (CrackleHz), а не плывёт — поле трещит;
//   • в последней четверти поле мигает — разряд сейчас;
//   • uActive = 1 — разряд идёт: кромка целая, нитей больше, вместо мигания неровное
//     потрескивание (цвет поля — красноватый — задаёт вызывающий).
// Пиксели 2x2, как у спрайтов. Рисовать в Immediate + AlphaBlend (premultiplied).

sampler uImage0 : register(s0); // текстура квада не читается
float uOpacity;
float uTime;
float uProgress;  // 0..1: доля заряда до разряда
float3 uColor;
float2 uSizePx;   // диаметр поля в мировых px (x = y)
float uActive;    // 0 — заряд (телеграф), 1 — поле бьёт

static const float PixelPx = 2.0;
static const float CrackleHz = 14.0;

float Hash(float2 p)
{
    return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
}

float Noise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(Hash(i), Hash(i + float2(1.0, 0.0)), f.x),
                lerp(Hash(i + float2(0.0, 1.0)), Hash(i + 1.0), f.x), f.y);
}

float4 FieldPS(float2 uv : TEXCOORD0) : COLOR0
{
    float cells = max(uSizePx.x / PixelPx, 1.0);
    float2 cell = floor(uv * cells) + 0.5;
    float2 p = cell / cells * 2.0 - 1.0;  // -1..1 от центра
    float r = length(p);
    float artPx = 2.0 / cells;            // один арт-пиксель в единицах p

    float tick = floor(uTime * CrackleHz);
    float2 around = p / max(r, 0.001);    // направление без шва atan2

    // Кромка: радиус дрожит по шуму, кольцо в арт-пиксель толщиной.
    // Сначала из него видны только обрывки, к концу заряда оно смыкается
    float edgeR = 0.93 + 0.06 * (Noise(around * 3.0 + tick * 0.61) - 0.5);
    float ring = step(abs(r - edgeR), artPx * 0.75);
    float gaps = Noise(around * 4.5 + tick * 1.37);
    ring *= step(lerp(0.62, 0.12, uProgress) * (1.0 - uActive), gaps);
    float inside = step(r, edgeR);

    // Нити: гребни двух слоёв шума — тонкие ломаные линии, которые перескакивают каждый тик
    float2 q = p * 3.4;
    float n = Noise(q + float2(tick * 1.7, tick * 0.9)) * 0.65 + Noise(q * 2.1 - tick * 1.3) * 0.35;
    float ridge = 1.0 - abs(n * 2.0 - 1.0);
    float filament = step(lerp(lerp(0.975, 0.9, uProgress), 0.87, uActive), ridge) * inside;

    // Слабая заливка, к кромке плотнее — читается как граница поля, а не пятно
    float tint = inside * (0.05 + 0.12 * uProgress + 0.08 * uActive) * (0.5 + 0.5 * r * r);

    float appear = max(smoothstep(0.0, 0.2, uProgress), uActive);
    float late = smoothstep(0.75, 1.0, uProgress);
    float blink = lerp(1.0 - 0.55 * late * step(0.0, sin(uTime * 42.0)),
                       0.8 + 0.2 * Hash(float2(tick, 7.0)), uActive);

    float bright = saturate(filament * 0.8 + ring);
    float alpha = (tint + 0.7 * filament + 0.9 * ring) * appear * blink * uOpacity;
    float3 color = lerp(uColor, 1.0, bright * 0.55);
    // Альфа ниже яркости: поле наполовину светится — в чёрной воде горит, а не закрашивает
    return float4(color * alpha, alpha * 0.55);
}

technique Technique1
{
    pass FieldPass
    {
        PixelShader = compile ps_3_0 FieldPS();
    }
}
