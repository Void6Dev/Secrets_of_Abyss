// fxc: /Op
// Небо в телескопе (Common/Systems/Telescope/TelescopeView.Draw.cs). Квад на весь экран, всё в арт-пикселях:
// p — точка экрана, q — точка неба (ось y вниз, 0 — середина неба). Небо поворачивается вокруг uPole.
//   SkyPass — что видно в окуляре: ночь с Млечным Путём, день, облака, луна с фазой, солнце и затмение,
//             падающий метеорит, холмы внизу.
//             Звёзды и созвездия рисует код поверх.
//   PlanetPass — одна планета в своём квадрате: шар с тенью, у Сатурна и Урана кольца.
//   CometPass — комета: голова, прямой голубой хвост и загнутый пыльный. Складывается с небом.
//   RimPass — стекло и всё вокруг него: тень у края линзы, латунный обод с делениями, чернота трубы.
// В обоих пассах uHole — дыра, которой раскрытый мешок скитальца съедает картинку: внутри прозрачно, и виден
// экран под ней (его к этому времени закрыла пустота, CloakArenaView).
// Рисовать в SpriteSortMode.Immediate + AlphaBlend (premultiplied).

sampler uImage0 : register(s0);   // белый квад
sampler uNoise : register(s2);    // SwampNoise: R, G — облака, B — прожилки (линейно, по кругу)

float2 uGrid;      // размер экрана в арт-пикселях
float4 uLens;      // xy — середина линзы, z — её радиус, w — толщина обода
float3 uShow;      // x — радиус, дальше которого чернота, y — закрыт ли мир внутри линзы, z — яркость неба; обод — по y
float2 uAim;       // точка неба в середине линзы, умноженная на uZoom
float uZoom;       // приближение: во столько раз небо крупнее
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

float4 uBody;      // планета: xy — середина на экране, z — радиус, w — которая (0 Меркурий … 6 Нептун). Комета: z — приближение, w — длина хвоста
float4 uBodyBox;   // xy — угол её квадрата, zw — размер
float3 uBodyLight; // откуда на планету светит солнце
float3 uBodyLean;  // планета: cos и sin наклона, доля оборота. Комета: xy — куда хвост, z — в какую сторону загнут

static const float CellPx = 8.0;

float Bayer2(float2 a)
{
    a = floor(a);
    return frac(a.x * 0.5 + a.y * a.y * 0.75);
}

float Bayer4(float2 a)
{
    a = frac(floor(a) * 0.25) * 4.0;    // узор с шагом 4; в приближении координаты в тысячах, и квадрату в Bayer2 не хватает точности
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

float2 Hash2(float2 c)
{
    float3 h = frac(float3(c.xyx) * float3(0.1031, 0.1030, 0.0973));
    h += dot(h, h.yzx + 33.33);
    return frac((h.xx + h.yz) * h.zy);
}

// Кратеры, по одному в клетке: дно темнее, стенка против солнца светлая, под солнцем — в тени. -1..1
float Craters(float2 u, float2 sun)
{
    float2 c = floor(u);
    float2 h = Hash2(c), h2 = Hash2(c + 57.0);
    float r = 0.12 + 0.26 * h2.x * h2.x;
    float2 d = (u - c - 0.5 - (h - 0.5) * (0.96 - 2.0 * r)) / r;
    float far = length(d);
    float wall = dot(d / max(far, 0.01), sun);
    float inside = -0.30 - wall * smoothstep(0.35, 0.95, far);
    float rim = 0.55 + wall * 0.35;
    return step(0.35, h2.y) * (far < 1.0 ? inside : far < 1.22 ? rim : 0.0);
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
    float2 q = (rel + uAim) / uZoom;
    float bay = Bayer4(rel + floor(uAim));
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
            // Ближе видны кратеры, чем сильнее приближено, тем мельче
            float2 sun = float2(sin(uMoon.w), -0.5);
            float2 cp = m * (1.0 + 0.30 * r2);
            float dents = Craters(cp * 3.1 + 7.3, sun) * saturate(uZoom - 1.2) + Craters(cp * 7.7 + 31.7, sun) * saturate((uZoom - 1.6) * 0.8)
                + Craters(cp * 19.0 + 3.1, sun) * saturate((uZoom - 3.0) * 0.5);
            tone = saturate(tone + floor(dents * 4.0 + 0.5 + (bay - 0.5) * 0.5) / 4.0 * 0.26);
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

// Ступени без дизеринга: у планет ровные плоские пятна
float Flat(float v, float n)
{
    return floor(saturate(v) * n + 0.5) / n;
}

float4 PlanetPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = floor(uv * uBodyBox.zw) + uBodyBox.xy;
    float2 rel = p - uLens.xy;
    float kind = uBody.w, size = uBody.z;
    float bay = Bayer4(p - uBody.xy + 1024.0);
    float2 m = (p - uBody.xy) / (size + 0.25);
    float2 b = float2(m.x * uBodyLean.x + m.y * uBodyLean.y, m.y * uBodyLean.x - m.x * uBodyLean.y);
    float r2 = dot(m, m);
    float z = sqrt(max(1.0 - r2, 0.0));

    // Широта и долгота: ось чуть наклонена к нам, y вниз
    float tip = kind == 4.0 ? 0.32 : kind == 2.0 ? 0.26 : 0.10;
    float lat = clamp(b.y * sqrt(1.0 - tip * tip) - z * tip, -1.0, 1.0);
    float turn = frac(atan2(b.x, z * sqrt(1.0 - tip * tip) + b.y * tip + 0.0001) / 6.2831853 + 0.5 - uBodyLean.z);
    float2 g = float2(turn, lat * 0.5);
    float n1 = tex2D(uNoise, g * float2(1.0, 0.62) + float2(0.13, 0.37)).r;
    float n2 = tex2D(uNoise, g * float2(2.0, 1.30) + float2(0.51, 0.22)).b;
    float n3 = tex2D(uNoise, g * float2(1.0, 2.80) + float2(0.71, 0.05)).g;
    float close = saturate((size - 5.0) / 9.0);

    float3 col = float3(0.0, 0.0, 0.0);
    if (kind < 0.5)
    {
        float t = Flat((n1 - 0.36) * 2.6, 3.0);
        col = lerp(float3(0.78, 0.70, 0.62), float3(0.47, 0.41, 0.41), t);
        col += Craters(float2(turn * 14.0, lat * 4.6) + 5.0, uBodyLight.xy) * 0.13 * close;
    }
    else if (kind < 1.5)
    {
        float t = Flat(0.5 + 0.5 * sin(lat * 7.0 + abs(b.x) * 1.6 + n3 * 5.0), 3.0);
        col = lerp(float3(1.00, 0.93, 0.74), float3(0.87, 0.68, 0.43), t * 0.85);
    }
    else if (kind < 2.5)
    {
        float t = Flat((n1 * 0.85 + n2 * 0.25 - 0.44) * 4.2, 3.0);
        col = lerp(float3(0.82, 0.44, 0.27), float3(0.42, 0.21, 0.21), t);
        col = lerp(col, float3(0.92, 0.62, 0.40), step(0.34, lat) * step(n1, 0.46) * 0.7);
        col = lat < -0.88 + n2 * 0.12 || lat > 0.95 - n1 * 0.05 ? float3(0.95, 0.95, 1.00) : col;
    }
    else if (kind < 3.5)
    {
        float wave = lat + (n3 - 0.5) * 0.10 * close;
        float t = Flat(0.5 + 0.42 * sin(wave * 13.0 + 0.9) + 0.22 * sin(wave * 29.0), 4.0);
        col = lerp(float3(0.98, 0.90, 0.75), float3(0.66, 0.38, 0.27), t);
        col = lerp(col, float3(0.60, 0.47, 0.45), smoothstep(0.62, 0.86, abs(lat)) * 0.7);
        float2 eye = float2((frac(turn - 0.30 + 0.5) - 0.5) * 6.2831853 * sqrt(1.0 - lat * lat) / 0.40, (lat - 0.36) / 0.17);
        float far = dot(eye, eye);
        col = far < 1.75 ? float3(0.99, 0.90, 0.78) : col;
        col = far < 1.0 ? float3(0.84, 0.36, 0.22) : col;
        col = far < 0.28 ? float3(0.68, 0.24, 0.19) : col;
    }
    else if (kind < 4.5)
    {
        float t = Flat(0.5 + 0.45 * sin(lat * 11.0 + 0.4) + (n3 - 0.5) * 0.25 * close, 3.0);
        col = lerp(float3(0.99, 0.86, 0.60), float3(0.80, 0.58, 0.37), t);
        col = lerp(col, float3(0.62, 0.54, 0.46), smoothstep(0.66, 0.90, abs(lat)) * 0.6);
    }
    else if (kind < 5.5)
    {
        float t = Flat(0.5 - lat * 0.55 + (n3 - 0.5) * 0.3, 3.0);
        col = lerp(float3(0.52, 0.82, 0.86), float3(0.80, 0.97, 0.95), t);
    }
    else
    {
        float t = Flat(0.5 + 0.40 * sin(lat * 6.0 + 1.0) + (n3 - 0.5) * 0.9, 3.0);
        col = lerp(float3(0.36, 0.55, 1.00), float3(0.17, 0.27, 0.78), t);
        float2 eye = float2((frac(turn - 0.62 + 0.5) - 0.5) * 6.2831853 / 0.42, (lat - 0.30) / 0.17);
        float far = dot(eye, eye);
        col = far < 1.0 ? float3(0.10, 0.15, 0.50) : col;
        // перистые облака: редкие длинные штрихи вдоль широты
        float wisp = tex2D(uNoise, float2(turn + 0.2, lat * 1.9 + 0.6)).r;
        col = close > 0.3 && wisp > 0.69 && abs(lat) < 0.75 ? float3(0.80, 0.89, 1.00) : col;
    }

    // Пока шар мал, он просто светится: тень и полосы на трёх пикселях — грязь
    float lit = dot(float3(m, z), uBodyLight);
    float shade = Steps(lit * 1.9 + 0.10, 5.0, bay);
    float3 dark = col * float3(0.10, 0.10, 0.20) + float3(0.012, 0.014, 0.045);
    float far_ = 1.0 - saturate((size - 2.5) / 3.5);
    float phased = kind > 0.5 && kind < 1.5 ? far_ * 0.4 : far_;
    col = lerp(dark, col * lerp(float3(0.82, 0.76, 0.86), float3(1.06, 1.04, 1.0), shade), saturate(max(shade * 1.25, phased)));
    float alpha = r2 <= 1.0 ? 1.0 : 0.0;

    // Кольца: ближняя половина закрывает шар, дальнюю он закрывает и затеняет
    if (kind > 3.5 && kind < 5.5)
    {
        float open = kind < 4.5 ? 0.34 : 0.26;
        float2 rb = float2(b.x, b.y / open);
        float rr = length(rb);
        float ring = 0.0;
        float3 ice = float3(0.0, 0.0, 0.0);
        if (kind < 4.5)
        {
            ring = rr > 1.24 && rr < 2.28 ? 1.0 : 0.0;
            float groove = tex2D(uNoise, float2(rr * 0.55, 0.40)).r;
            ice = rr < 1.50 ? float3(0.50, 0.40, 0.33) : rr < 1.94 ? lerp(float3(0.99, 0.88, 0.67), float3(0.82, 0.68, 0.50), Flat((groove - 0.35) * 2.4 * close, 3.0)) : float3(0.76, 0.66, 0.55);
            ring *= rr < 1.50 ? step(bay, 0.55) : 1.0;
            ring *= size > 9.0 && abs(rr - 1.98) < 0.045 ? 0.12 : 1.0;
        }
        else
        {
            ring = abs(rr - 1.92) < max(0.035, 0.7 / size) ? 0.55 * saturate((size - 7.0) / 8.0) : 0.0;
            ice = float3(0.60, 0.74, 0.78);
        }
        float front = step(0.0, b.y);
        // шар бросает тень назад, в плоскости колец
        float2 cast = normalize(-uBodyLight.xz);
        ice *= dot(rb, cast) > 0.0 && abs(rb.x * cast.y - rb.y * cast.x) < 0.97 ? 0.16 : 1.0;
        // тень самого кольца на шаре
        if (kind < 4.5 && alpha > 0.5)
            col *= b.y < 0.0 && b.y > -open * 0.34 && size > 7.0 ? 0.55 : 1.0;
        float over = ring * (front > 0.5 ? 1.0 : 1.0 - alpha);
        col = lerp(col, ice, over);
        alpha = max(alpha, over);
    }
    alpha *= step(length(rel), uLens.z + 1.0);
    return float4(saturate(col) * alpha, alpha) * vertexColor.a;
}

float4 CometPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = floor(uv * uBodyBox.zw) + uBodyBox.xy;
    float2 rel = p - uLens.xy;
    float bay = Bayer4(rel + floor(uAim));
    float2 d = (p - uBody.xy) / uBody.z;
    float along = dot(d, uBodyLean.xy);
    float side = dot(d, float2(-uBodyLean.y, uBodyLean.x)) * uBodyLean.z;
    float far = length(d);

    // Прямой хвост: газ, течёт жилками
    float t = saturate(along / uBody.w);
    float wide = 0.9 + t * 7.0;
    float vein = tex2D(uNoise, float2(side / wide * 0.16 + 0.31, along / 210.0 - uTime * 0.035)).r;
    float fine = tex2D(uNoise, float2(side / wide * 0.42 + 0.77, along / 120.0 - uTime * 0.070)).b;
    float gas = exp(-side * side / (wide * wide) * 1.7) * pow(1.0 - t, 1.6) * saturate(vein * 1.3 + fine * 0.8 - 0.32) * step(0.0, along) * 1.40;

    // Пыль отстаёт и загибается
    float t2 = saturate(along / (uBody.w * 0.74));
    float bend = side - t2 * t2 * 27.0;
    float wide2 = 1.3 + t2 * 15.0;
    float dust = exp(-bend * bend / (wide2 * wide2) * 1.5) * pow(1.0 - t2, 1.35) * step(0.0, along) * 1.10;
    dust *= 0.75 + 0.5 * tex2D(uNoise, float2(bend / 60.0, along / 150.0 - uTime * 0.012)).g;

    // Голова: зеленоватое облако, в нём, если приблизить, — ядро со струями
    float coma = exp(-far / 3.1) * 1.25;
    float ang = atan2(d.y, d.x) / 6.2831853;
    float jet = tex2D(uNoise, float2(ang * 2.0, far * 0.05 - uTime * 0.05)).b;
    coma *= lerp(1.0, 0.62 + jet * 0.9, saturate(uBody.z / 4.0 - 0.4));

    float3 col = float3(0.33, 0.60, 1.00) * Steps(gas, 7.0, bay) + float3(1.00, 0.86, 0.62) * Steps(dust, 7.0, bay) * 0.62;
    col += float3(0.56, 1.00, 0.84) * Steps(coma, 8.0, bay);
    col = far < max(0.42, 0.75 / uBody.z) ? float3(1.0, 1.0, 1.0) : col;
    col *= step(length(rel), uLens.z + 1.0);
    return float4(saturate(col), 0.0) * vertexColor.a;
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
    pass PlanetPass
    {
        PixelShader = compile ps_3_0 PlanetPS();
    }
    pass CometPass
    {
        PixelShader = compile ps_3_0 CometPS();
    }
    pass RimPass
    {
        PixelShader = compile ps_3_0 RimPS();
    }
}
