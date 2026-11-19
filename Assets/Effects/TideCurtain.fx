// Приливная стена Короля-краба (Tide Call): сплошная водяная завеса на всю высоту.
// Стену по-прежнему несут отдельные валы KingCrabWave (режим стены), но каждый рисует свой
// кусок одной завесы: шум, пена и наклон считаются в МИРОВЫХ координатах, поэтому соседние
// куски стыкуются без шва. Верхние валы отстают от нижних — передний край завесы наклонён.
//   • передний край — рваная пенная кромка, вода в толще темнеет к спине;
//   • струи бегут вверх по стене, в толще поднимаются пузыри и кружит песок;
//   • брешь — воздушный карман: кромки над и под ним пенятся, вниз срываются капли;
//   • верхний вал — гребень нависает вперёд завитком, над ним брызги;
//   • за спиной тянется шлейф водяной пыли шахматкой — видно, что стена движется;
//   • нижний вал — кипящая белая вода у грунта.
// Стена встаёт из грунта и оседает обратно: воды нет выше uSpan.w.
// Пиксели 2x2 по мировой сетке. Рисовать в Immediate + AlphaBlend (premultiplied).

sampler uImage0 : register(s0); // квад, не читается
sampler uImage1 : register(s1); // WaveNoise.png, wrap (SoAVfx.BindNoise)
float uTime;
float uOpacity;
float2 uSizePx;   // размер квада в мировых px
float2 uWorldTL;  // мировой левый верхний угол квада (кратен 2)
float4 uFront;    // x — X переднего края на высоте y, z — направление хода, w — сдвиг края на px высоты
float4 uSpan;     // x — верх куска, y — низ куска (мир), z — толщина воды, w — выше этого Y воды нет (подъём)
float4 uEdges;    // x — над куском брешь или небо, y — под куском брешь, z — гребень (верхний вал), w — грунт под куском
float3 uLight;    // освещённость мира: толща темнеет ночью, пена светится

static const float PixelPx = 2.0;
static const float WakePx = 124.0;   // шлейф брызг за спиной: не ранит, поэтому редкий и шахматкой
static const float LipPx = 12.0;    // насколько гребень нависает вперёд
// Бирюза и белая пена — язык прилива. Толща светлее фона: стена обязана читаться на тёмном небе шторма
static const float3 Deep  = float3(0.04, 0.26, 0.44);
static const float3 Mid   = float3(0.07, 0.46, 0.64);
static const float3 Lite  = float3(0.28, 0.74, 0.86);
static const float3 Crest = float3(0.55, 0.90, 0.95);
static const float3 Foam  = float3(0.88, 0.97, 1.00);
static const float3 Grit  = float3(0.16, 0.17, 0.36); // песок прилива в толще (цвет Tidesand в тени)

float N(float2 p)
{
    return tex2D(uImage1, p).r;
}

// Хеш без sin: мировые координаты — десятки тысяч px
float Hash21(float2 p)
{
    float3 q = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

float4 CurtainPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cell = floor(uv * uSizePx / PixelPx);
    float2 p = uWorldTL + (cell + 0.5) * PixelPx; // центр арт-пикселя в мире
    float t = uTime;
    float dir = uFront.z;
    float thick = uSpan.z;

    // Глубина за передним краем: > 0 — в воде. Край наклонён и дрожит
    float frontX = uFront.x + dir * (p.y - uFront.y) * uFront.w;
    float rip = (N(float2(0.21, p.y / 90.0 - t * 0.6)) - 0.5) * 10.0;
    float s = (frontX - p.x) * dir + rip;
    // Гребень нависает вперёд: верхние px верхнего вала выдвинуты завитком
    float lipK = uEdges.z * saturate(1.0 - (p.y - uSpan.x + 16.0) / 30.0);
    s += LipPx * lipK * lipK;
    float back = thick + (N(float2(0.63, p.y / 70.0 + t * 0.3)) - 0.5) * 18.0;

    // Верх: у гребня передний край выше спины — стена клонится вперёд; у бреши — рваная кромка
    float edgeN = N(float2(p.x / 60.0 + t * 0.5, 0.41));
    float top = uSpan.x;
    if (uEdges.z > 0.5)
        top -= 16.0 * saturate(1.0 - s / thick) + 8.0 * edgeN;
    else if (uEdges.x > 0.5)
        top += (edgeN - 0.5) * 8.0;
    float bottom = uSpan.y;
    if (uEdges.y > 0.5)
        bottom += (N(float2(p.x / 50.0 - t * 0.4, 0.77)) - 0.5) * 8.0;
    float rise = uSpan.w + (N(float2(p.x / 40.0 + t * 0.8, 0.12)) - 0.5) * 10.0;
    float roof = max(top, rise);

    float water = step(0.0, s) * step(s, back) * step(roof, p.y) * step(p.y, bottom);

    // Толща: светлая кромка спереди, к спине глубже; струи вверх по стене
    float k = saturate(s / thick);
    float streak = step(0.63, N(float2(s / 60.0 + 0.13, p.y / 140.0 + t * 0.9)));
    float band = saturate(floor(k * 4.0) / 4.0 - streak * 0.25);
    float3 col = band < 0.25 ? Lite : band < 0.5 ? lerp(Mid, Lite, 0.5) : band < 0.75 ? Mid : Deep;

    // Пена: передний край, верх (гребень, брешь, растущая кромка), низ над брешью
    float foamFront = step(s, 7.0 + 9.0 * N(float2(0.37, p.y / 40.0 - t * 1.2)));
    float foamTop = step(p.y - roof, 4.0 + 6.0 * edgeN) * step(0.5, max(max(uEdges.x, uEdges.z), step(top, rise)));
    float foamBottom = uEdges.y * step(bottom - p.y, 4.0 + 4.0 * N(float2(p.x / 30.0, 0.9)));
    float foam = saturate(foamFront + foamTop + foamBottom);

    // Брешь подсвечивает кромки изнутри: у воздушного кармана вода светлее
    float nearGap = max(uEdges.x * (1.0 - uEdges.z) * saturate(1.0 - (p.y - top) / 18.0),
                        uEdges.y * saturate(1.0 - (bottom - p.y) / 18.0));
    col = lerp(col, Crest, nearGap * 0.6);

    // Пузыри поднимаются, песок кружит — в системе отсчёта стены, пиксель в пиксель
    float2 bubbleCell = floor(float2(s, p.y + t * 60.0) / PixelPx);
    float bubble = step(0.992, Hash21(bubbleCell)) * step(6.0, s);
    float2 gritCell = floor(float2(s + sin(p.y * 0.05 + t) * 4.0, p.y + t * 18.0) / PixelPx);
    float grit = step(0.994, Hash21(gritCell + 71.0)) * step(10.0, s);
    col = lerp(col, Grit, grit);
    col = lerp(col, Crest, bubble);

    // Белая вода у грунта: кипит выше там, где шумнее
    float wwTop = 10.0 + 10.0 * N(float2(p.x / 70.0 - t * 0.7, 0.21));
    float ww = uEdges.w * water * step(uSpan.y - p.y, wwTop);
    float speck = step(N(float2(p.x / 20.0 - t * 1.1, p.y / 16.0 + t * 0.6)), 0.35);
    col = lerp(col, Foam, foam);
    col = lerp(col, lerp(Foam, lerp(Lite, Foam, 0.4), speck), ww);

    // Спина растекается: последние px — полупрозрачная дымка шахматкой
    float haze = step(back - 8.0, s);
    float checker = fmod(cell.x + cell.y, 2.0);
    float alpha = water * lerp(0.94, 0.55 * checker, haze);

    // Шлейф за спиной: водяная пыль редеет с расстоянием, полосы тянутся вдоль хода
    float wakeD = s - back;
    float wakeK = step(0.0, wakeD) * step(wakeD, WakePx) * step(roof + 6.0, p.y) * step(p.y, bottom);
    float wakeStreak = N(float2(wakeD / 140.0 + t * 0.2, p.y / 14.0));
    float wakeA = (1.0 - wakeD / WakePx) * (0.5 + 0.5 * wakeStreak);
    float bayer = fmod(cell.x, 2.0) * 0.5 + fmod(cell.y, 2.0) * 0.25 + 0.125;
    float wake = wakeK * step(bayer, wakeA * 0.9);
    col = lerp(col, lerp(Mid, Lite, wakeStreak), wake);
    alpha = max(alpha, wake * 0.6);

    // Брызги над гребнем и капли из-под бреши: отдельные пиксели, мерцают
    float flick = floor(t * 12.0);
    float spray = uEdges.z * step(0.0, s) * step(s, thick * 0.6) * step(p.y, roof) * step(roof - 26.0, p.y)
                * step(0.93 + 0.06 * saturate((roof - p.y) / 26.0), Hash21(cell + uWorldTL / PixelPx + flick * 17.0));
    float2 dripCell = floor(float2(p.x, p.y - t * 90.0) / PixelPx);
    float drip = uEdges.y * step(bottom, p.y) * step(p.y, bottom + 18.0) * step(0.0, s) * step(s, back)
               * step(0.985, Hash21(dripCell + 13.0));
    col = lerp(col, Foam, saturate(spray + drip));
    alpha = max(alpha, saturate(spray + drip) * 0.9);

    // Пена светится и ночью, толща темнеет вместе с миром
    float3 lit = col * lerp(uLight, 1.0, saturate(foam + ww + spray + drip) * 0.6);
    alpha *= uOpacity;
    return float4(lit * alpha, alpha);
}

technique Technique1
{
    pass CurtainPass
    {
        PixelShader = compile ps_3_0 CurtainPS();
    }
}
