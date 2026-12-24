// fxc: /Op
// Небо в телескопе (Common/Systems/Telescope/TelescopeView.Draw.cs). Квад на весь экран, всё в арт-пикселях:
// p — точка экрана, q — точка неба (ось y вниз, 0 — середина неба). Небо поворачивается вокруг uPole.
//   SkyPass — что видно в окуляре: ночь с Млечным Путём, день, облака, луна с фазой, солнце и затмение,
//             падающий метеорит, холмы внизу.
//             Звёзды и созвездия рисует код поверх.
//   RimPass — стекло и всё вокруг него: тень у края линзы, латунный обод с делениями, чернота трубы.
// В обоих пассах uHole — дыра, которой раскрытый мешок скитальца съедает картинку: внутри прозрачно, и виден
// экран под ней (его к этому времени закрыла пустота, CloakArenaView).
// Рисовать в SpriteSortMode.Immediate + AlphaBlend (premultiplied).

sampler uImage0 : register(s0);   // белый квад
sampler uNoise : register(s2);    // SwampNoise: R, G — облака, B — прожилки (линейно, по кругу)

float2 uGrid;      // размер экрана в арт-пикселях
float4 uLens;      // xy — середина линзы, z — её радиус, w — толщина обода
float3 uShow;      // x — радиус, дальше которого чернота, y — закрыт ли мир внутри линзы, z — яркость неба; обод — по y
float2 uAim;       // точка неба в середине линзы
float2 uPole;      // вокруг чего поворачивается небо
float2 uTurn;      // cos и sin поворота
float uTime;
float3 uSky;       // цвет неба сейчас (Main.ColorOfTheSkies)
float4 uAir;       // x — видны ли звёзды, y — облачность, z — кровавая луна, w — всё гаснет (призыв)
float4 uMoon;      // xy — место на небе, z — радиус, w — фаза в радианах (0 — полная)
float3 uMoonTint;
float uMoonShow;   // насколько видна луна: у горизонта и под глазом кровавой луны её нет
float4 uSun;       // xy — место на небе, z — радиус, w — сияние вокруг (0 — солнца нет)
float uEclipse;    // насколько чёрный диск надвинулся на солнце, 1 — закрыл целиком
float4 uMeteor;    // xy — место на небе, z — радиус (0 — нет), w — непрозрачность
float3 uFall;      // xy — куда летит, z — длина хвоста
float2 uFlash;     // x — где упал, y — сила зарева за холмами
float uGlare;      // солнце в самой середине стекла
float4 uHole;      // xy — середина дыры на экране, z — радиус (0 — нет)

static const float CellPx = 8.0;

float Bayer2(float2 a)
{
    a = floor(a);
    return frac(a.x * 0.5 + a.y * a.y * 0.75);
}

float Bayer4(float2 a)
{
    return Bayer2(0.5 * a) * 0.25 + Bayer2(a);
}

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

// Ступени яркости с дизерингом на границах
float Steps(float v, float n, float bay)
{
    return floor(saturate(v) * n + bay * 0.8) / n;
}

// Клетки растут квадратами от середины дыры — та же волна, что у пустоты мешка. x — 1, если дыра; y — кромка
float2 Hole(float2 p)
{
    float2 cell = floor(p / CellPx) * CellPx + CellPx * 0.5;
    float2 d = cell - uHole.xy;
    float far = length(d);
    float ang = atan2(d.y, d.x);
    float hem = sin(ang * 5.0 + far / 65.0) + 0.5 * sin(ang * 3.0 - far / 45.0 + 1.7);
    float c = uHole.z > 0.0 ? saturate((uHole.z - far - hem * 12.0) / 70.0) : 0.0;
    float2 dc = abs(p + 0.5 - cell);
    float m = max(dc.x, dc.y);
    float half_ = floor(c * 4.0 + 0.5);
    float open = step(m, half_ - 1.0 + step(0.999, c));
    float rim = step(m, half_) * (1.0 - open) * step(0.01, c);
    return float2(open, rim);
}

float3 Night(float2 q, float2 v, float bay)
{
    float low = saturate((q.y + 420.0) / 900.0);
    float3 col = lerp(float3(0.022, 0.024, 0.075), float3(0.060, 0.066, 0.165), Steps(low, 8.0, bay));

    // Млечный Путь: полоса наискосок через весь купол, поворачивается вместе со звёздами
    float2 u = v / 340.0;
    float w = tex2D(uNoise, u * 0.45 + float2(0.21, 0.67)).g - 0.5;
    float w2 = tex2D(uNoise, u * 0.9 + float2(0.53, 0.11)).r - 0.5;
    float band = dot(v, float2(0.64, 0.77)) + 840.0 + w * 260.0;
    float core = saturate(1.0 - abs(band) / 210.0);
    float n = tex2D(uNoise, u * 1.1 + float2(w2, w) * 0.35).r;
    float dust = tex2D(uNoise, u * 2.1 + float2(0.37, 0.19)).b;
    float dens = saturate(core * 1.25 * (0.35 + n) - dust * 0.34);
    float3 milk = lerp(float3(0.115, 0.135, 0.330), float3(0.300, 0.250, 0.440), saturate(core * 1.3 - 0.25 + w2));
    col += milk * Steps(dens, 5.0, bay) * 0.95;
    // редкие тёмно-синие разводы в стороне от полосы
    col += float3(0.020, 0.045, 0.085) * Steps(saturate(n * 1.5 - 0.6), 4.0, bay);
    return col;
}

float4 SkyPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = floor(uv * uGrid);
    float2 rel = p - uLens.xy;
    float2 hole = Hole(p);
    if (length(rel) > uLens.z + 1.0 || hole.x > 0.5)
        return float4(0.0, 0.0, 0.0, 0.0);
    float2 q = rel + uAim;
    float bay = Bayer4(q);
    float2 d = q - uPole;
    float2 v = float2(d.x * uTurn.x + d.y * uTurn.y, d.y * uTurn.x - d.x * uTurn.y);

    float low = saturate((q.y + 420.0) / 800.0);
    float3 day = lerp(float3(0.36, 0.60, 1.00), float3(0.74, 0.88, 1.00), Steps(low, 9.0, bay)) * uSky;
    float3 col = day * (1.0 - uAir.x) + Night(q, v, bay) * max(uAir.x, 0.35);
    col = lerp(col, col * float3(1.5, 0.55, 0.6) + float3(0.070, 0.0, 0.010), uAir.z);

    // Солнце. В затмение на него наползает чёрный диск, и вокруг встаёт корона, а у горизонта — заря
    if (uSun.w > 0.0)
    {
        float2 sd = q - uSun.xy;
        float s = length(sd);
        float full = smoothstep(0.86, 1.0, uEclipse);
        float glow = Steps(exp(-s / (uSun.z * 1.5)), 7.0, bay);
        col += float3(1.0, 0.72, 0.34) * glow * 0.85 * uSun.w * (1.0 - uEclipse);
        col += float3(0.36, 0.13, 0.05) * Steps(saturate((q.y + 20.0) / 420.0), 6.0, bay) * full * uSun.w;

        float2 ray = float2(atan2(sd.y, sd.x) / 6.2831853 * 2.0, uTime * 0.006);
        float reach = tex2D(uNoise, ray + float2(0.13, 0.42)).r * 0.65 + tex2D(uNoise, ray * float2(3.0, 1.0) + float2(0.57, 0.08)).b * 0.35;
        float corona = exp(-max(s - uSun.z, 0.0) / (uSun.z * (0.22 + 1.5 * reach * reach)));
        col += lerp(float3(0.86, 0.30, 0.13), float3(1.0, 0.86, 0.62), corona) * Steps(corona, 7.0, bay) * full * uSun.w;

        col = s < uSun.z ? float3(1.0, 0.98, 0.86) : s < uSun.z + 3.0 - full ? float3(1.0, 0.88, 0.46) : col;
        float2 over = sd - float2(-0.90, -0.44) * (1.0 - uEclipse) * uSun.z * 2.3;
        if (uEclipse > 0.0 && s < uSun.z + 3.0 - 3.0 * full && length(over) < uSun.z + 0.5)
            col = float3(0.020, 0.010, 0.028);
    }

    // Луна: шар с кратерами, тень фазы идёт по нему
    float2 m = (q - uMoon.xy) / uMoon.z;
    float r2 = dot(m, m);
    float clear = saturate(1.0 - uAir.y * 1.1);
    if (uMoon.z > 1.0)
    {
        float full = 0.5 + 0.5 * cos(uMoon.w);
        col += uMoonTint * Steps(exp(-max(sqrt(r2) - 1.0, 0.0) * 2.1), 8.0, bay) * 0.20 * full * clear * uMoonShow;
        if (r2 < 1.0)
        {
            float3 nrm = float3(m, sqrt(1.0 - r2));
            float lit = dot(nrm, float3(sin(uMoon.w), -0.16, cos(uMoon.w)));
            float2 sp = m * (1.0 + 0.35 * r2) * 0.17;
            float sea = tex2D(uNoise, sp + float2(0.31, 0.72)).r;
            float pits = tex2D(uNoise, sp * 2.6 + float2(0.62, 0.14)).b;
            float tone = 0.96 - Steps(saturate((sea - 0.42) * 3.2), 3.0, bay) * 0.30 - step(0.60, pits) * 0.13;
            float shade = Steps(lit * 2.4 + 0.10, 4.0, bay);
            float3 dark = float3(0.050, 0.056, 0.125);
            col = lerp(col, lerp(dark + uMoonTint * 0.03 * tone, uMoonTint * tone, shade), uMoonShow);
        }
    }

    // Облака: днём белые, ночью тёмные, в дождь затягивают всё
    float2 cu = float2(q.x / 620.0 + uTime * 0.0022, q.y / 250.0);
    float cw = tex2D(uNoise, cu * 0.6 + float2(0.1, uTime * 0.0007)).g;
    float cn = tex2D(uNoise, cu + (cw - 0.5) * 0.22).r * 0.72 + tex2D(uNoise, cu * 2.7 + cw * 0.2).g * 0.28;
    float cover = saturate((cn - lerp(0.53, -0.10, uAir.y)) * lerp(4.6, 3.0, uAir.y));
    float top = saturate(cover * 0.6 + 0.35 + (tex2D(uNoise, cu + float2(0.0, 0.035)).r - cn) * 1.6);
    float3 cloud = lerp(float3(0.085, 0.095, 0.165), float3(0.94, 0.96, 1.00) * uSky, 1.0 - uAir.x) * lerp(0.62, 1.0, Steps(top, 4.0, bay));
    cloud *= lerp(1.0, 0.62, uAir.y * (1.0 - uAir.x));
    col = lerp(col, cloud, Steps(cover, 5.0, bay) * lerp(0.80, 0.97, uAir.y) * lerp(1.0, saturate(uAir.y * 2.0), uAir.x));

    // Метеорит: камень в огне, хвост рвётся клочьями — те же цвета, что у ванильного
    if (uMeteor.z > 0.0)
    {
        float2 md = q - uMeteor.xy;
        float far = length(md);
        float back = -dot(md, uFall.xy);
        float side = dot(md, float2(-uFall.y, uFall.x));
        float t = saturate(back / uFall.z);
        float wide = uMeteor.z * (1.34 - t * 0.55);
        float lick = tex2D(uNoise, float2(side / (uMeteor.z * 5.0) + 0.3, back / (uMeteor.z * 15.0) - uTime * 1.7)).r;
        float fine = tex2D(uNoise, float2(side / (uMeteor.z * 1.7), back / (uMeteor.z * 5.5) - uTime * 2.9)).b;
        float heat = back > -uMeteor.z * 1.3 && back < uFall.z ? (1.0 - t) * 0.72 + 0.52 - abs(side) / wide * 0.62 + (lick * 0.5 + fine * 0.6 - 0.55) * (0.8 + 2.4 * t) : 0.0;
        heat = back < 0.0 ? step(far, uMeteor.z * 1.22) : heat * step(abs(side), wide * 1.15);
        float3 fire = heat > 0.80 ? float3(1.0, 0.86, 0.36) : heat > 0.56 ? float3(1.0, 0.68, 0.16) : float3(1.0, 0.32, 0.06);
        float3 burn = col + float3(1.0, 0.42, 0.13) * Steps(exp(-far / (uMeteor.z * 2.6)), 6.0, bay) * 0.55;
        burn = heat > 0.36 ? fire : burn;
        float crust = tex2D(uNoise, md / (uMeteor.z * 7.0) + float2(0.4, 0.2)).r * 0.7 + tex2D(uNoise, md / (uMeteor.z * 2.6)).b * 0.5;
        float3 rock = crust > 0.62 ? float3(0.55, 0.34, 0.22) : crust > 0.44 ? float3(0.42, 0.24, 0.18) : float3(0.29, 0.15, 0.15);
        rock = uMeteor.z > 5.0 ? rock : float3(1.0, 0.95, 0.72);
        burn = far < uMeteor.z ? rock : burn;
        col = lerp(col, burn, uMeteor.w);
    }
    float2 fd = (q - float2(uFlash.x, 350.0)) * float2(0.62, 1.0);
    col += float3(1.0, 0.50, 0.18) * Steps(exp(-length(fd) / (45.0 + 75.0 * uFlash.y)) * saturate(uFlash.y * 1.4), 7.0, bay);

    col *= 1.0 - uAir.w * 0.97;

    // Холмы у горизонта
    float hx = floor(q.x);
    float ridge = 396.0 - tex2D(uNoise, float2(hx / 900.0, 0.31)).r * 120.0 - tex2D(uNoise, float2(hx / 210.0, 0.77)).g * 26.0;
    float pine = abs(frac(hx / 11.0 + floor(hx / 11.0) * 0.37) - 0.5) * 18.0 * tex2D(uNoise, float2(floor(hx / 11.0) * 0.113, 0.53)).r;
    float3 land = lerp(float3(0.13, 0.20, 0.19) * uSky, float3(0.014, 0.016, 0.044), uAir.x) * (1.0 - uAir.w);
    land += float3(0.34, 0.13, 0.05) * uFlash.y * exp(-abs(q.x - uFlash.x) / 120.0 - max(q.y - ridge, 0.0) / 34.0) * (1.0 - uAir.w);
    col = q.y > ridge - pine ? land : col;

    col = lerp(col, float3(1.0, 0.97, 0.88), uGlare);
    col = lerp(col, Iris(uTime * 0.25 + (p.x - p.y) * 0.008) * 1.2, hole.y);
    return float4(saturate(col) * uShow.z, 1.0) * uShow.y * vertexColor.a;
}

float4 RimPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = floor(uv * uGrid);
    float2 hole = Hole(p);
    if (hole.x > 0.5)
        return float4(0.0, 0.0, 0.0, 0.0);
    float2 rel = p - uLens.xy;
    float r = length(rel);
    float bay = Bayer4(p);
    float3 edge = Iris(uTime * 0.25 + (p.x - p.y) * 0.008) * 1.2;
    float4 outside = float4(lerp(float3(0.0, 0.0, 0.0), edge, hole.y), 1.0) * step(uShow.x, r);

    float t = r - uLens.z;
    float4 col = outside;
    if (t < 0.0)
    {
        // Стекло: темнеет к краю, сверху слева — блик просветления
        float shade = Steps(saturate((r / uLens.z - 0.80) / 0.20), 6.0, bay) * 0.72;
        float2 n = rel / max(r, 1.0);
        // серпик: к концам сходит на нет
        float turned = saturate((dot(n, float2(-0.66, -0.75)) - 0.955) / 0.045);
        float arc = step(abs(r / uLens.z - 0.935), 0.011 * turned) * step(bay, 0.25 + turned);
        float3 glint = float3(0.40, 0.52, 0.80) * arc * 0.34;
        float4 glass = float4(glint * (1.0 - shade), shade);
        glass = lerp(glass, float4(edge, 1.0), hole.y);
        col = glass * uShow.y;
    }
    else if (t < uLens.w)
    {
        float k = t / uLens.w;
        float2 n = rel / r;
        float side = dot(n, float2(-0.60, -0.80));                  // свет сверху слева
        float bevel = k < 0.16 ? -0.55 - side * 0.35 : k < 0.30 ? 0.34 - side * 0.30 : k < 0.78 ? side * 0.30 + 0.06 : k < 0.90 ? 0.30 + side * 0.34 : -0.50;
        float ang = atan2(n.x, -n.y) / 6.2831853 * 12.0;            // часы: 0 — двенадцать
        float tick = abs(ang - floor(ang + 0.5)) * 0.5235988 * r;
        float minute = abs(ang * 5.0 - floor(ang * 5.0 + 0.5)) * 0.1047198 * r;
        float cut = k > 0.34 && k < 0.74 && tick < 1.1 ? 1.0 : k > 0.56 && k < 0.74 && minute < 0.6 ? 0.7 : 0.0;
        float v = floor(saturate(0.50 + bevel * 0.8 - cut * 0.5) * 4.0 + bay * 0.55);
        float3 brass = v < 0.5 ? float3(0.145, 0.070, 0.075) : v < 1.5 ? float3(0.353, 0.184, 0.110) : v < 2.5 ? float3(0.557, 0.310, 0.133)
            : v < 3.5 ? float3(0.769, 0.506, 0.184) : float3(0.910, 0.710, 0.290);
        brass = lerp(brass * 0.80 * (1.0 - 0.55 * uAir.w), edge, hole.y);
        col = lerp(outside, float4(brass, 1.0), uShow.y);
    }
    return col * vertexColor.a;
}

technique Technique1
{
    pass SkyPass
    {
        PixelShader = compile ps_3_0 SkyPS();
    }
    pass RimPass
    {
        PixelShader = compile ps_3_0 RimPS();
    }
}
