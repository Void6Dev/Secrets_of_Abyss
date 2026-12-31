// Шлакоед (LavaWormFx.cs): всё, что на нём и вокруг него горит. Палитр две: огонь Косы огненной бури
// и цвета озера с его задником (uLake); обе от сажи до накала, ступенями, без дизеринга и ореолов. Сетка — арт-пиксель 2x2.
//   BodyPass  — сам спрайт червя как нарисован: лава только светлеет или остывает целым куском, вокруг неё тёмный контур;
//   FlamePass — огненная грива вдоль спины, за телом; им же горят лужи и чужой огонь на черве;
//   CrownPass — всплеск лавы: низкий вал со светлым гребнем и струи дугами, опадая, рвутся на капли;
//   FoamPass  — пена там, где тело входит в лаву;
//   SwellPass — бугор на поверхности: он сейчас вынырнет; им же бегут волны после всплеска;
//   MawPass   — сгусток, который червь копит между крючьями перед плевком;
//   TailPass  — огненный хвост за тем, что летит;
//   BurstPass — взрыв: вспышка, рваные языки, середина выгорает первой.
// Рисовать в Immediate + AlphaBlend (premultiplied), точечно. Квады без поворота: угол — внутри, сетка цела.
// fxc: /Op

sampler uImage0 : register(s0); // BodyPass — лист спрайта, остальные не читают
sampler uNoise : register(s1);  // SwampNoise, wrap
sampler uGlow : register(s2);   // BodyPass — лавовые пиксели того же листа

#define NODES 14

float uTime;
float uLake;             // 0 — огонь Преисподней, 1 — цвета озера с нашим задником
float uSeed;
float2 uSizePx;          // квад, px
float2 uAt;              // опорная точка в кваде, px
float4 uA;               // параметры прохода — см. начало каждого
float4 uB;
float4 uSpine[NODES];    // FlamePass: xy — точка тела, z — полуширина, w — сила огня; шаг между точками одинаков
// BodyPass
float2 uSheet;           // лист, px
float4 uFrame;           // кадр в листе: x, y, ширина, высота
float uLava;             // 1 — у куска есть лава, 0 — нет

static const float PixelPx = 2.0;
static const float Tau = 6.2831853;

static const float3 CSoot = float3(46.0, 18.0, 20.0) / 255.0;
static const float3 CMaroon = float3(112.0, 24.0, 10.0) / 255.0;
static const float3 CEmber = float3(176.0, 40.0, 6.0) / 255.0;
static const float3 CRed = float3(232.0, 66.0, 6.0) / 255.0;
static const float3 COrange = float3(254.0, 121.0, 10.0) / 255.0;
static const float3 CGold = float3(255.0, 176.0, 44.0) / 255.0;
static const float3 CYellow = float3(255.0, 221.0, 110.0) / 255.0;
static const float3 CPale = float3(255.0, 246.0, 206.0) / 255.0;
// Пыль факела: так горит Инферно на всех врагах (HellfireAura.fx)
static const float3 CTorchRed = float3(214.0, 52.0, 6.0) / 255.0;
static const float3 CTorchOrange = float3(254.0, 121.0, 2.0) / 255.0;
static const float3 CTorchYellow = float3(253.0, 206.0, 24.0) / 255.0;

// Те же ступени в тон озера и его задника (lake.py, anim.py): uLake — насколько проступил задник
static const float3 LSoot = float3(47.0, 16.0, 24.0) / 255.0;
static const float3 LMaroon = float3(116.0, 39.0, 34.0) / 255.0;
static const float3 LEmber = float3(156.0, 48.0, 28.0) / 255.0;
static const float3 LRed = float3(198.0, 68.0, 26.0) / 255.0;
static const float3 LOrange = float3(236.0, 108.0, 34.0) / 255.0;
static const float3 LGold = float3(253.0, 156.0, 54.0) / 255.0;
static const float3 LYellow = float3(255.0, 202.0, 92.0) / 255.0;
static const float3 LPale = float3(255.0, 236.0, 164.0) / 255.0;

float3 Steps(float t, float3 a, float3 b, float3 c, float3 d, float3 e, float3 f, float3 g, float3 h)
{
    float3 r = lerp(a, b, step(0.10, t));
    r = lerp(r, c, step(0.22, t));
    r = lerp(r, d, step(0.35, t));
    r = lerp(r, e, step(0.50, t));
    r = lerp(r, f, step(0.66, t));
    r = lerp(r, g, step(0.80, t));
    return lerp(r, h, step(0.93, t));
}

float3 Ramp(float t)
{
    return lerp(Steps(t, CSoot, CMaroon, CEmber, CRed, COrange, CGold, CYellow, CPale),
        Steps(t, LSoot, LMaroon, LEmber, LRed, LOrange, LGold, LYellow, LPale), uLake);
}

// Лава, нарисованная на спрайте: те же переходы, но в цветах озера
float3 LakeLava(float3 c)
{
    float t = dot(c, float3(0.30, 0.59, 0.11));
    float3 r = lerp(LSoot, LMaroon, saturate((t - 0.10) / 0.09));
    r = lerp(r, float3(0.70, 0.25, 0.13), saturate((t - 0.19) / 0.12));
    r = lerp(r, float3(0.90, 0.38, 0.13), saturate((t - 0.31) / 0.14));
    r = lerp(r, float3(0.97, 0.54, 0.17), saturate((t - 0.45) / 0.14));
    r = lerp(r, float3(1.00, 0.68, 0.24), saturate((t - 0.59) / 0.13));
    r = lerp(r, float3(1.00, 0.83, 0.42), saturate((t - 0.72) / 0.14));
    r = lerp(r, float3(1.00, 0.95, 0.70), saturate((t - 0.86) / 0.10));
    return lerp(c, r, uLake * 0.85);
}

float N(float x, float y)
{
    return tex2Dlod(uNoise, float4(x, y, 0.0, 0.0)).r;
}

float2 Cell(float2 uv)
{
    return (floor(uv * uSizePx / PixelPx) + 0.5) * PixelPx;
}

float4 Paint(float heat, float on)
{
    return float4(Ramp(heat) * on, on);
}

// ---------- ТЕЛО ----------

float Mask(sampler sheet, float2 texel)
{
    float2 inside = step(uFrame.xy, texel) * step(texel, uFrame.xy + uFrame.zw);
    return tex2Dlod(sheet, float4(texel / uSheet, 0.0, 0.0)).a * inside.x * inside.y;
}

// uA: жар -1..1 (темнее или светлее, чем нарисовано), остывание 0..1, вспышка 0..1, высота над лавой 0..1
// Шума здесь нет намеренно: рисунок колец и пасти должен читаться
float4 BodyPS(float4 light : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float4 c = tex2D(uImage0, uv);
    float2 texel = (floor(uv * uSheet / PixelPx) + 0.5) * PixelPx;
    // Белое ядро лавы в маску не попало, но светится и оно
    float lava = max(Mask(uGlow, texel), step(0.97, c.r) * step(0.62, c.g)) * uLava * step(0.5, c.a);

    float3 molten = LakeLava(c.rgb);
    molten = lerp(molten, molten * float3(0.90, 0.62, 0.50), saturate(-uA.x));
    molten = lerp(molten, lerp(CPale, LPale, uLake), saturate(uA.x) * 0.42 * saturate(c.g * 1.5));
    // Остывает по той же палитре: от белого к углям
    molten = lerp(molten, Ramp(dot(c.rgb, float3(0.40, 0.42, 0.18)) * (1.0 - 0.68 * uA.y)), step(0.02, uA.y));

    float body = dot(c.rgb, float3(0.34, 0.44, 0.22));
    // Рыжий свет лавы красил любой камень в коричневый, а пережжённый — в оливковый. Яркость берём от света, оттенок — почти свой
    float3 lamp = min(max(light.r, max(light.g, light.b)), 0.86) * float3(1.0, 0.90, 0.88);
    lamp = lerp(light.rgb, lamp, lerp(0.40, 0.82, uLake));
    float3 stone = c.rgb * lamp * lerp(float3(1.10, 1.00, 0.93), float3(1.0, 1.0, 1.0), uA.w);
    stone *= lerp(float3(1.0, 1.0, 1.0), float3(0.66, 0.62, 0.70), uA.y);
    float3 color = lerp(stone, molten, lava);
    color += float3(1.0, 0.46, 0.12) * uA.z * (0.20 + body * 1.2);      // вот-вот рванёт

    // Лава нарисована без контура, и на фоне огня её край терялся
    float beside = max(Mask(uGlow, texel + float2(2.0, 0.0)), Mask(uGlow, texel - float2(2.0, 0.0))) * uLava;
    float edge = step(0.5, beside) * step(c.a, 0.5);
    return lerp(float4(color, 1.0) * c.a, float4(CSoot * 0.72, 1.0), edge);
}

// ---------- ГРИВА ----------

// Гребень языков: у каждого своя высота, к верхушке он сужается и гнётся. s — место вдоль тела, k — высота 0..1,
// pace — ширина языка, high — их средняя высота. Чем глубже внутри, тем больше ответ
float Tongues(float s, float edge, float k, float pace, float shift, float high, float fat, float speed)
{
    float u = s / pace + shift + (N(edge * 0.0042 - uTime * 0.42 + shift, s * 0.0011 + uSeed) - 0.45) * saturate(k * 1.3);
    float first = floor(u), best = -9.0;
    [unroll] for (int j = -1; j <= 1; j++)
    {
        float i = first + j;
        float r = N(i * 0.137 + shift, i * 0.071 + uSeed);
        float tall = high * (0.45 + 0.90 * r) * (0.72 + 0.28 * sin(uTime * 6.0 * speed + r * 40.0));
        float x = abs(u - i - 0.5) * 2.0 / fat;
        best = max(best, 1.0 - k / max(tall, 0.05) - x * (0.62 + 0.38 * x));
    }
    return best;
}

// Клетка ищет ближайшую точку тела: сколько до его края и на каком месте вдоль тела. Языки растут от края, верхушки
// сносит ветром вдоль тела. uA: высота языков, сторона (1/-1 — спина слева или справа по ходу к хвосту, 0 — обе),
// поверхность лавы (px квада), 1 — цвета пыли факела. uB: xy — ветер, z — шаг между точками, w — жар
float4 FlamePS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = Cell(uv);
    float t = uTime;
    float edge = 1000.0, along = 0.0, power = 0.0, wide = 0.0;
    float2 off = float2(0.0, 1.0), way = float2(1.0, 0.0);
    [unroll] for (int i = 0; i < NODES - 1; i++)
    {
        float2 ab = uSpine[i + 1].xy - uSpine[i].xy;
        float2 d = p - uSpine[i].xy;
        float h = saturate(dot(d, ab) / max(dot(ab, ab), 0.01));
        d -= ab * h;
        float2 rest = lerp(uSpine[i].zw, uSpine[i + 1].zw, h);
        float far = length(d) - rest.x;
        float closer = step(far, edge);
        edge = lerp(edge, far, closer);
        along = lerp(along, i + h, closer);
        power = lerp(power, rest.y, closer);
        wide = lerp(wide, rest.x, closer);
        off = lerp(off, d, closer);
        way = lerp(way, ab, closer);
    }
    off /= max(length(off), 0.01);
    way /= max(length(way), 0.01);
    float back = dot(off, float2(way.y, -way.x));
    // На макушке точка тела одна на всех: там место отсчитываем по самой клетке, иначе языки расходятся веером в пузырь
    float ahead = dot(off, way);
    float reach = wide + max(edge, 0.0);
    float s = along * uB.z + ahead * reach - dot(uB.xy, way) * max(reach * abs(back) - wide, 0.0) - t * 16.0;

    // Перед мордой огня нет: грива начинается с затылка
    float turned = lerp(smoothstep(-1.0, -0.55, ahead), smoothstep(0.05, 0.75, back * uA.y) * smoothstep(-0.95, -0.35, ahead), abs(uA.y));
    float lifted = 0.62 + 0.38 * dot(off, uB.xy);
    float tall = uA.x * power * turned * clamp(lifted, 0.30, 1.25) + 0.01;
    float k = max(edge, 0.0) / tall;
    float pace = clamp(uA.x / 84.0, 0.45, 1.15);

    // Дальний ряд — крупные тёмные языки, ближний — мельче и горячее
    float f = max(Tongues(s, edge, k, 40.0 * pace, 0.11, 1.45, 1.80, 0.8) * 0.72, Tongues(s, edge, k, 25.0 * pace, 0.57, 0.80, 1.70, 1.2) * 0.92);
    f += (N(s * 0.0068 + uSeed, edge * 0.0026 - t * 0.46) - 0.45) * 0.35;
    float on = step(0.0, f) * step(p.y, uA.z) * step(4.0, tall);
    float hot = f + (uB.w - 0.7) * 0.22;
    float3 fire = lerp(lerp(lerp(CEmber, CRed, step(0.13, hot)), COrange, step(0.36, hot)), CGold, step(0.62, hot));
    float3 calm = lerp(lerp(lerp(LRed, LOrange, step(0.13, hot)), LGold, step(0.36, hot)), LYellow, step(0.62, hot));
    fire = lerp(fire, calm, uLake);
    float3 torch = lerp(lerp(CTorchRed, CTorchOrange, step(0.24, f)), CTorchYellow, step(0.52, f));
    return float4(lerp(fire, torch, uA.w) * on, on);
}

// ---------- ВСПЛЕСК ----------

// Лава плещет, а не горит: низкий вал со светлым гребнем и струи дугами, на конце каждой тяжёлая капля.
// uAt — середина на поверхности. uA: возраст 0..1, полуширина, высота
// uB: x — ближний край 1 / дальний 0
#define JETS 7

float4 CrownPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = Cell(uv) - uAt;
    float age = uA.x, up = -p.y;
    float grown = 1.0 - (1.0 - saturate(age / 0.24)) * (1.0 - saturate(age / 0.24));
    float fall = saturate((age - 0.24) / 0.76);

    // Вал расходится от середины и оседает
    float x = p.x / (uA.y * (0.55 + 0.45 * grown + 0.40 * fall));
    float ax = abs(x);
    float hump = saturate(1.0 - ax) * (0.45 + 1.5 * ax);
    float lump = N(x * 0.34 + uSeed, 0.31 + age * 0.22) * 0.75 + N(x * 1.10 - uSeed, 0.83 + age * 0.35) * 0.25;
    float top = uA.z * 0.74 * hump * (0.42 + 1.05 * smoothstep(0.24, 0.66, lump)) * grown * (1.0 - fall) * (1.0 - fall);
    float v = top - up;
    float wall = step(0.0, v) * step(0.0, up) * step(3.0, top);
    float heat = lerp(0.40, 0.56, saturate(1.0 - up / max(top, 1.0))) + (N(p.x * 0.012 + uSeed, up * 0.016 + age * 1.3) - 0.45) * 0.34 - age * 0.12;
    heat = lerp(heat, 0.84 - age * 0.30, step(v, 5.0));
    heat = max(heat, 0.24);
    float on = wall;

    // Струи: у каждой своя дуга; видно ту часть, что ещё льётся
    [unroll] for (int i = 0; i < JETS; i++)
    {
        float r = N(i * 0.137 + uSeed * 0.31, i * 0.291 + uB.x * 0.4), q = N(i * 0.411 + 0.2, uSeed * 0.17 + i * 0.077);
        float lean = (i + 0.5) / JETS * 2.0 - 1.0 + (r - 0.45) * 0.24;
        lean = (lean < 0.0 ? -1.0 : 1.0) * max(abs(lean), lerp(0.30, 0.52, uB.x));
        float high = uA.z * (0.46 + 0.95 * q) * (1.0 - 0.40 * abs(lean));
        float from = lean * uA.y * 0.42, run = lean * uA.y * 0.80;
        float flight = 0.50 + 0.34 * q, late = 0.02 + 0.13 * r;
        float head = (age - late) / flight, tail = max(head - 0.34 - 0.22 * r, 0.0);
        float h = min(head, 1.0);
        float u = clamp((p.x - from) / run, tail, max(h, tail));
        float2 at = float2(from + run * u, 4.0 * high * u * (1.0 - u));
        float slope = 4.0 * high * (1.0 - 2.0 * u) / run;
        float inside = step(tail, (p.x - from) / run) * step((p.x - from) / run, h);
        float2 miss = float2(p.x, up) - at;
        float far = lerp(length(miss), abs(miss.y) / sqrt(1.0 + slope * slope), inside);
        float2 tip = float2(from + run * h, 4.0 * high * h * (1.0 - h));
        float ball = length(float2(p.x, up) - tip);
        float part = saturate((u - tail) / max(h - tail, 0.02));      // 0 — хвост струи, 1 — капля впереди
        float full = (6.5 + 5.5 * r) * (1.0 - 0.40 * age);
        float wide = full * (0.22 + 0.78 * part * part) * (0.80 + 0.45 * N(part * 0.35 + i * 0.23, uSeed));
        float drop = full * 1.12;
        float hit = max(step(far, wide), step(ball, drop)) * step(tail, 0.98) * step(0.0, head) * step(tail, h) * step(0.0, up);
        // Опадая, струя рвётся на капли
        hit *= max(step(ball, drop), step(saturate((age - 0.34) * 1.7), 0.20 + 0.9 * N(u * 1.9 + i * 0.37, uSeed + 0.6)));
        float rim = saturate(min(far / max(wide, 0.1), ball / drop));
        float glow = 0.98 - 0.34 * u - 0.44 * rim * rim - 0.05 * (1.0 - uB.x);
        heat = lerp(heat, max(glow, 0.30), hit);
        on = max(on, hit);
    }
    return Paint(heat, on);
}

// ---------- ПЕНА ----------

// Там, где тело входит в лаву, кипит светлая пена, как у подножий скал на заднике: тот же темп, те же четыре тона.
// uAt — середина на поверхности. uA: сила 0..1, полуширина тела, на сколько пена расходится, высота
float4 FoamPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = Cell(uv) - uAt;
    float up = -p.y, beat = floor(uTime * 7.5);
    float far = max(abs(p.x) - uA.y, 0.0) / uA.z;
    float wash = 1.0 + 0.30 * sin(beat * 0.84 - abs(p.x) * 0.07 + uSeed);
    float n = N(p.x * 0.0150 + uSeed, beat * 0.119) * 0.6 + N(p.x * 0.047 - uSeed, beat * 0.173 + 0.4) * 0.4;
    float top = uA.w * uA.x * wash * (1.0 - far) * (0.25 + 2.0 * saturate(n - 0.28));
    // Дальше от тела полоса рвётся на куски
    float on = step(0.0, top - up) * step(-2.0, up) * step(far, 1.0) * step(far * 0.52, n + 0.05) * step(2.0, top);
    return Paint(0.90 - far * 0.34 - saturate(up / max(top, 1.0)) * 0.20 + (n - 0.45) * 0.30, on);
}

// ---------- БУГОР ----------

// uAt — середина на поверхности. uA: сила 0..1, полуширина, высота, кипение 0..1
float4 SwellPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = Cell(uv) - uAt;
    float up = -p.y, t = uTime;
    float x = p.x / uA.y;
    float dome = saturate(1.0 - x * x);
    dome *= dome;
    float lump = N(p.x * 0.0085 + uSeed, t * 0.33) - 0.45;
    float top = uA.z * uA.x * dome * (1.0 + 1.1 * lump * uA.w);
    float v = top - up;
    // Кипит: из бугра рвутся короткие языки
    float n = N(p.x * 0.0105 + uSeed, p.y * 0.0052 + t * 0.72) * 0.6 + N(p.x * 0.024, p.y * 0.011 + t * 1.25) * 0.4;
    float lick = uA.w * uA.x * dome * 46.0 * saturate((n - 0.42) * 2.6);
    float on = step(0.0, up) * step(0.0, v + lick) * step(abs(x), 1.0) * step(2.0, top + lick);
    float inside = step(0.0, v);
    float crust = N(p.x * 0.012 + uSeed, up * 0.020 - t * 0.12);
    float heat = lerp(0.70 - 0.55 * saturate(-v / max(lick, 1.0)),
        0.42 + 0.34 * dome * uA.x * (0.35 + 0.65 * uA.w) + (crust - 0.45) * 0.30 + 0.26 * step(v, 3.0), inside);
    return Paint(heat, on);
}

// ---------- ПАСТЬ ----------

// uA: сила 0..1, радиус
float4 MawPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = Cell(uv) - uAt;
    float t = uTime, wide = uA.y * uA.x;
    // Шар с коротким языком вверх, край чуть дышит
    float2 q = p / max(wide, 1.0);
    q.x *= 1.0 + 0.55 * saturate(-q.y - 0.35);
    q.y *= lerp(1.0, 0.66, step(q.y, 0.0));
    float wave = N(p.x * 0.010 + uSeed, p.y * 0.006 + t * 0.55) - 0.47;
    float v = 1.0 - length(q) + wave * 0.55 * saturate(length(q) * 1.4 - 0.2);
    return Paint(0.26 + v * 0.98, step(0.02, v) * step(3.0, wide));
}

// ---------- ХВОСТ ----------

// uAt — голова. uA: xy — куда летит (единичный), z — длина, w — полуширина. uB: жар, круглая голова 0/1
float4 TailPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 d = Cell(uv) - uAt;
    float t = uTime, wide = uA.w;
    float back = -dot(d, uA.xy), off = d.x * -uA.y + d.y * uA.x;
    float u = saturate(back / uA.z);
    float sway = (N(back * 0.0040 - t * 1.1, uSeed) - 0.45) * wide * 1.7 * u;
    float w = wide * pow(1.0 - u, 0.62);
    float side = abs(off + sway) / max(w, 0.5);
    float nose = back < 0.0 ? length(float2(back * 1.15, off)) / wide : side;
    float run = N(back * 0.0050 - t * 1.75, off * 0.0125 + uSeed);
    float v = 1.0 - nose;
    float f = v * (1.25 - 0.55 * u) + (run - 0.46) * (0.55 + 1.5 * u) - 0.36 * u;
    float on = step(0.02, f) * step(back, uA.z) * step(nose, 1.0);
    return Paint((0.20 + f * 0.92) * (0.55 + 0.45 * uB.x) + 0.10 * uB.x, on * step(0.01, uB.x));
}

// ---------- ВЗРЫВ ----------

// uAt — середина. uA: возраст 0..1, размах, 1 — о землю (вниз не бьёт), вытянут вверх 0..1
float4 BurstPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 d = Cell(uv) - uAt;
    float age = uA.x;
    float grow = 1.0 - pow(1.0 - age, 3.2);
    float2 q = d / uA.y;
    q.y += age * age * 0.26;
    q.y *= lerp(1.0, 0.70, uA.w);
    float bend = N(q.x * 0.22 + uSeed, q.y * 0.22 - uSeed + age * 0.12);
    float r = length(q) * (0.80 + 0.42 * bend) + 0.0001;
    float2 way = q / length(q + 0.0001);
    float tongue = N(way.x * 0.19 + uSeed, way.y * 0.19 + uSeed * 1.7) * 0.5 + N(way.x * 0.62 - uSeed, way.y * 0.62) * 0.5;
    float front = grow * (0.42 + 0.92 * saturate((tongue - 0.18) * 1.55));
    float curl = N(q.x * 0.34 + uSeed + bend * 0.22, q.y * 0.34 + age * 0.30 - tongue * 0.18) * 0.78 + N(q.x * 0.80 - uSeed, q.y * 0.80 + age * 0.55) * 0.22;
    float shell = saturate((front - r) / 0.34);
    // Догорая, рвётся на клочья; сплошной дыры посередине нет
    float inner = saturate(1.0 - r / max(front, 0.01));
    float tear = curl - 0.02 - age * age * 0.80 + shell * 0.20 * (1.0 - age) - inner * 0.42 * smoothstep(0.25, 0.8, age);
    float ground = lerp(1.0, step(d.y, 0.0), uA.z);
    float on = step(0.001, front - r) * step(0.0, tear) * ground * step(age, 0.999);
    float deep = saturate(min(shell, tear * 2.2));
    float heat = 0.32 + deep * 0.54 + (curl - 0.45) * 0.16 - age * 0.38 + 0.50 * saturate(1.0 - age * 5.0) + 0.12 * uLake * deep;
    return Paint(max(heat, 0.0), on);
}

technique Technique1
{
    pass BodyPass { PixelShader = compile ps_3_0 BodyPS(); }
    pass FlamePass { PixelShader = compile ps_3_0 FlamePS(); }
    pass CrownPass { PixelShader = compile ps_3_0 CrownPS(); }
    pass FoamPass { PixelShader = compile ps_3_0 FoamPS(); }
    pass SwellPass { PixelShader = compile ps_3_0 SwellPS(); }
    pass MawPass { PixelShader = compile ps_3_0 MawPS(); }
    pass TailPass { PixelShader = compile ps_3_0 TailPS(); }
    pass BurstPass { PixelShader = compile ps_3_0 BurstPS(); }
}
