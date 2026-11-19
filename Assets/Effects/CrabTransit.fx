// Переход призыва Короля-краба: волна накрывает экран со стороны моря и уносит игрока,
// на том конце отступает и открывает берег. Экранные координаты, пиксели 2x2 мировой сетки
// (размер арт-пикселя на экране — uPixel). Палитра — как у приливной стены (TideCurtain.fx).
//   • гребень: верх волны бежит впереди низа и нависает; кромка — толстая пена с дырами,
//     за ней отрываются клочья пены, перед ней летят брызги кучками;
//   • толща: у кромки светлая вода, глубже — синяя, не чёрная; сверху свет — каустика
//     (сетка бликов от поверхности) и косые лучи; ступени цвета с дизерингом;
//   • пузыри редкие и круглые, поднимаются, покачиваясь;
//   • на отступлении (uTrail) хвост волны тоже пенится.
// Рисовать в Immediate + AlphaBlend (premultiplied).

sampler uImage0 : register(s0); // квад, не читается
sampler uImage1 : register(s1); // WaveNoise.png, wrap (SoAVfx.BindNoise)
float uTime;
float2 uScreen;   // размер экрана в px
float uPixel;     // арт-пиксель на экране, px
float uLead;      // передний край вдоль хода, px (у низа экрана)
float uTrail;     // хвост вдоль хода, px; < -10000 — хвоста нет
float uDir;       // 1 — волна идёт слева направо
float uOverhang;  // насколько верх волны опережает низ, px

static const float3 Abyss = float3(0.02, 0.09, 0.19);
static const float3 Deep  = float3(0.035, 0.15, 0.28);
static const float3 Mid   = float3(0.05, 0.33, 0.52);
static const float3 Lite  = float3(0.22, 0.62, 0.78);
static const float3 Crest = float3(0.45, 0.82, 0.90);
static const float3 Foam  = float3(0.88, 0.97, 1.00);

float N(float2 p)
{
    return tex2D(uImage1, p).r;
}

float Hash21(float2 p)
{
    float3 q = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

// Каустика: сетка бликов, которую рябь поверхности бросает на глубину. Плавная, без мелкой
// ряби текстуры шума; 0 — тень, 1 — яркая нить
float Caustic(float2 uv, float time)
{
    float2 p = fmod(uv * 6.2831, 6.2831) - 250.0;
    float2 i = p;
    float c = 1.0;
    const float inten = 0.005;
    for (int n = 0; n < 4; n++)
    {
        float tt = time * (1.0 - 3.5 / (n + 1.0));
        i = p + float2(cos(tt - i.x) + sin(tt + i.y), sin(tt - i.y) + cos(tt + i.x));
        c += 1.0 / length(float2(p.x / (sin(i.x + tt) / inten), p.y / (cos(i.y + tt) / inten)));
    }
    c /= 4.0;
    c = 1.17 - pow(abs(c), 1.4);
    return saturate(pow(abs(c), 8.0));
}

float Bayer(float2 cell)
{
    return fmod(cell.x, 2.0) * 0.5 + fmod(cell.y, 2.0) * 0.25 + 0.125;
}

// Круглый пузырь: кольцо в клетке из нескольких арт-пикселей. 0 — нет, 1 — обод, 2 — блик
float Bubble(float2 a, float t, float cellPx, float chance, float seed)
{
    float2 q = float2(a.x, a.y + t * (40.0 + 30.0 * seed)) / cellPx;
    float2 id = floor(q);
    float h = Hash21(id + seed * 37.0);
    if (h < 1.0 - chance)
        return 0.0;
    float2 f = frac(q) - 0.5;
    f.x += sin(t * 2.0 + h * 40.0) * 0.12; // покачивается
    float r = lerp(0.22, 0.4, frac(h * 7.0));
    float d = length(f);
    float rim = step(d, r) * step(r - 0.16, d);
    float glint = step(length(f - float2(-0.1, -0.1)), 0.08);
    return max(rim, glint * 2.0);
}

float4 TransitPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 cell = floor(uv * uScreen / uPixel);
    float2 p = (cell + 0.5) * uPixel;
    float t = uTime;
    float along = uDir > 0 ? p.x : uScreen.x - p.x;
    float height = 1.0 - p.y / uScreen.y; // 0 — низ, 1 — верх

    // Кромка: наклон гребня, медленная крупная волна по высоте и мелкая дрожь
    float lean = uOverhang * height * height;
    float roll = (N(float2(p.y / 600.0 - t * 0.05, 0.31)) - 0.5) * 120.0;
    float rip = (N(float2(0.17, p.y / 140.0 - t * 0.45)) - 0.5) * 28.0;
    float front = uLead + lean + roll + rip;
    float d = front - along; // > 0 — в воде

    bool hasTail = uTrail > -10000.0;
    float tail = uTrail + lean * 0.6 + (N(float2(p.y / 500.0 + t * 0.06, 0.83)) - 0.5) * 110.0
               + (N(float2(0.71, p.y / 260.0 + t * 0.3)) - 0.5) * 30.0;
    float e = hasTail ? along - tail : 100000.0;

    // Брызги перед кромкой: кучки по 2x2 арт-пикселя, сносятся вперёд, гуще у гребня
    float2 sprayCell = floor(float2(along - t * 90.0, p.y) / (uPixel * 2.0));
    float sprayZone = step(-70.0 - 50.0 * height, d) * step(d, -2.0) * step(0.0, e);
    float sprayDensity = (0.06 + 0.12 * height) * saturate(1.0 + d / (70.0 + 50.0 * height));
    float spray = sprayZone * step(1.0 - sprayDensity, Hash21(sprayCell + floor(t * 8.0) * 3.0));

    float water = step(0.0, d) * step(0.0, e);
    if (water + spray <= 0.0)
        return float4(0, 0, 0, 0);

    // Толща: ступени от кромки вглубь, сверху светлее
    float depth = saturate(d / 420.0) * 0.75 + (1.0 - height) * 0.35;
    if (hasTail)
        depth -= saturate(1.0 - e / 180.0) * 0.45;
    float level = saturate(depth) * 3.2 + (Bayer(cell) - 0.5) * 0.7;
    float3 col = level < 0.7 ? Lite : level < 1.6 ? Mid : level < 2.5 ? Deep : Abyss;

    // Каустика: крупная сетка бликов в верхней части толщи; две ступени яркости с дизерингом
    float lightK = saturate(height * 1.4 - 0.35);
    float caustic = Caustic(p / 1900.0 + float2(0.37, 0.11), t * 0.35) * lightK;
    float cStep = caustic * 1.6 + (Bayer(cell) - 0.5) * 0.35;
    col = lerp(col, Mid, step(0.35, cStep) * 0.55);
    col = lerp(col, Lite, step(0.85, cStep) * 0.8);

    // Широкие косые лучи от поверхности: сумма медленных синусов, края лучей — шахматкой
    float u = p.x + p.y * 0.35;
    float rays = sin(u * 0.0041 + t * 0.21) * 0.5 + sin(u * 0.0097 - t * 0.13) * 0.3 + sin(u * 0.0023 + 1.7) * 0.4;
    float rayK = saturate((rays - 0.45) * 3.0) * lightK;
    col = lerp(col, Mid, step(Bayer(cell), rayK) * 0.5 * step(1.6, level));

    // Клочья пены, оторванные от кромки: длинные, вдоль хода, только недалеко за кромкой
    float streakN = N(float2(along / 380.0 - t * 0.12, p.y / 70.0));
    float streak = step(0.82 + saturate(d / 300.0) * 0.15, streakN) * step(24.0, d) * step(d, 300.0);
    col = lerp(col, Crest, streak);

    // Пузыри: редкие, два размера
    float b1 = Bubble(float2(along, p.y), t, uPixel * 8.0, 0.006, 0.0);
    float b2 = Bubble(float2(along + 300.0, p.y), t * 0.7, uPixel * 5.0, 0.004, 1.0);
    float bub = max(b1, b2) * step(12.0, d);
    col = lerp(col, Crest, saturate(bub) * 0.85);
    col = lerp(col, Foam, step(1.5, bub));

    // Кромка: толстая пена с дырами и светлая полоса за ней; у гребня пена толще
    float foamW = 16.0 + 16.0 * N(float2(0.43, p.y / 60.0 - t * 0.7)) + 22.0 * height * height;
    float holes = step(0.36, N(float2(along / 40.0 - t * 0.2, p.y / 34.0)));
    float foamFront = step(d, foamW) * max(holes, step(d, foamW * 0.45));
    float crestBand = step(d, foamW + 22.0) * (1.0 - foamFront);
    float tailW = 12.0 + 14.0 * N(float2(0.12, p.y / 90.0 + t * 0.4));
    float tailHoles = step(0.3, N(float2(along / 46.0 + t * 0.2, p.y / 40.0)));
    float foamTail = hasTail ? step(e, tailW) * max(tailHoles, step(e, tailW * 0.5)) : 0.0;
    crestBand = max(crestBand, hasTail ? step(e, tailW + 26.0) * (1.0 - foamTail) : 0.0);
    col = lerp(col, Crest, crestBand);
    col = lerp(col, Foam, saturate(foamFront + foamTail));
    col = lerp(col, Foam, spray);

    float alpha = saturate(water + spray * 0.9);
    return float4(col * alpha, alpha);
}

technique Technique1
{
    pass TransitPass
    {
        PixelShader = compile ps_3_0 TransitPS();
    }
}
