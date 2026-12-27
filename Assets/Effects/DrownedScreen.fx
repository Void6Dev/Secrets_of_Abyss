// Экран утопленника (DrownedScreenFx, аксессуар «Тёплый осколок»). Один проход, на uLevel = 0 — тождество:
//   • uLevel — вода встаёт снизу экрана до самого верха (0..1), кромка волнистая, с пеной. Под ней мир
//     колышется целыми арт-пикселями, синеет и бледнеет, бегут блики и пузыри, сверху падают лучи;
//   • uDepth — сколько времени ушло (0..1): лучи гаснут, толща темнеет и смыкается вокруг игрока.
//     До конца отсчёта темнота не глухая: добычу должно быть видно;
//   • uSink — игрока тянет на дно (0..1): темнота смыкается совсем, последним гаснет осколок;
//   • uKillers — убийцы игрока (WarmShardMarks): вода вокруг них прозрачная и тёплая, темнота их не прячет;
//   • uHeart — удар сердца (0..1): тёплый свет осколка на миг раздвигает темноту.
// uv * uScreenResolution — мировые пиксели от левого верхнего угла видимой области, uHero — в них же.
sampler uImage0 : register(s0);
sampler uImage1 : register(s1);
float3 uColor;
float3 uSecondaryColor;
float uOpacity;
float2 uScreenResolution;
float2 uScreenPosition;
float2 uTargetPosition;
float2 uDirection;
float uProgress;
float uTime;
float uIntensity;
float2 uImageOffset;
float2 uZoom;

float2 uHero;
float2 uOrigin;   // мировой угол видимой области: рябь и пузыри стоят в мире, а не едут с камерой
float uLevel;
float uDepth;
float uSink;
float uHeart;
float4 uKillers[8]; // центр и полуразмер, как uHero; нулевой размер — пусто
float uClock;     // секунды, без скачков ванильного uTime

static const float3 Luma = float3(0.299, 0.587, 0.114);
static const float3 Shallow = float3(0.42, 0.80, 0.86);
static const float3 Deep = float3(0.16, 0.36, 0.52);
static const float3 Abyss = float3(0.012, 0.035, 0.07);
static const float3 Foam = float3(0.80, 0.97, 0.96);
static const float3 Ember = float3(1.0, 0.66, 0.28);

float Hash(float2 p)
{
    return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
}

float4 DrownedPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 view = uv * uScreenResolution;
    float2 cell = floor((view + uOrigin) / 2.0) * 2.0;
    float2 at = cell - uOrigin;                       // арт-пиксель в координатах экрана

    // Кромка воды: от нижнего края за верхний
    float wave = sin(cell.x * 0.021 + uClock * 3.1) * 9.0 + sin(cell.x * 0.047 - uClock * 4.3) * 5.0;
    float surface = lerp(uScreenResolution.y + 24.0, -40.0, uLevel) + floor(wave / 2.0) * 2.0;
    float under = at.y - surface;                     // > 0 — под водой
    float3 dry = tex2D(uImage0, uv).rgb;
    if (under < 0.0 || uLevel <= 0.0)
        return float4(dry, 1.0);

    float fromHero = length((at - uHero) * float2(1.0, 1.15));

    // Свет убийц: 1 на теле, спадает ступенями
    float lit = 0.0;
    for (int i = 0; i < 8; i++)
    {
        float away = length((at - uKillers[i].xy) / max(uKillers[i].zw, 1.0));
        lit = max(lit, (1.0 - smoothstep(0.8, 1.7, away)) * step(1.0, uKillers[i].z));
    }
    lit = floor(lit * 8.0 + 0.5) / 8.0 * (1.0 - uSink);

    // Мир колышется; у самого игрока спокойно, чтобы драться
    float calm = smoothstep(40.0, 260.0, fromHero) * (1.0 - lit);
    float2 wob = float2(sin(cell.y * 0.041 + uClock * 2.2) + 0.5 * sin(cell.y * 0.10 - uClock * 3.1),
                        cos(cell.x * 0.037 - uClock * 1.8));
    float2 shift = round(wob * lerp(0.4, 2.2, calm)) * 2.0;
    float3 col = tex2D(uImage0, clamp(uv + shift / uScreenResolution, 0.001, 0.999)).rgb;

    // Цвет толщи: яркость сцены остаётся, оттенок уходит в синеву; тёплое и красное бледнеет
    float lum = dot(col, Luma);
    float3 water = lerp(Shallow, Deep, saturate(uDepth * 0.75 + at.y / uScreenResolution.y * 0.25));
    // У самого героя вода прозрачнее: осколок в груди должен остаться тёплым
    float tint = lerp(0.26, 0.68, smoothstep(14.0, 84.0, fromHero) * (1.0 - lit));
    col = lerp(col, water * lum * 1.75, tint) + water * 0.045;

    // Блики: тонкая сетка света, как на дне мелководья
    float ca = sin(cell.x * 0.033 + uClock * 1.3) * sin(cell.y * 0.041 - uClock * 1.1)
             + sin((cell.x + cell.y * 0.6) * 0.023 + uClock * 0.8);
    float net = 1.0 - smoothstep(0.0, 0.10, abs(ca - 0.55));
    col += Shallow * floor(net * 3.0) / 3.0 * (0.03 + 0.10 * lum) * (1.0 - uDepth);

    // Лучи с поверхности гаснут с глубиной
    float ray = at.x + at.y * 0.42;
    float beams = sin(ray * 0.013 + uClock * 0.22) + 0.6 * sin(ray * 0.031 - uClock * 0.31);
    float fade = saturate(1.0 - at.y / (uScreenResolution.y * lerp(1.0, 0.35, uDepth)));
    col += Shallow * floor(saturate(beams - 0.35) * 8.0) / 8.0 * fade * 0.22 * (1.0 - uDepth * 0.8);

    // Пузыри: в каждой колонке клеток свой, всплывает и уходит вбок
    float2 grid = float2(cell.x / 84.0, (cell.y + uClock * 74.0) / 150.0);
    float2 id = floor(grid);
    float rnd = Hash(id);
    float2 center = (id + float2(0.2 + 0.6 * rnd, 0.2 + 0.6 * Hash(id + 7.3))) * float2(84.0, 150.0);
    center.x += sin(uClock * 2.4 + rnd * 40.0) * 6.0;
    float bubble = length(float2(cell.x, cell.y + uClock * 74.0) - center);
    float size = 2.0 + floor(rnd * 3.0) * 2.0;
    float ring = step(bubble, size) * step(size - 2.4, bubble) * step(0.45, rnd);
    col += Foam * ring * 0.34;

    // Темнота смыкается: край живой
    float reach = lerp(lerp(760.0, 300.0, uDepth), 26.0, uSink) + uHeart * lerp(16.0, 46.0, uDepth) * (1.0 - uSink * 0.7);
    float edge = fromHero + sin(atan2(at.y - uHero.y, at.x - uHero.x) * 5.0 + uClock * 1.4) * 12.0 * (1.0 - uSink);
    float dark = smoothstep(reach * 0.45, reach * 1.35, edge);
    dark = floor(dark * 28.0 + 0.5) / 28.0;
    float cap = lerp(lerp(0.42, 0.74, uDepth), 1.0, uSink);
    col = lerp(col, Abyss, dark * cap * (1.0 - lit * 0.9));
    col += Ember * lit * (0.10 + 0.14 * uHeart);

    // Свет осколка: единственное тёплое, что здесь осталось
    float warm = saturate(1.0 - fromHero / (64.0 + 34.0 * uHeart));
    warm = floor(warm * 6.0) / 6.0;
    col += Ember * warm * (0.07 + 0.20 * uHeart) * (0.5 + 0.5 * uDepth);

    // Пена на кромке
    col = lerp(col, Foam, step(under, 4.0) * 0.85);
    col = lerp(col, Foam, step(4.0, under) * step(under, 12.0) * 0.28);
    return float4(col, 1.0);
}

technique Technique1
{
    pass DrownedPass
    {
        PixelShader = compile ps_3_0 DrownedPS();
    }
}
