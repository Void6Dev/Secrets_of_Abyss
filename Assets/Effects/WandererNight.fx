// fxc: /Op
// Ночь, которую Пустотный скиталец приносит с собой в первый акт (WandererNight.cs), и его комета (VoidWanderer.Comet.cs).
// Всё на сетке арт-пикселя (2 px).
//   NightPass — его ночь вместо задника: Млечный Путь аркой (картинка Sky), под ним до горизонта стоит вода и отражает небо,
//               на горизонте гряда облаков (Bank). Здесь — мерцание звёзд, рябь, волны от его ударов, туман у земли, который
//               светится там, где стоит он. Без неба (uSky = 0) остаётся один туман.
//   CometPass — росчерк кометы: раскалённое тело с рваным краем, которое распадается на пряди и звёздную пыль. Тускнеет не
//               прозрачностью, а разрывами. Путь заранее показывает линия прицела (VoidWanderer.Dash.cs, DrawAim).
//   CordPass — струна между звёздами его фигуры; FigurePass — то, что внутри фигуры.
// Рисовать в Immediate + AlphaBlend (premultiplied). Без пре-шейдеров: FNA считает их неверно.

sampler uImage0 : register(s0);
sampler uNoise : register(s1);    // шум (линейно, повтор)
sampler uSkyArt : register(s2);   // Sky.png: небо, по X замкнуто; арт-пиксель = точка
sampler uBankArt : register(s3);  // Bank.png: гряда на горизонте, низ — линия воды

float2 uSize;      // размер квада, px
float2 uShift;     // камера в мире, px: узор едет вслед за ней медленнее
float2 uDrift;     // на сколько сдвинулось само небо, арт-пиксели: одно на картинку, звёзды и созвездия
float uSea;        // линия горизонта в кваде, px
float uFloor;      // ниже этой строки квада неба нет: там подземный задник, px
float uTime;
float uFade;       // насколько ночь его, 0..1
float uSky;        // сколько в ней неба, 0..1; 0 — только туман у земли
float uGround;     // где земля в кваде, px
float uDeep;       // 0..1: чем ближе он к концу, тем ярче рукав
float4 uLamp;      // xy — он сам в кваде, px; z — насколько светит, w — радиус, px
float4 uWaveA;     // волна по небу: xy — откуда, px; z — радиус, px; w — сила
float4 uWaveB;

float4 uComet;     // xy — начало росчерка в кваде, px; zw — направление (единичное)
float4 uTrail;     // x — длина росчерка, px; y — где голова, px от начала; z — полуширина, px; w — возраст 0..1
float uSeed;       // CometPass, CordPass, FigurePass: зерно
float4 uCord;      // CordPass: x — выгиб посередине, px; y — жар 0..1; z — вспышка 0..1; w — распад 0..1. FigurePass: x — заряд 0..1; y — удар 1..0
float4 uCorners[3];// FigurePass: шесть звёзд фигуры в кваде, px, по две

static const float PI = 3.14159;

float Hash(float2 p)
{
    p = p - 289.0 * floor(p / 289.0);
    return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
}

float Bayer2(float2 a) { a = floor(a); return frac(a.x * 0.5 + a.y * a.y * 0.75); }
float Bayer4(float2 a) { return Bayer2(0.5 * a) * 0.25 + Bayer2(a); }

float3 Iris(float t)
{
    float3 c0 = float3(0.46, 0.24, 0.95);
    float3 c1 = float3(0.25, 0.70, 1.00);
    float3 c2 = float3(0.95, 0.42, 0.86);
    float3 c3 = float3(0.30, 0.34, 1.00);
    float s = frac(t) * 4.0;
    float f = frac(s);
    f = f * f * (3.0 - 2.0 * f);
    float3 a = s < 1.0 ? c0 : s < 2.0 ? c1 : s < 3.0 ? c2 : c3;
    float3 b = s < 1.0 ? c1 : s < 2.0 ? c2 : s < 3.0 ? c3 : c0;
    return lerp(a, b, f);
}

float N(float2 p) { return tex2Dlod(uNoise, float4(p, 0.0, 0.0)).r; }

// Звёзды слоя: q — арт-пиксели; chance — доля занятых клеток, rare — доля крестиков среди них
float3 Stars(float2 q, float cell, float chance, float seed, float rare)
{
    float2 c = floor(q / cell);
    float h = Hash(c + seed);
    float2 pos = c * cell + 2.0 + floor(float2(Hash(c + seed + 3.1), Hash(c + seed + 7.7)) * (cell - 4.0));
    float2 d = abs(q - pos);
    float tw = 0.55 + 0.45 * sin(uTime * (0.8 + h * 60.0 % 2.6) + h * 400.0);
    float big = step(h, chance * rare);
    float core = step(d.x + d.y, 0.5);
    float arm = step(min(d.x, d.y), 0.5) * step(max(d.x, d.y), 1.5 + floor(tw * 1.9)) * big;
    float hue = Hash(c + seed + 11.3);
    float3 tint = hue < 0.62 ? float3(0.72, 0.82, 1.0) : hue < 0.84 ? float3(0.96, 0.94, 1.0) : hue < 0.94 ? float3(1.0, 0.86, 0.66) : float3(1.0, 0.66, 0.78);
    return tint * max(core * (0.45 + 0.55 * tw), arm * 0.55 * tw) * step(h, chance);
}

float Wave(float2 ap, float4 wave)
{
    float off = (length(ap - wave.xy) - wave.z) / 150.0;
    return saturate(1.0 - abs(off)) * wave.w;
}

static const float2 SkySize = float2(1400.0, 700.0), SkyMiddle = float2(700.0, 370.0);    // Sky.png и точка, что стоит посередине экрана
static const float2 BankSize = float2(1400.0, 48.0);
static const float ShoreFar = 58.0;                          // от горизонта до берега, арт-пиксели, когда стоишь на земле

// Небо с грядой: q — арт-пиксели экрана от середины, sea — горизонт там же
float3 Above(float2 q, float sea)
{
    float3 col = tex2Dlod(uSkyArt, float4((q + uDrift + SkyMiddle + 0.5) / SkySize, 0.0, 0.0)).rgb;
    float row = q.y - sea + BankSize.y;
    float4 bank = tex2Dlod(uBankArt, float4((q.x + uDrift.x * 1.7 + SkyMiddle.x + 0.5) / BankSize.x, (clamp(row, 0.0, BankSize.y - 1.0) + 0.5) / BankSize.y, 0.0, 0.0));
    return lerp(col, bank.rgb, bank.a * step(0.0, row));
}

float4 NightPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 ap = px * 2.0;
    float up = (uGround - ap.y) / uSize.y;                       // 0 — у земли, растёт вверх
    float2 near = px + floor(uShift * float2(0.110, 0.050));     // туман ближе
    float wave = saturate(Wave(ap, uWaveA) + Wave(ap, uWaveB));
    float waveLvl = floor(wave * 4.0 + 0.5) / 4.0;

    // --- небо и вода ---
    float2 middle = floor(uSize / 4.0);
    float2 q = px - middle;
    float sea = floor(uSea / 2.0) - middle.y;
    float down = q.y - sea;                                      // строк ниже горизонта
    float3 sky;
    if (down < 0.0)
    {
        sky = Above(q, sea);
        // крупные звёзды мерцают; за грядой и в тёмном рукаве их не видно
        float2 far = q + uDrift;
        float open = step(down, -BankSize.y * 0.75);
        float3 stars = Stars(far + 971.0, 27.0, 0.30, 5.3, 0.16) * 0.80 + Stars(far + 1019.0, 67.0, 0.42, 9.1, 0.60);
        sky += stars * open * (0.85 + 0.8 * waveLvl);
    }
    else
    {
        // вода: зеркало сжато к горизонту, ближе к берегу рябь крупнее, строки едут вбок сами по себе
        float close = saturate(down / 150.0) + down / ShoreFar * 0.6;
        float line0 = floor(down / (1.0 + floor(close * 1.4)));
        float slide = q.x + floor(uShift.x * lerp(0.020, 0.090, saturate(down / 110.0)));
        float swell = N(float2(slide / 420.0 + uTime * 0.006, line0 * 0.043 - uTime * 0.022)) - 0.5;
        float ripple = N(float2(slide / 150.0 - uTime * 0.013, line0 * 0.171 + uTime * 0.031)) - 0.5;
        float2 from = float2(q.x + floor((swell * 26.0 + ripple * 15.0) * min(close, 1.6) + 0.5), sea - 1.0 - floor(down * 1.75 / (1.0 + down * 0.0045) + swell * 5.0 * close));
        from.y = clamp(from.y, 6.0 - SkyMiddle.y - uDrift.y, sea - 1.0);
        sky = Above(from, sea) * float3(0.54, 0.60, 0.74) + float3(0.008, 0.024, 0.070);
        // блики: короткие чёрточки, у каждой строки свои; загораются и гаснут по очереди. Света в них столько, сколько в отражении
        float cell = 34.0 + floor(Hash(float2(line0, 3.0)) * 30.0);
        float at = slide + floor(Hash(float2(line0, 7.0)) * 500.0) + 4000.0;
        float id = floor(at / cell), h = Hash(float2(id, line0));
        float beat = 0.5 + 0.5 * sin(uTime * (0.5 + h * 1.1) + h * 60.0);
        float reach = (3.0 + 15.0 * Hash(float2(id + 9.0, line0))) * (0.55 + 0.45 * min(close, 1.0)) * beat;
        float mark = abs(at - (id + 0.5) * cell - (Hash(float2(id, line0 + 5.0)) - 0.5) * cell * 0.4);
        float dash = step(mark, reach) * step(h, 0.34) * step(0.30, beat);
        sky = lerp(sky, sky * 1.42 + float3(0.020, 0.040, 0.075), dash);
        sky *= 1.0 - floor(saturate(down / 170.0) * 5.0 + 0.5) / 5.0 * 0.42;
        // сам горизонт — тонкая светлая нить, местами рвётся
        float thread = step(down, 0.5) * step(0.40, N(float2(slide / 210.0, 0.77)));
        sky = lerp(sky, float3(0.40, 0.56, 0.80), thread * 0.62);
    }
    // чем ближе он к концу и где бежит волна, тем ярче рукав; тёмное остаётся тёмным
    float lum = dot(sky, float3(0.30, 0.50, 0.20));
    sky *= 1.0 + saturate(lum * 2.4 - 0.25) * (0.16 * uDeep + 0.55 * waveLvl);
    sky += Iris(uTime * 0.05 + q.x / 700.0) * waveLvl * (0.05 + 0.32 * lum);
    float cover = uSky * step(ap.y, uFloor);

    // --- туман ---
    float2 f = near / float2(300.0, 96.0);
    float roll = N(f + float2(uTime * 0.010, 0.0)) * 0.60 + N(f * 2.3 + float2(-uTime * 0.017, 0.33)) * 0.40;
    float low = exp(-max(up, 0.0) * lerp(9.0, 17.0, uSky));
    float bank = saturate(low * 1.25 + (roll - 0.55) * 1.5 * saturate(low * 2.4)) * step(-0.12, up);
    float2 toLamp = (ap - uLamp.xy) / uLamp.w;
    float lamp = saturate(1.0 - length(toLamp * float2(1.0, 1.35))) * uLamp.z;
    lamp *= lamp;
    float grain = Bayer4(px) * 0.85 * (1.0 - uSky) + 0.42 * uSky;              // над водой ступени чистые, без сетки
    float mistLvl = floor(saturate(bank * (0.62 + 0.5 * roll)) * 7.0 + grain) / 7.0;
    float glowLvl = floor(saturate(lamp * (0.35 + bank * 1.3 * roll) + wave * bank * 0.55) * 7.0 + grain) / 7.0;
    float3 mist = lerp(float3(0.075, 0.095, 0.270), float3(0.190, 0.290, 0.560), mistLvl);
    float mistA = mistLvl * lerp(0.66, 0.50, uSky);

    float3 col = sky * cover;
    float a = cover;
    col = lerp(col, mist, mistA);
    a = a + (1.0 - a) * mistA;
    col += Iris(uTime * 0.035 + near.x / 900.0) * glowLvl * lerp(0.42, 0.26, uSky);
    return float4(saturate(col), a) * uFade * vertexColor.a;
}

// ---------- КОМЕТА ----------

static const float3 Soot = float3(0.055, 0.030, 0.200);
static const float3 Plum = float3(0.300, 0.130, 0.720);
static const float3 Rose = float3(0.860, 0.360, 0.900);
static const float3 Azure = float3(0.260, 0.660, 1.000);
static const float3 Pale = float3(0.720, 0.940, 1.000);

float4 CometPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 ap = px * 2.0 + 1.0;
    float2 world = px + floor(uShift / 2.0);
    float2 rel = ap - uComet.xy;
    float along = dot(rel, uComet.zw);
    float across = dot(rel, float2(-uComet.w, uComet.z));
    float seed = uSeed;
    float4 o = float4(0.0, 0.0, 0.0, 0.0);
    if (along < 0.0 || along > uTrail.x)
        return o;

    float behind = uTrail.y - along;                 // сколько голова уже пролетела мимо этой точки, px
    float age = uTrail.w;
    float wide = uTrail.z;
    if (behind < -wide * 1.5)
        return o;

    // тело: струи бегут назад от головы, край рвётся; с возрастом пряди расходятся и редеют
    float drift = uTime * 1.6;
    float2 s = float2(along / 420.0 - drift * 0.5, across / 150.0 + seed);
    float flow = N(s) * 0.55 + N(s * float2(2.6, 2.2) + float2(-drift * 0.4, 0.31)) * 0.45;
    float curl = (N(float2(along / 260.0 + seed, age * 0.35 + uTime * 0.05)) - 0.5) * 2.0;
    float lane2 = across + curl * wide * (0.18 + 1.5 * age);
    float swell = 1.0 + 0.75 * age;
    float r = abs(lane2) / (wide * swell);
    float neck = saturate((behind + wide * 1.1) / (wide * 2.0));      // за головой сразу раскрывается во всю ширину
    neck = sqrt(neck);
    float heat = neck * (1.12 - r) + (flow - 0.5) * (0.85 + 0.9 * age) * neck - (1.0 - neck) * 0.30 - age * (0.70 + 0.55 * age);
    float torn = N(float2(along / 60.0 - drift, across / 46.0 + seed * 3.0));
    heat -= (torn - 0.35) * age * 0.9;
    if (heat > 0.0 && r < 1.9)          // дальше от оси тела нет, что бы ни говорил шум
    {
        float k = heat + Bayer4(px) * 0.05;
        float3 col = k < 0.09 ? Soot : k < 0.22 ? Plum : k < 0.36 ? lerp(Plum, Rose, 0.72) : k < 0.60 ? Azure : k < 0.92 ? Pale : float3(1.0, 1.0, 1.0);
        // прожилки света вдоль тела
        float vein = N(float2(along / 300.0 - drift * 0.9, lane2 / 26.0 + seed));
        col = lerp(col, Pale, step(0.63, vein) * step(0.12, k) * (1.0 - age) * 0.8);
        float solid = k < 0.09 ? 0.55 : 0.94;
        o = float4(col * (k < 0.09 ? 0.8 : 1.0), solid);
    }
    else
    {
        // вокруг — отсвет, пока тело горячее
        float halo = saturate(1.0 - (r - 0.9) / 1.5) * neck * saturate(1.0 - age * 2.6);
        halo = floor(halo * halo * 5.0 + Bayer4(px) * 0.9) / 5.0;
        o = float4(lerp(Plum, Azure, 0.35) * halo * 0.42, 0.0);
    }

    // звёздная пыль, которую он оставил: горит дольше самого следа и медленно расходится
    float2 cell = floor(world / 9.0);
    float h = Hash(cell + floor(seed * 37.0));
    float2 at = cell * 9.0 + 1.0 + floor(float2(Hash(cell + 3.3), Hash(cell + 8.1)) * 7.0);
    float2 d = abs(world - at);
    float band = saturate(1.35 - abs(across) / (wide * (1.1 + 1.7 * age)));
    float lit = step(h, 0.55 * band) * step(0.0, behind) * step(h * 1.6 + 0.10, 1.15 - age) * saturate(age * 6.0);
    float blink = 0.5 + 0.5 * sin(uTime * 9.0 + h * 90.0);
    float star = step(d.x + d.y, 0.5) + step(min(d.x, d.y), 0.5) * step(max(d.x, d.y), 1.5) * step(h, 0.12 * band) * blink;
    float3 dust = lerp(Pale, Rose, step(0.5, frac(h * 17.0)));
    o = lerp(o, float4(dust, 1.0), saturate(star) * lit * (o.a > 0.5 ? step(0.55, age) : 1.0));
    return saturate(o) * vertexColor.a;
}

// ---------- СОЗВЕЗДИЕ ----------

// Струна между двумя звёздами: uComet — начало и направление, uTrail.x — длина, uTrail.z — полуширина
float4 CordPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 ap = px * 2.0 + 1.0;
    float2 rel = ap - uComet.xy;
    float along = dot(rel, uComet.zw);
    float t = along / uTrail.x;
    if (t < 0.0 || t > 1.0)
        return float4(0.0, 0.0, 0.0, 0.0);
    float across = dot(rel, float2(-uComet.w, uComet.z)) - sin(t * PI) * uCord.x;
    float heat = uCord.y, flash = uCord.z, age = uCord.w;

    // к звёздам сходится в нить; толщина дышит, по струне бегут огоньки навстречу друг другу
    float pinned = saturate(min(t, 1.0 - t) * uTrail.x / 54.0);
    pinned = 0.30 + 0.70 * sqrt(pinned);
    float flow = N(float2(along / 210.0 - uTime * 0.55 + uSeed, across / 90.0 + uSeed * 3.0));
    float beadA = frac(along / 168.0 - uTime * 1.15 + uSeed), beadB = frac(along / 236.0 + uTime * 0.80 + uSeed * 2.7);
    float bead = max(saturate(1.0 - abs(beadA - 0.5) * 11.0), saturate(1.0 - abs(beadB - 0.5) * 15.0) * 0.7);
    float wide = uTrail.z * pinned * (0.62 + 0.62 * flow + 0.42 * bead + 0.25 * heat);
    float r = abs(across) / max(wide, 0.5);
    float torn = N(float2(along / 70.0 + uSeed, across / 40.0 - uTime * 0.2));
    float gone = step(torn, age * 1.15 - 0.10) * step(0.01, age);

    float k = 1.0 - r + 0.20 * heat + 0.55 * flash;
    if (r < 1.0 && gone < 0.5)
    {
        float3 sheath = lerp(Plum, Iris(along / 760.0 + uSeed + uTime * 0.06), 0.62);
        float3 col = k < 0.20 ? Soot : k < 0.44 ? sheath : k < 0.70 ? Azure : k < 0.90 - 0.22 * bead ? Pale : float3(1.0, 1.0, 1.0);
        return float4(col, k < 0.20 ? 0.75 : 1.0) * vertexColor.a;
    }
    // отсвет вокруг: ступенями, сильнее у огоньков
    float around = abs(across) / (uTrail.z * pinned * (1.0 + 0.25 * heat));
    float glow = max(saturate(1.0 - abs(beadA - 0.5) * 4.0), saturate(1.0 - abs(beadB - 0.5) * 5.0) * 0.7);
    float halo = saturate(1.0 - (around - 0.8) / 2.6) * (0.38 + 0.42 * heat + 0.30 * glow * glow + 0.4 * flash) * (1.0 - age);
    halo = floor(halo * halo * 6.0 + Bayer4(px) * 0.9) / 6.0;
    return float4(lerp(Plum, Azure, 0.45) * halo * 0.6, 0.0) * vertexColor.a;
}

// Внутри фигуры раскрывается глубокое небо: от сторон к середине, пока она заряжается; в удар вспыхивает вся
float4 FigurePS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 ap = px * 2.0 + 1.0;
    float2 q[6] = { uCorners[0].xy, uCorners[0].zw, uCorners[1].xy, uCorners[1].zw, uCorners[2].xy, uCorners[2].zw };
    float inside = 0.0, near = 9999.0;
    float2 b = q[5];
    [unroll] for (int i = 0; i < 6; i++)
    {
        float2 a = q[i], ab = b - a, pa = ap - a;
        float cuts = abs(step(a.y, ap.y) - step(b.y, ap.y));
        float x = a.x + (ap.y - a.y) / (abs(ab.y) < 0.01 ? 0.01 : ab.y) * ab.x;
        inside += cuts * step(ap.x, x);
        near = min(near, length(pa - ab * saturate(dot(pa, ab) / dot(ab, ab))));
        b = a;
    }
    if (frac(inside * 0.5) < 0.25)
        return float4(0.0, 0.0, 0.0, 0.0);

    float charge = uCord.x, hit = uCord.y;
    float2 world = px + floor(uShift / 2.0);
    float2 m = world / 190.0 + uSeed;
    float2 warp = float2(N(m * 0.6 + uTime * 0.012), N(m * 0.6 + 0.47 - uTime * 0.010)) - 0.5;
    float cloud = N(m * 0.8 + warp * 0.8) * 0.6 + N(m * 2.2 + warp) * 0.4;
    // край раскрытия рвётся
    float front = charge * 1.45 - near / 190.0 + (cloud - 0.5) * 0.7 * (1.0 - charge * 0.6);
    float open = max(step(Bayer4(px) * 0.30, front), step(0.01, hit));
    float seam = open * step(front, 0.36) * step(hit, 0.01);           // светлая кромка на самом краю

    float lvl = floor(saturate((cloud - 0.30) * 1.9) * (0.75 + 0.5 * charge) * 6.0 + Bayer4(px) * 0.85) / 6.0;
    float3 col = float3(0.040, 0.026, 0.150) + Iris(cloud * 0.9 + uSeed + uTime * 0.03) * lvl * 0.50;
    col += Stars(world, 13.0, 0.20 + 0.35 * charge, 2.9, 0.12) * (0.5 + 0.6 * charge) + Stars(world + 37.0, 29.0, 0.35, 6.1, 0.6);
    col = lerp(col, Iris(near / 260.0 - uTime * 0.5), seam * 0.55);
    float a = open * lerp(0.62, 0.78, charge);
    if (hit > 0.0)
    {
        // удар: свет хлещет от сторон внутрь, рвётся по облакам и гаснет, снова открывая небо; середина остаётся цветной
        float blaze = hit * 1.30 + (cloud - 0.5) * 1.5 - near / 250.0 * (1.25 - 0.55 * hit);
        float glare = floor(saturate(blaze) * 6.0 + Bayer4(px) * 0.8) / 6.0;
        float3 fire = lerp(Iris(near / 340.0 + uSeed + cloud * 0.35 - hit * 0.5), Azure, 0.30);
        fire = lerp(fire, Pale, saturate(glare * 2.2 - 1.25) * 0.85);
        col = lerp(col + Iris(cloud + uSeed) * 0.16 * hit, fire, saturate(glare * 1.25));
        a = lerp(0.80 * smoothstep(0.0, 0.35, hit), 0.90, glare * smoothstep(0.0, 0.2, hit));
    }
    return float4(saturate(col) * a, a) * vertexColor.a;
}

technique WandererNight
{
    pass NightPass { PixelShader = compile ps_3_0 NightPS(); }
    pass CometPass { PixelShader = compile ps_3_0 CometPS(); }
    pass CordPass { PixelShader = compile ps_3_0 CordPS(); }
    pass FigurePass { PixelShader = compile ps_3_0 FigurePS(); }
}
