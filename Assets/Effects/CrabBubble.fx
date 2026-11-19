sampler uImage0 : register(s0);
float uOpacity;
float uTime;
float uProgress; // PopPass: 0..1 прогресс лопания
float uSeed;     // пер-снарядная вариация (задаётся из C#)
float2 uSizePx;  // размер квада в мировых px: форма считается по клеткам 2x2, как спрайты
float uDome;     // 1 — купол «Последнего прилива»: тонкая оболочка без ядра и бликов снаряда

// Центр клетки арта: пузырь и его брызги не мылятся рядом с пиксельным королём
float2 SnapUv(float2 uv)
{
    float2 cells = max(uSizePx / 2.0, 4.0);
    return (floor(uv * cells) + 0.5) / cells;
}

static const float TAU = 6.2831853;

// Пузырь-снаряд: плотная светлая оболочка, светящееся ядро (оно и ранит — ядро ярче оболочки),
// крупный блик. Оболочка дрожит. Не мыльный пузырь, а заряд воды
float4 BubblePS(float2 uv : TEXCOORD0) : COLOR0
{
    uv = SnapUv(uv);
    float2 c = uv - 0.5;
    float ang = atan2(c.y, c.x);
    float dist = length(c) * 2.0;

    // Дрожь оболочки
    float wobble = sin(ang * 3.0 + uTime * 5.2 + uSeed) * 0.05
                 + sin(ang * 5.0 - uTime * 7.0 + uSeed * 2.0) * 0.028;
    float radius = 0.72 + wobble;

    // Оболочка в две ступени: белая кромка и бирюзовое тело под ней
    float edge = abs(dist - radius);
    float rim = step(edge, lerp(0.055, 0.016, uDome));
    float band = step(edge, lerp(0.13, 0.05, uDome)) * step(dist, radius);

    // Перелив по окружности — только оттенок, в сине-бирюзовой гамме
    float hue = ang / TAU + uTime * 0.15 + uSeed;
    float3 irid = 0.5 + 0.5 * cos(TAU * (hue + float3(0.0, 0.33, 0.67)));
    float3 bandColor = lerp(float3(0.2, 0.72, 1.0), irid * float3(0.5, 0.9, 1.2), 0.3);

    // Ядро: пульсирует, ступенями
    float pulse = 0.88 + 0.12 * sin(uTime * 9.0 + uSeed * 3.0);
    float core = saturate(1.0 - dist / (radius * 0.62 * pulse));
    core = floor(core * 3.0 + 0.7) / 3.0 * (1.0 - uDome);
    float fill = step(dist, radius) * lerp(0.2, 0.07, uDome);

    // Блик-полумесяц сверху-слева и малый снизу-справа (только внутри пузыря)
    float inside = step(dist, radius - 0.05) * (1.0 - uDome);
    float spec = step(length(c - float2(-0.15, -0.17)), 0.085);
    float spec2 = step(length(c - float2(0.14, 0.16)), 0.04) * 0.7;

    float3 col = float3(0.85, 0.97, 1.0) * rim
               + bandColor * band * (1.0 - rim) * 0.8
               + float3(0.16, 0.5, 0.9) * fill
               + float3(0.35, 0.8, 1.0) * core * 0.85
               + float3(1.0, 1.0, 1.0) * (spec + spec2) * inside;

    // Альфа = 1: аддитивный бленд, uOpacity гасит линейно
    return float4(col * uOpacity, 1.0);
}

// Лопание: оболочка разлетается, рвётся на дуги, капли летят наружу
float4 PopPS(float2 uv : TEXCOORD0) : COLOR0
{
    uv = SnapUv(uv);
    float2 c = uv - 0.5;
    float ang = atan2(c.y, c.x);
    float dist = length(c) * 2.0;
    float p = saturate(uProgress);

    // Фронт разлетающейся оболочки
    float radius = 0.5 + p * 0.7;
    float shell = saturate(1.0 - abs(dist - radius) / 0.09);
    shell = pow(shell, 1.6);

    // Разрыв на дуги: угловой хэш сегмента, порог растёт с прогрессом
    float seg = floor((ang / TAU + 0.5) * 12.0);
    float h = frac(sin(seg * 12.9898 + uSeed * 78.233) * 43758.5453);
    shell *= step(p * 1.15, h);

    float3 col = float3(0.5, 0.85, 1.5) * shell;

    // Капли по фиксированным углам, летят чуть впереди фронта
    for (int i = 0; i < 8; i++)
    {
        float a = (i / 8.0) * TAU + uSeed;
        float rr = radius * (1.05 + 0.15 * frac(sin(i * 7.13 + uSeed) * 917.31));
        float2 dropPos = float2(cos(a), sin(a)) * rr * 0.5;
        float drop = pow(saturate(1.0 - length(c - dropPos) / 0.05), 2.0);
        col += float3(0.8, 1.0, 1.4) * drop;
    }

    // Короткая вспышка в центре в первый момент
    float flash = saturate(1.0 - dist / 0.5) * saturate(1.0 - p * 3.0) * 0.8;
    col += float3(0.9, 1.1, 1.4) * flash;

    return float4(col * (1.0 - p) * uOpacity, 1.0);
}

technique Technique1
{
    pass BubblePass
    {
        PixelShader = compile ps_3_0 BubblePS();
    }
    pass PopPass
    {
        PixelShader = compile ps_3_0 PopPS();
    }
}
