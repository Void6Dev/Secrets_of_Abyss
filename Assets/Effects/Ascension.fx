// fxc: /Op
// Вознесение Пустотного скитальца (AscensionSky.cs, VoidWanderer.Ladder*.cs). Всё на сетке арт-пикселя (2 px).
//   SkyPass    — небо, сквозь которое поднимается бой: облака летят вниз, за ними сияние, звёзды, река света от врат
//                и туманность, внизу остаётся край мира с атмосферой; от врат — зарево и лучи.
//   GatePass   — сами врата: ночь здесь — ткань, она распорота и отвёрнута, внутри виден его дом (AscentHome.png).
//                Закрываются снизу вверх золотой ниткой (uSew).
//   DiscPass   — звёздный круг под ногами: тёмное стекло, астролябия, подшитый борт, под ним бьёт свет.
//   PillarPass — столб света над долей круга (Перезвон). RayPass — веер лучей от врат. CrestPass — вал света,
//                бегущий по кругу от удара. Всё тёплое на вознесении — бьёт.
// Рисовать в Immediate + AlphaBlend (premultiplied). Без пре-шейдеров: FNA считает их неверно.

sampler uImage0 : register(s0);
sampler uNoise : register(s1);    // шум (линейно, повтор)
sampler uHome : register(s2);     // GatePass: вид за вратами (точечно)

float2 uSize;      // размер квада, px
float2 uShift;     // сдвиг узора: камера вбок, px
float uTime;
float uFlow;       // сколько неба пролетело вниз, px
float uRise;       // 0 — земля, 1 — у врат
float uRush;       // 0..1 — последний рывок: звёзды вытягиваются
float uFade;
float4 uGate;      // xy — врата в кваде, px; z — раскрыты 0..1; w — вспышка
float4 uDisc;      // x — большая полуось, y — малая (px), z — раскрыт 0..1, w — поворот
float4 uKeysA;     // восемь долей круга: 0 — спит, до 1 — разгорается, больше 1 — горит
float4 uKeysB;
float4 uRippleA;   // DiscPass: x — середина кольца от середины круга (px), y — радиус (px), z — сила
float4 uRippleB;
float uSew;        // GatePass: зашито снизу вверх, 0..1
float4 uPillar;    // PillarPass: x — жар 0..2, y — ширина доли (px), z — зерно
float4 uRays;      // RayPass: x — угол первого луча, y — шаг (рад), z — нити 0..1, w — лучи 0..1
float4 uCrest;     // CrestPass: x — куда бежит, y — сила 0..1, z — зерно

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

// Звёзды слоя: q — арт-пиксели; на рывке каждая тянется вверх хвостом
float3 Stars(float2 q, float cell, float chance, float seed, float tail)
{
    float2 grid = float2(cell, cell * (1.0 + uRush * 3.0));
    float2 c = floor(q / grid);
    float h = Hash(c + seed);
    float2 pos = c * grid + 1.0 + floor(float2(Hash(c + seed + 3.1), Hash(c + seed + 7.7)) * (grid - 2.0));
    float2 d = q - pos;
    float tw = 0.55 + 0.45 * sin(uTime * (1.0 + h * 3.0) + h * 40.0);
    float on = step(h, chance);
    float core = step(abs(d.x), 0.5) * step(abs(d.y), 0.5);
    float arm = step(abs(d.x) + abs(d.y), 1.5) * step(h, chance * 0.15) * (1.0 - core) * 0.6;
    float streak = step(abs(d.x), 0.5) * step(d.y, 0.0) * saturate(1.0 + d.y / max(tail, 0.01)) * step(0.5, tail) * 0.8;
    return (Iris(h * 7.0) * 0.4 + 0.65) * max(core * tw, max(arm * tw, streak)) * on;
}

// Облака: две гряды комьев, освещены сверху вратами
float4 Clouds(float2 q, float cover, float scale, float seed)
{
    float2 p = q / scale + seed;
    float n = N(p * float2(0.5, 0.9)) * 0.65 + N(p * float2(1.3, 2.1) + 0.37) * 0.35;
    float up = N((p + float2(0.0, -0.05)) * float2(0.5, 0.9)) * 0.65 + N((p + float2(0.0, -0.05)) * float2(1.3, 2.1) + 0.37) * 0.35;
    float body = n - (1.0 - cover);
    float lit = saturate((n - up) * 9.0 + 0.35);
    float tone = floor(lit * 3.0 + Bayer4(q) * 0.5) / 3.0;
    float3 col = lerp(float3(0.10, 0.09, 0.25), float3(0.42, 0.40, 0.72), tone);
    return float4(col, step(0.0, body) * (0.55 + 0.4 * step(0.05, body)));
}

float4 SkyPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);             // арт-пиксели от угла экрана
    float2 ap = px * 2.0;
    float down = ap.y / uSize.y;
    float2 q = px + floor(uShift / 2.0);
    float rise = saturate(uRise);
    float space = smoothstep(0.15, 0.75, rise);

    float3 top = lerp(float3(0.035, 0.040, 0.125), float3(0.022, 0.012, 0.060), space);
    float3 low = lerp(float3(0.115, 0.125, 0.330), float3(0.075, 0.032, 0.160), space);
    float3 col = lerp(top, low, floor(saturate(down * down) * 12.0 + Bayer4(px)) / 12.0);

    // туманность
    float2 p = (q + float2(0.0, -uFlow * 0.06)) / 330.0;
    float2 bend = float2(N(p * 0.8 + uTime * 0.004), N(p * 0.8 + 0.43 - uTime * 0.003)) - 0.5;
    float n = N(p + bend * 0.45);
    float fil = N(p * 2.6 + bend + 0.19);
    float dens = saturate((n - 0.36) * 2.3) * (0.45 + 0.75 * fil) * space;
    float lvl = floor(dens * 5.0 + Bayer4(px) * 0.7) / 5.0;
    col += Iris(n * 1.5 + down * 0.35 + uTime * 0.012) * lvl * 0.50;

    // сияние: занавеси света между облаками и туманностью
    float veil = smoothstep(0.16, 0.36, rise) * (1.0 - smoothstep(0.52, 0.80, rise));
    if (veil > 0.01)
    {
        float hang = N(float2(q.x / 620.0 + uTime * 0.004, 0.31)) * 0.7 + N(float2(q.x / 210.0 - uTime * 0.006, 0.77)) * 0.3;
        float hem = 0.28 + hang * 0.62 + uFlow * 0.00006;                    // нижний край занавеси
        float lift2 = (hem - down) / 0.42;
        float pleat = N(float2(q.x / 46.0 + hang * 3.0, uTime * 0.02)) * 0.6 + N(float2(q.x / 15.0 + hang * 6.0, 0.5)) * 0.4;
        float lit2 = saturate(1.0 - abs(lift2 - 0.12) * (lift2 > 0.12 ? 1.1 : 9.0)) * saturate(pleat * 1.9 - 0.45) * veil;
        lit2 = floor(lit2 * 7.0 + Bayer4(px) * 0.8) / 7.0;
        col += lerp(float3(0.16, 0.95, 0.72), float3(0.50, 0.28, 1.0), saturate(lift2 * 1.2 + 0.05)) * lit2 * 0.50;
    }

    // река света: от врат вниз, к нам шире
    float2 g = ap - uGate.xy;
    float fromGate = max(g.y, 0.0) / uSize.y;
    float wide = 34.0 + fromGate * 430.0;
    float sway = (N(float2(0.31, (q.y - uFlow * 0.25) / 520.0)) - 0.5) * 260.0 * saturate(fromGate * 2.0);
    float across = (g.x + sway) / wide;
    float river = exp(-across * across * 1.6) * step(0.0, g.y);
    float grain = N(float2(g.x / (wide * 2.4), (q.y - uFlow * 0.5) / 210.0)) * 0.65 + N(float2(q.x / 60.0, (q.y - uFlow * 0.8) / 95.0)) * 0.35;
    float bed = floor(saturate(river * (grain * 1.7 - 0.28)) * 5.0 + Bayer4(px) * 0.8) / 5.0;
    col += lerp(float3(0.34, 0.50, 1.0), float3(1.0, 0.86, 0.66), saturate(1.0 - fromGate * 1.8)) * bed * (0.16 + 0.30 * rise) * (1.0 - 0.8 * uSew);

    // звёзды: чем ближе слой, тем быстрее летит вниз
    float starry = 0.45 + 0.55 * space;
    col += Stars(q - float2(0.0, floor(uFlow * 0.05)), 17.0, 0.55, 1.3, uRush * 5.0) * starry * 0.8;
    col += Stars(q - float2(0.0, floor(uFlow * 0.14)), 29.0, 0.50, 5.7, uRush * 16.0) * starry;
    col += Stars(q - float2(0.0, floor(uFlow * 0.42)), 53.0, 0.45, 9.1, 3.0 + uRush * 46.0) * starry;

    // край мира: с высотой круглее и ниже
    float lift = smoothstep(0.30, 0.85, rise);
    float radius = lerp(5200.0, 1500.0, lift);
    float2 hub = float2(uSize.x * 0.5 - uShift.x * 0.04, uSize.y + radius - lerp(-120.0, 150.0, lift));
    float limb = radius - length(ap - hub);          // внутрь мира — больше нуля
    float shine = saturate(1.0 + limb / 120.0) * step(limb, 0.0);
    col += float3(0.16, 0.48, 1.0) * floor(shine * shine * 6.0 + Bayer4(px)) / 6.0 * 0.75 * lift;
    if (limb > 0.0 && lift > 0.01)
    {
        float land = N(float2(ap.x / 900.0 + uTime * 0.003, limb / 260.0));
        float3 world = lerp(float3(0.015, 0.035, 0.12), float3(0.09, 0.17, 0.36), floor(saturate(land * 2.2 - 0.55) * 4.0 + Bayer4(px) * 0.8) / 4.0);
        world += float3(0.40, 0.80, 1.0) * floor(saturate(1.0 - limb / 26.0) * 4.0 + Bayer4(px) * 0.6) / 4.0 * 0.8;
        col = lerp(col, world, lift);
    }

    // облака
    float cover = 0.50 * (1.0 - smoothstep(0.10, 0.50, rise));
    if (cover > 0.02)
    {
        float4 far = Clouds(q - float2(uTime * 3.0, uFlow * 0.55), cover * 0.92, 420.0, 0.2);
        col = lerp(col, far.rgb * 0.62, far.a * 0.75);
        float4 near = Clouds(q - float2(uTime * -5.0, uFlow * 1.1), cover * 0.80, 640.0, 0.61);
        col = lerp(col, near.rgb * 0.95, near.a * 0.8);
    }

    // --- врата ---
    float open = saturate(uGate.z);
    float dist = length(g * float2(1.0, lerp(1.0, 0.55, open)));
    float angle = atan2(g.y, g.x);
    float fan = N(float2(angle * 0.9, uTime * 0.015)) * 0.6 + N(float2(angle * 2.3 + 0.4, 0.5 - uTime * 0.02)) * 0.4;
    float reach = 120.0 + 620.0 * open;
    float beams = saturate(fan * 2.6 - 0.95) * saturate(1.0 - dist / reach);
    float halo = saturate(1.0 - dist / (60.0 + 300.0 * open));
    float glow = halo * halo * (0.55 + 0.5 * uGate.w) + beams * (0.16 + 0.34 * open + 0.3 * uGate.w);
    glow = floor(glow * 9.0 + Bayer4(px) * 0.9) / 9.0;
    col += lerp(float3(1.0, 0.52, 0.30), float3(1.0, 0.90, 0.66), saturate(glow * 1.5)) * glow;
    // пока далеко — звезда с лучами
    float ray = max(step(abs(g.x), 1.0) * saturate(1.0 - abs(g.y) / 74.0), step(abs(g.y), 1.0) * saturate(1.0 - abs(g.x) / 46.0));
    col += float3(1.0, 0.92, 0.74) * ray * (1.0 - open) * (0.8 + 0.2 * sin(uTime * 4.0));
    // вспышка — вокруг врат, а не пеленой на весь экран: по тёмной ночи тёплая пелена буреет
    float bloom = saturate(1.0 - dist / 560.0);
    col += uGate.w * uGate.w * floor(bloom * bloom * 9.0 + Bayer4(px) * 0.9) / 9.0 * float3(0.85, 0.62, 0.42);

    return float4(saturate(col), 1.0) * uFade * vertexColor.a;
}

// Квад вокруг врат; uGate.xy — их середина в нём
float4 GatePS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 g = px * 2.0 + 1.0 - uGate.xy;
    float open = saturate(uGate.z);
    float2 half2 = float2(3.0 + 98.0 * open * open, 10.0 + 285.0 * open);
    float along = g.y / half2.y;
    float sewn = lerp(half2.y + 90.0, -half2.y - 10.0, uSew) - g.y;       // сколько до нитки: ниже неё уже зашито
    float left = step(g.x, 0.0);
    float sway = N(float2(0.7, g.y / 230.0 + uTime * 0.03)) - 0.5;
    float tear = N(float2(0.21 + left * 0.5, g.y / 74.0)) - 0.5;
    float nick = Hash(float2(floor(g.y / 6.0), 3.0 + left * 5.0)) - 0.5;
    float shape = pow(saturate(1.0 - along * along), 1.15);
    float pinch = smoothstep(0.0, 110.0, sewn);
    float wide = (half2.x * shape + (sway * 46.0 + tear * 40.0 + nick * 7.0) * open * saturate(1.0 - abs(along))) * pinch;
    float edge = wide - abs(g.x);
    float4 o = float4(0.0, 0.0, 0.0, 0.0);
    if (abs(along) >= 1.0)
        return o;

    float ply = (7.0 + 17.0 * saturate(N(float2(0.43 + left * 0.3, g.y / 96.0)) * 1.8 - 0.35)) * saturate(open * 1.6) * pinch * saturate((1.0 - abs(along)) * 5.0);
    if (edge > 0.0 && wide > 1.5)
    {
        float2 at = (px - floor(uGate.xy / 2.0) + floor(uShift) + float2(66.0, 152.0) + 0.5) / float2(132.0, 304.0);
        float3 home = tex2Dlod(uHome, float4(at, 0.0, 0.0)).rgb;
        float haze = floor(saturate(0.10 + 0.10 * sin(uTime * 0.7) + 0.9 * (1.0 - smoothstep(0.22, 0.72, open)) + uGate.w * 0.55) * 6.0 + Bayer4(px) * 0.8) / 6.0;
        float3 col = lerp(home, float3(1.0, 0.95, 0.80), saturate(haze));
        float rim = floor(saturate(1.0 - edge / (5.0 + 16.0 * open)) * 4.0 + Bayer4(px) * 0.7) / 4.0;
        col += float3(1.0, 0.80, 0.50) * rim * 0.55;
        col = edge < 3.0 ? float3(1.0, 0.97, 0.84) : col;
        o = float4(saturate(col), 1.0);
    }
    else if (edge > -ply && ply > 1.0)
    {
        // отвёрнутая ткань ночи: у прорехи освещена изнутри, по краю подшита
        float k = -edge / ply;
        float fold = N(float2(g.y / 37.0 + left * 0.4, 0.6)) * 0.7 + N(float2(g.y / 15.0, 0.2 + left * 0.3)) * 0.3;
        float tone = floor(saturate(1.05 - k * 0.95 + (fold - 0.5) * 1.5) * 4.0 + Bayer4(px) * 0.5) / 4.0;
        float3 col = lerp(float3(0.10, 0.07, 0.30), float3(0.62, 0.50, 0.95), tone);
        col = lerp(col, float3(1.0, 0.78, 0.60), saturate(1.0 - k * 2.6) * 0.75);
        float thread = step(abs(-edge - ply + 5.0), 1.0) * step(frac(g.y / 14.0), 0.60);
        col = lerp(col, float3(1.0, 0.86, 0.46), thread);
        col = -edge > ply - 2.0 ? float3(0.03, 0.02, 0.12) : col;
        o = float4(col, 1.0);
    }
    if (sewn < 24.0 && uSew > 0.001)
    {
        // шов: тёмная складка и золотые стежки накрест, свежие горят
        float fresh = saturate(1.0 + (sewn - 24.0) / 150.0);
        float wave = floor(sin(g.y * 0.045) * 2.0) * 2.0;
        float x = g.x - wave;
        float y = frac(g.y / 22.0) * 22.0;
        float cross2 = step(abs(abs(x) - abs(y - 11.0) * 0.9), 1.4) * step(abs(x), 10.0);
        float3 gold = lerp(float3(0.80, 0.56, 0.22), float3(1.0, 0.97, 0.82), fresh);
        if (abs(x) < 2.5 || cross2 > 0.5)
            o = float4(cross2 > 0.5 ? gold : float3(0.03, 0.02, 0.12), 1.0);
        else if (abs(x) < 5.0)
            o = float4(0.30, 0.26, 0.62, 1.0) * 0.8;
    }
    return o * uFade * vertexColor.a;
}

// Столб: середина квада — середина доли, подножие — на 40 px выше нижнего края
float4 PillarPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 ap = px * 2.0 + 1.0;
    float x = ap.x - uSize.x * 0.5;
    float foot = uSize.y - 40.0;
    float c = abs(x) / (uPillar.y * 0.5);                    // 1 — край доли
    float dip = uPillar.y * 0.13 * sqrt(saturate(1.0 - c * c));     // столб круглый: подножие — передняя дуга, лежит на круге
    float up = (foot + dip - ap.y) / foot;                   // 0 — подножие, 1 — верх
    float warn = saturate(uPillar.x);
    float burn = saturate(uPillar.x - 1.0);
    float3 ember = float3(0.94, 0.50, 0.26), amber = float3(1.0, 0.80, 0.48), pale = float3(1.0, 0.97, 0.86);
    float3 col = float3(0.0, 0.0, 0.0);
    float solid = 0.0;
    if (burn <= 0.0)
    {
        // копится: снизу поднимается зарево, в нём всплывают искры — по ним видна вся высота
        float top = 0.10 + 0.95 * warn;
        float shaft = saturate(1.0 - up / top) * smoothstep(1.02, 0.66, c) * step(0.0, up);
        float glow = floor(shaft * shaft * warn * 6.0 + Bayer4(px) * 0.9) / 6.0;
        col = lerp(ember, amber, saturate(1.0 - up * 3.0)) * glow * 0.46;
        float lane = floor(px.x / 4.0);
        float h = Hash(float2(lane, uPillar.z));
        float way = frac(h * 7.0 + uTime * (0.35 + 0.5 * h + 0.9 * warn));
        float at = up - way * 1.05;
        float tail = (0.02 + 0.05 * warn) * (0.6 + h);
        float mote = step(h, 0.25 + 0.55 * warn) * step(abs(frac(px.x / 4.0) * 4.0 - floor(h * 23.0) % 4.0), 0.5) * step(at, 0.0) * saturate(1.0 + at / tail) * step(c, 0.96) * (1.0 - way);
        col += lerp(amber, pale, mote) * mote * (0.35 + 0.65 * warn);
        float post = step(abs(c - 0.97), 2.2 / uPillar.y) * saturate(1.0 - up * (7.0 - 4.0 * warn)) * step(0.0, up);
        col += amber * floor(post * warn * 5.0 + Bayer4(px)) / 5.0;
    }
    else
    {
        float swell = burn * burn * (3.0 - 2.0 * burn);
        float run = N(float2(x / 120.0 + uPillar.z, ap.y / 300.0 + uTime * 5.0)) * 0.6 + N(float2(x / 46.0 - uPillar.z, ap.y / 130.0 + uTime * 8.0)) * 0.4;
        float body = swell * (1.0 + (run - 0.5) * 0.5) - c;
        float tip = up + (N(float2(x / 90.0 + uPillar.z, uTime * 1.6)) - 0.25) * 0.30;      // у каждого языка своя высота
        float crown = saturate((1.0 - tip) * 3.2 - (1.0 - run) * 0.9) * saturate((1.0 - up) * 7.0);                  // верх рвётся языками
        float v = saturate(body * 2.2) * crown * step(0.0, up);
        v = floor(v * 6.0 + Bayer4(px) * 0.7) / 6.0;
        col = v > 0.0 ? lerp(ember, amber, saturate(v * 2.0)) * (0.45 + 0.55 * saturate(v * 2.4)) : col;
        col = v > 0.60 ? lerp(amber, pale, saturate((v - 0.60) * 2.6)) : col;
        float vein = step(0.66, run) * step(0.15, v);
        col = lerp(col, pale, vein * 0.8);
        solid = saturate(v * 1.6) * 0.75;
        // подножие: отсвет лужей лежит на круге, по её краю — языки
        float lap = (N(float2(x / 70.0 + uPillar.z, uTime * 0.9)) - 0.5) * 0.5;
        float splash = saturate(1.0 + lap - length(float2(x / (uPillar.y * 0.5 + 34.0), (ap.y - foot) / (uPillar.y * 0.13 + 16.0)))) * 1.5;
        splash = floor(saturate(splash) * 4.0 * burn + Bayer4(px) * 0.9) / 4.0;
        col = max(col, lerp(ember, amber, splash) * splash * 0.95);
    }
    return float4(saturate(col), solid) * uFade * vertexColor.a;
}

// Веер на весь экран; uGate.xy — врата в кваде
float4 RayPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 g = px * 2.0 + 1.0 - uGate.xy;
    float d = length(g);
    float f = (atan2(g.y, g.x) - uRays.x) / uRays.y;
    float i = clamp(floor(f + 0.5), 0.0, 7.0);
    float off = (f - i) * uRays.y;
    float perp = abs(d * sin(off));
    float along = d * cos(off);
    if (g.y < 0.0 || along < 0.0 || abs(off) > 0.5)
        return float4(0.0, 0.0, 0.0, 0.0);
    float3 ember = float3(0.94, 0.50, 0.26), amber = float3(1.0, 0.80, 0.48), pale = float3(1.0, 0.97, 0.86);
    float out2 = saturate((1250.0 - along) / 300.0);
    float3 col = float3(0.0, 0.0, 0.0);
    float solid = 0.0;
    if (uRays.w <= 0.0)
    {
        // нити: бегут от врат и густеют
        float bead = step(frac((along - uTime * 190.0) / 26.0 + i * 0.37), 0.22 + 0.58 * uRays.z);
        float thread = step(perp, 1.3) * bead;
        float veil2 = floor(saturate(1.0 - perp / 15.0) * uRays.z * uRays.z * 3.0 + Bayer4(px) * 0.8) / 3.0;
        col = amber * thread * (0.30 + 0.70 * uRays.z) + ember * veil2 * 0.22;
    }
    else
    {
        float grow = 0.12 + 0.88 * saturate(along / 230.0);
        float stream = N(float2(along / 260.0 - uTime * 3.2, i * 0.13)) * 0.6 + N(float2(along / 90.0 - uTime * 5.0, i * 0.29 + perp / 90.0)) * 0.4;
        float wide2 = 19.0 * grow * uRays.w * (0.86 + 0.34 * stream);
        float v = saturate(1.0 - perp / max(wide2, 0.01));
        v = floor(v * 5.0 + Bayer4(px) * 0.7) / 5.0;
        col = lerp(ember, amber, saturate(v * 1.7)) * saturate(v * 2.2);
        col = v > 0.62 ? pale : col;
        // по лучу бегут полосы света
        float lane2 = N(float2(along / 420.0 - uTime * 2.6, floor(off * d / 5.0) * 0.137 + i * 0.31));
        col = lerp(col, v > 0.45 ? amber : ember, step(lane2, 0.42) * step(0.2, v) * 0.75);
        col = lerp(col, pale, step(0.60, lane2) * step(0.2, v) * 0.8);
        solid = saturate(v * 1.4) * 0.7;
    }
    return float4(saturate(col) * out2, solid * out2) * uFade * vertexColor.a;
}

// Вал: идёт вдоль круга, передний край крутой, гребень загибается вперёд; низ квада — на круге
float4 CrestPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float x = (px.x * 2.0 + 1.0) / uSize.x;
    x = uCrest.x > 0.0 ? x : 1.0 - x;                        // 1 — куда бежит
    float up = 1.0 - (px.y * 2.0 + 1.0) / uSize.y;
    float run = N(float2(x * 0.55 - uTime * 1.3 + uCrest.z, up * 0.5)) * 0.65 + N(float2(x * 1.6 - uTime * 2.4, up * 1.3 + uCrest.z)) * 0.35;
    float lean = x - up * up * 0.16;                          // гребень нависает
    float rise2 = lean < 0.70 ? pow(saturate(lean / 0.70), 2.3) : saturate(1.0 - (lean - 0.70) / 0.085);
    float v = rise2 * uCrest.y * (0.80 + 0.34 * run) - up;
    float3 ember = float3(0.94, 0.50, 0.26), amber = float3(1.0, 0.80, 0.48), pale = float3(1.0, 0.97, 0.86);
    float4 o = float4(0.0, 0.0, 0.0, 0.0);
    if (v > 0.0)
    {
        float deep = floor(saturate(v * 2.0 + (run - 0.5) * 0.8) * 4.0 + Bayer4(px) * 0.7) / 4.0;
        float back = saturate(lean / 0.55);                  // хвост тает
        float3 col = lerp(ember, amber, deep);
        col = v < 0.045 ? pale : col;
        col = lerp(col, pale, step(0.64, run) * 0.75);
        float a = floor(back * 5.0 + Bayer4(px) * 0.9) / 5.0;
        o = float4(col, 0.80) * saturate(a) * (0.6 + 0.4 * deep);
    }
    float spray = step(Hash(float2(px.x, floor(px.y + uTime * 34.0))), 0.035) * step(-0.16, v) * step(v, 0.0) * step(0.30, lean) * uCrest.y;
    o = max(o, float4(pale, 0.5) * spray);
    return o * uFade * vertexColor.a;
}

float Key(float i)
{
    float4 k = i < 4.0 ? uKeysA : uKeysB;
    float j = i < 4.0 ? i : i - 4.0;
    return j < 1.0 ? k.x : j < 2.0 ? k.y : j < 3.0 ? k.z : k.w;
}

// Квад: круг стоит в нём на высоте малой полуоси + 8 px от верха, ниже — борт и свет
float4 DiscPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 ap = px * 2.0 + 1.0;
    float2 rel = ap - float2(uSize.x * 0.5, uDisc.y + 8.0);
    float grow = max(uDisc.z, 0.001);
    float2 axis = uDisc.xy * grow;
    float2 e = rel / axis;
    float r = length(e);
    float rim = sqrt(saturate(1.0 - e.x * e.x)) * axis.y;       // ближний край круга под этой колонкой
    float4 o = float4(0.0, 0.0, 0.0, 0.0);

    // доли: под каждой — круглое пятно, как подножие её столба; warn и burn — сколько света от всех сразу
    float warn = 0.0, burn = 0.0, ring = 0.0, side2 = 0.0;
    float part = uDisc.x / 8.0;                                   // половина доли, px
    for (int j = 0; j < 8; j++)
    {
        float key = Key(float(j));
        float2 k2 = float2(rel.x - (float(j) * 2.0 - 7.0) * part, rel.y) / float2(part, part * 0.26);
        float far = length(k2);
        float pool = saturate(1.45 - far);
        warn = max(warn, saturate(key) * pool);
        burn = max(burn, saturate(key - 1.0) * saturate(1.9 - far * 0.9));
        ring = max(ring, saturate(key) * step(abs(far - 0.94) * lerp(part, part * 0.26, abs(k2.y) / max(far, 0.01)), 1.3));
        side2 = max(side2, saturate(key) * saturate(1.0 - abs(k2.x) * 0.75));
    }
    float3 hot = lerp(float3(1.0, 0.62, 0.28), float3(1.0, 0.96, 0.84), burn);

    if (r < 1.0)
    {
        float ang = atan2(e.y, e.x) / (2.0 * PI) + uDisc.w;
        float n = N(float2(cos(ang * 2.0 * PI), sin(ang * 2.0 * PI)) * r * 0.22 + 0.5);
        float neb = floor(saturate(n * 1.9 - 0.45) * 4.0 + Bayer4(px) * 0.7) / 4.0;
        float3 col = float3(0.05, 0.04, 0.17) + Iris(n + r * 0.5 + uTime * 0.03) * neb * 0.34;
        float thick = 2.2 / uDisc.y;                             // линия толщиной в арт-пиксель даже сверху и снизу
        float soft = lerp(thick * 0.35, thick, abs(e.y) / max(r, 0.01));
        float lines = step(abs(r - 0.30), soft * 0.7) * 0.6 + step(abs(r - 0.70), soft * 0.7) * 0.8 + step(abs(r - 0.86), soft * 0.7);
        float tick = step(0.86, r) * step(r, 0.95) * step(frac(ang * 48.0), 0.14);
        // астролябия: звезда о восьми хордах, крутится навстречу делениям
        float turn = atan2(e.y, e.x) - uDisc.w * 2.0 * PI * 2.5;
        float chord = 9.0;
        for (int k = 0; k < 8; k++)
        {
            // хорды касаются внутреннего кольца; толщина — в пикселях экрана, под любым углом одна
            float2 n2;
            sincos(uDisc.w * 5.0 * PI - k * PI * 0.25, n2.y, n2.x);
            chord = min(chord, abs(dot(e, n2) - 0.268) / length(n2 / axis));
        }
        float star8 = step(chord, 1.3) * step(0.30, r) * step(r, 0.70) * 0.55;
        // бусины-звёзды на кольцах
        float2 bead = float2(frac(turn / (2.0 * PI) * 8.0 + 0.5) - 0.5, r - 0.70);
        float gem = step(length(float2(bead.x * r * PI * 0.25 * uDisc.x, bead.y * lerp(uDisc.x, uDisc.y, abs(e.y) / max(r, 0.01)))), 5.0);
        col += float3(0.60, 0.86, 1.0) * saturate(lines + tick * 0.8 + star8) * 0.8;
        col = lerp(col, float3(1.0, 0.98, 0.90), gem);
        float2 c = floor(float2(ang * 60.0, r * 9.0));
        col += step(Hash(c), 0.10) * step(abs(frac(ang * 60.0) - 0.5), 0.12) * step(abs(frac(r * 9.0) - 0.5), 0.22) * 0.8;
        // волны от удара: кольцо бежит по стеклу
        float ra = length(float2(rel.x - uRippleA.x, rel.y * uDisc.x / uDisc.y)) - uRippleA.y;
        float rb = length(float2(rel.x - uRippleB.x, rel.y * uDisc.x / uDisc.y)) - uRippleB.y;
        float wash = saturate(1.0 - abs(ra + 34.0) / 46.0) * uRippleA.z + saturate(1.0 - abs(rb + 34.0) / 46.0) * uRippleB.z;
        col += float3(1.0, 0.70, 0.38) * floor(saturate(wash) * 4.0 + Bayer4(px) * 0.8) / 4.0 * 0.9;
        float heat = floor(saturate(warn * warn * 1.1 + burn * 0.9) * 5.0 + Bayer4(px) * 0.9) / 5.0;
        col = lerp(col, hot, saturate(heat) * step(0.02, warn + burn) * 0.72);
        col += hot * lines * saturate(warn + burn) * 0.5;
        col = lerp(col, float3(1.0, 0.80, 0.48), ring * (0.35 + 0.65 * warn));
        o = float4(col, 1.0) * 0.90;
        // край подшит: светлый кант, по нему золотые стежки
        float hem = step(1.0 - soft * 4.6, r) * step(r, 1.0 - soft * 2.6) * step(frac(ang * 72.0), 0.56);
        o = hem > 0.5 ? float4(1.0, 0.82, 0.42, 1.0) : o;
        o = r > 1.0 - soft * 1.5 ? float4(0.80, 0.95, 1.0, 1.0) : o;
    }
    else if (abs(e.x) < 1.0 && rel.y > 0.0)
    {
        float under = rel.y - rim;
        if (under < 14.0)
        {
            float3 side = under < 4.0 ? float3(0.36, 0.60, 1.0) : under < 10.0 ? float3(0.20, 0.18, 0.62) : float3(0.09, 0.06, 0.30);
            o = float4(lerp(side, hot, floor(side2 * side2 * 4.0 + Bayer4(px) * 0.8) / 4.0 * 0.45), 1.0);
        }
        else
        {
            // свет под кругом: струи уносит вниз
            float len = uSize.y - uDisc.y * 2.0 - 30.0;
            float k = saturate((under - 14.0) / len);
            float jets = N(float2(ap.x / 210.0, (ap.y - uFlow * 1.2) / 900.0)) * 0.6 + N(float2(ap.x / 60.0 + 0.3, (ap.y - uFlow * 2.0) / 700.0)) * 0.4;
            float a = saturate(jets * 2.0 - 0.55) * (1.0 - k) * (1.0 - k) * (1.0 - e.x * e.x);
            a = floor(a * 11.0 + Bayer4(px) * 0.7) / 11.0 * 0.62;
            o = float4(lerp(float3(0.45, 0.80, 1.0), float3(0.46, 0.24, 0.95), k) * a, a * 0.25);
        }
    }
    return o * uFade * vertexColor.a;
}

technique Ascension
{
    pass SkyPass { PixelShader = compile ps_3_0 SkyPS(); }
    pass GatePass { PixelShader = compile ps_3_0 GatePS(); }
    pass DiscPass { PixelShader = compile ps_3_0 DiscPS(); }
    pass PillarPass { PixelShader = compile ps_3_0 PillarPS(); }
    pass RayPass { PixelShader = compile ps_3_0 RayPS(); }
    pass CrestPass { PixelShader = compile ps_3_0 CrestPS(); }
}
