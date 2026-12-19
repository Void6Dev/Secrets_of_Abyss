// fxc: /Op
// Всё, что вокруг украденного солнца (StolenSun.Draw.cs); сам диск — StolenSun.fx. Сетка — арт-пиксель (2 px), тона
// ступенями с дизерингом. Без пре-шейдеров: FNA считает их неверно.
//   LightPass   — свет солнца на весь экран. Где он кончается, говорит карта uReach: столбец на угол, расстояние до первого
//                 блока. Отсюда и мягкая тень, и раскалённые грани блоков. В затмение светят только лучи uBeam. Аддитив.
//   CrownPass   — корона затмения: длинные серебряные перья из-за луны. Аддитив.
//   MoonPass    — луна: тёмный шар с кратерами, край подсвечен солнцем сзади, трещины.
//   HolePass    — чёрная дыра с диском: ближняя половина диска идёт перед ней, дальняя загнута вокруг.
//   RemnantPass — туманность, оставшаяся от звезды: растущая оболочка из волокон. Аддитив.

sampler uImage0 : register(s0);
sampler uReach : register(s1);    // RG — расстояние * 8, px (точечно, по кругу)
sampler uNoise : register(s2);    // SwampNoise (линейно, повтор)

float4 uArea;      // мировой прямоугольник квада, px
float2 uAt;        // середина звезды в мире, px
float uTime;
float uRadius;     // px; LightPass: радиус диска
float uFade;
float uGain;       // LightPass: сила
float uWhite;      // LightPass: 0 — солнце, 1 — вспышка
float3 uTint;      // LightPass: цвет света
float uInner;      // LightPass: сколько света ложится поверх самой звезды
float uOnlyBeams;  // LightPass: 0 — светит всё, 1 — только лучи
float4 uBeam[6];   // LightPass: x — угол, y — половина ширины (рад), z — сила
float4 uMoon;      // MoonPass: xy — куда от луны солнце (в её радиусах), z — трещины 0..1, w — закрыла солнце 0..1
float4 uCave;      // RemnantPass: xy — угол арены в мире (px), zw — размер в клетках; её маска в uReach: R — снаружи стенок
float uGrow;       // RemnantPass: возраст 0..1

static const float Tau = 6.2831853;

float Bayer2(float2 a) { a = floor(a); return frac(a.x * 0.5 + a.y * a.y * 0.75); }
float Bayer4(float2 a) { return Bayer2(0.5 * a) * 0.25 + Bayer2(a); }
float4 Noise(float2 p) { return tex2Dlod(uNoise, float4(p, 0.0, 0.0)); }

// Середина арт-пикселя в мире
float2 Art(float2 uv) { return floor((uArea.xy + uv * uArea.zw) / 2.0) * 2.0 + 1.0; }

float Steps(float v, float n, float bay) { return floor(v * n + bay) / n; }
float3 Steps3(float3 v, float n, float bay) { return floor(v * n + bay) / n; }

// ---------- СВЕТ ----------

float ReachAt(float turn)
{
    float2 m = tex2Dlod(uReach, float4(turn, 0.5, 0.0, 0.0)).rg;
    return (floor(m.r * 255.0 + 0.5) * 256.0 + floor(m.g * 255.0 + 0.5)) / 8.0;
}

float4 LightPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 ap = Art(uv), d = ap - uAt;
    float bay = Bayer4(ap / 2.0);
    float r = length(d) + 0.01;
    float angle = atan2(d.y, d.x);
    float turn = angle / Tau;

    // Солнце — не точка: у края тени свет сходит на нет, и чем дальше от угла, тем шире
    float lit = 0.0;
    [unroll] for (int k = -3; k <= 3; k++)
        lit += step(r, ReachAt(turn + k * 0.0011));
    lit /= 7.0;
    float here = ReachAt(turn);

    // Лучи из-за луны: раскалённая жила, по краям остывает
    float beam = 0.0, core = 0.0;
    [unroll] for (int i = 0; i < 6; i++)
    {
        float off = abs(frac((angle - uBeam[i].x) / Tau + 0.5) - 0.5) * Tau;
        float side = saturate(1.0 - off / max(uBeam[i].y, 0.0001));
        float px = (uBeam[i].y - off) * r;                     // px до края луча
        float on = step(0.0, px) * uBeam[i].z;
        beam = max(beam, on * (0.55 + 0.45 * side + 0.55 * step(px, 4.0)));
        core = max(core, on * side * side);
    }

    // Пыль в свету: полосы вдоль лучей и редкие искры
    float streak = Noise(float2(turn * 5.0, uTime * 0.035 + r / 5200.0)).r * 0.6 + Noise(float2(turn * 17.0 + 0.3, r / 3100.0 - uTime * 0.05)).b * 0.4;
    float rush = Noise(float2(turn * 23.0, r / 900.0 - uTime * 1.6)).b;
    float2 drift = float2(uTime * 0.012, -uTime * 0.02);
    float speck = smoothstep(0.80, 0.90, Noise(ap / 190.0 + drift).r) * smoothstep(0.55, 0.75, Noise(ap / 47.0 - drift * 2.0).b);

    float near = max(0.0, 1.0 - r / 760.0);
    float full = (0.13 + 0.30 * near * near) * (0.62 + 0.76 * streak) + 0.16 * speck;
    float rays = beam * (0.30 + 0.28 * rush) + core * 0.55 + beam * speck * 0.4;
    // Сам диск свет не засвечивает, а лучи затмения вырываются из-за края луны
    float disc = smoothstep(uRadius * 0.82, uRadius * 1.06, r);
    full *= lerp(uInner, 1.0, disc);
    rays *= step(uRadius * 0.985, r) * (1.0 + 0.9 * exp(-(r - uRadius) / 70.0));
    float power = lerp(full, rays, uOnlyBeams) * lit;

    // Кромка тени тлеет: по ней видно, где встать
    float ember = saturate(lit * (1.0 - lit) * 4.0) * lerp(1.0, beam * disc, uOnlyBeams) * 0.10;
    // Грань блока, в которую бьёт свет
    float face = step(here - r, 5.0) * step(r, here) * disc * step(r, 2400.0) * lerp(1.0, beam * 1.3, uOnlyBeams) * (0.22 + 0.45 * near);

    float3 hot = float3(1.0, 0.93, 0.74), white = float3(1.0, 0.97, 0.92);
    float3 col = lerp(uTint, hot, saturate(near * near * 0.6 + core * uOnlyBeams)) * power;
    col = lerp(col, white * power, uWhite);
    col += lerp(float3(1.0, 0.42, 0.12), white, uWhite) * (ember + face);
    col *= uGain;
    col = Steps3(col, 22.0, bay);
    return float4(col * uFade, 0.0) * vertexColor.a;
}

// ---------- КОРОНА ----------

float4 CrownPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 ap = Art(uv), d = (ap - uAt) / uRadius;
    float bay = Bayer4(ap / 2.0);
    float r = length(d);
    if (r < 0.9)
        return float4(0.0, 0.0, 0.0, 0.0);
    float u = atan2(d.y, d.x) / Tau;
    float bend = (r - 1.0) * 0.018;
    float wide = Noise(float2(u * 2.0 + 0.17 + bend, 0.31 + uTime * 0.010)).r;
    float feather = Noise(float2(u * 11.0 - bend * 5.0, 0.62 + uTime * 0.02)).r * 0.6 + Noise(float2(u * 31.0 + bend * 9.0, 0.2 - uTime * 0.03)).b * 0.4;
    float reach = 0.55 + 2.6 * pow(saturate((wide - 0.22) * 1.6), 1.6);
    float out1 = (r - 1.0) / reach;
    float plume = saturate(1.0 - out1) * smoothstep(0.30, 0.72, feather + 0.35 * (1.0 - out1));
    float ring = exp(-(r - 1.0) * 9.0);
    float v = Steps(saturate(plume * 0.62 + ring * 0.9), 7.0, bay);
    float3 col = lerp(float3(0.30, 0.24, 0.72), float3(0.96, 0.94, 1.0), saturate(v * 1.25));
    col = lerp(col, float3(1.0, 0.62, 0.52), ring * 0.45 * step(r, 1.12));       // хромосфера у самого края
    return float4(col * v * uFade, 0.0) * vertexColor.a;
}

// ---------- ЛУНА ----------

float3 MoonColor(float i)
{
    if (i < 3.5)
        return i < 0.5 ? float3(0.020, 0.016, 0.055) : i < 1.5 ? float3(0.051, 0.043, 0.118) : i < 2.5 ? float3(0.102, 0.094, 0.216) : float3(0.188, 0.188, 0.357);
    return i < 4.5 ? float3(0.318, 0.341, 0.525) : i < 5.5 ? float3(0.498, 0.553, 0.706) : i < 6.5 ? float3(0.706, 0.773, 0.871) : float3(0.906, 0.949, 0.984);
}

float Crater(float2 p, float2 at, float size)
{
    float q = length(p - at) / size;
    return q < 1.0 ? lerp(-0.22, 0.02, q * q) : 0.20 * saturate(1.0 - (q - 1.0) * 5.0);
}

float4 MoonPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 ap = Art(uv), d = (ap - uAt) / uRadius;
    float bay = Bayer4(ap / 2.0);
    float r = length(d);
    if (r > 1.0)
        return float4(0.0, 0.0, 0.0, 0.0);
    float z = sqrt(saturate(1.0 - r * r));
    float2 p = d * (1.0 + 0.35 * (1.0 - z));

    float sea = Noise(p * 0.21 + float2(0.43, 0.18)).r;
    float rough = Noise(p * 0.9 + float2(0.1, 0.7)).b;
    float tone = 0.46 + 0.40 * (sea - 0.45) + 0.22 * (rough - 0.45);
    tone += Crater(p, float2(-0.34, -0.38), 0.24) + Crater(p, float2(0.42, 0.10), 0.31) + Crater(p, float2(-0.18, 0.46), 0.19)
        + Crater(p, float2(0.16, -0.62), 0.13) + Crater(p, float2(-0.66, 0.12), 0.15) + Crater(p, float2(0.30, 0.66), 0.12) + Crater(p, float2(0.02, -0.08), 0.10);

    // Пока она сбоку, солнце светит ей в край; закрыла — вся тёмная, только каёмка
    float far = length(uMoon.xy);
    float3 toSun = normalize(float3(uMoon.xy / max(far, 0.001), -0.25));
    float day = saturate(dot(float3(d, z), toSun) * 1.5 + 0.22) * (1.0 - uMoon.w);
    float lum = tone * (0.20 + 0.95 * day) * (1.0 - 0.72 * uMoon.w);
    float rim = saturate((r - 0.955) / 0.045);
    lum += rim * (0.16 + 0.55 * uMoon.w);
    float3 col = MoonColor(clamp(floor(saturate(lum) * 8.0 + (bay - 0.45) * 0.8), 0.0, 7.0));

    // Трещины: изнутри рвётся свет. Растут от середины к краю
    float w1 = Noise(d * 0.35 + 0.2).g, w2 = Noise(d * 0.35 + 0.6).r;
    float a = Noise(d * 0.42 + float2(w1, w2) * 0.30 + 0.11).r, b = Noise(d * 0.95 + float2(w2, w1) * 0.22 + 0.57).g;
    float open = saturate(uMoon.z * 1.7 - r * 0.7);
    float crack = min(abs(a - 0.48) / 0.055, abs(b - 0.47) / 0.034);
    float glow = open * 1.5 - crack;
    if (glow > 0.0 && open > 0.02)
        col = glow > 0.62 ? float3(1.0, 0.988, 0.878) : glow > 0.26 ? float3(1.0, 0.80, 0.314) : float3(0.957, 0.439, 0.118);
    else if (open > 0.02)
        col += float3(0.85, 0.28, 0.06) * Steps(saturate(1.0 + glow * 0.55) * open * 0.8, 4.0, bay);
    return float4(saturate(col), 1.0) * uFade * vertexColor.a;
}

// ---------- ЧЁРНАЯ ДЫРА ----------

float3 DiskColor(float v)
{
    return v < 0.2 ? float3(0.29, 0.047, 0.227) : v < 0.36 ? float3(0.541, 0.086, 0.204) : v < 0.52 ? float3(0.847, 0.251, 0.102)
        : v < 0.68 ? float3(1.0, 0.557, 0.157) : v < 0.84 ? float3(1.0, 0.82, 0.42) : float3(1.0, 0.98, 0.90);
}

float4 HolePS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 ap = Art(uv), d0 = (ap - uAt) / uRadius;
    float bay = Bayer4(ap / 2.0);
    float2 d = float2(d0.x * 0.9553 + d0.y * 0.2955, d0.y * 0.9553 - d0.x * 0.2955);      // диск чуть наклонён
    float r = length(d);

    // Плоскость диска: сплющенный круг
    float2 e = float2(d.x, d.y * 5.2);
    float er = length(e);
    float swirl = atan2(e.y, e.x) / Tau;
    float gas = Noise(float2(swirl * 2.0 + uTime * 0.9 / (0.6 + er * 0.35), er * 0.16 - uTime * 0.22)).r * 0.65
        + Noise(float2(swirl * 5.0 + uTime * 1.4 / (0.6 + er * 0.35), er * 0.45 - uTime * 0.35)).b * 0.35;
    float side = 1.0 - 0.42 * d.x / max(er, 0.2);       // край, летящий к нам, ярче
    float plate = saturate((er - 1.25) * 3.0) * saturate((4.3 - er) / 2.6) * (0.30 + 1.15 * gas) * side;

    // Дальняя половина загнута вокруг дыры: кольцо над ней и под ней
    float hs = atan2(d.y, d.x) / Tau;
    float arcGas = Noise(float2(hs * 3.0 + uTime * 0.8, r * 0.5 - uTime * 0.3)).r;
    float arch = saturate((r - 1.06) * 9.0) * saturate((1.95 - r) / 0.75) * (0.35 + 0.95 * arcGas) * side;
    float photon = saturate(1.0 - abs(r - 1.07) / 0.06);

    float v = max(photon * 1.1, arch);
    float front = step(0.0, d.y);
    v = r < 1.0 ? plate * front : max(v, plate);
    float solid = r < 1.02 ? 1.0 : 0.0;
    float level = Steps(saturate(v), 6.0, bay * 0.9);
    float3 col = level > 0.04 ? DiskColor(level) : float3(0.0, 0.0, 0.0);
    float alpha = max(solid, step(0.05, level));
    // Зарево вокруг
    float halo = Steps(0.40 * exp(-max(r - 1.0, 0.0) * 1.15), 8.0, bay) * (1.0 - alpha);
    return float4(col * alpha + float3(0.75, 0.28, 0.20) * halo, alpha) * uFade * vertexColor.a;
}

// ---------- ТУМАННОСТЬ ----------

float4 RemnantPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 ap = Art(uv), d = (ap - uAt) / uRadius;
    float bay = Bayer4(ap / 2.0);
    float r = length(d);
    float2 cell = floor((ap - uCave.xy) / 16.0);
    float2 at = (cell + 0.5) / uCave.zw;
    if (r > 1.35 || min(at.x, at.y) < 0.0 || max(at.x, at.y) > 1.0 || tex2Dlod(uReach, float4(at, 0.0, 0.0)).r > 0.5)
        return float4(0.0, 0.0, 0.0, 0.0);
    float2 drift = float2(uTime * 0.004, -uTime * 0.003);
    float w1 = Noise(d * 0.33 + drift + 0.15).g - 0.5, w2 = Noise(d * 0.33 - drift + 0.65).r - 0.5;
    float2 p = d + float2(w1, w2) * 0.55;
    float shape = length(p * float2(0.92, 1.12));

    // Волокна — гребни шума, вытянутые от середины
    float n1 = Noise(p * 0.55 + float2(0.21, 0.4) + drift).r, n2 = Noise(p * 1.35 + float2(0.7, 0.1) - drift).b, n3 = Noise(p * 2.6 + 0.33).g;
    float web = pow(saturate(1.0 - abs(n1 - 0.5) * 5.5), 2.2) * 0.75 + pow(saturate(1.0 - abs(n2 - 0.45) * 5.0), 2.5) * 0.55;
    float shell = exp(-pow((shape - 0.82) / 0.15, 2.0));
    float inner = saturate(1.0 - shape / 0.86);
    float body = saturate(1.08 - shape);

    float3 col = float3(1.0, 0.30, 0.16) * shell * (0.18 + 1.0 * web);                      // внешние волокна
    col += float3(1.0, 0.66, 0.26) * shell * pow(web, 2.0) * 0.7;
    col += float3(0.20, 0.72, 0.86) * body * web * saturate(n3 * 1.6 - 0.3) * 0.75;           // кислород внутри
    col += float3(0.46, 0.26, 0.98) * inner * (0.22 + 0.5 * n1);                             // синхротронное сияние
    col += float3(1.0, 0.98, 0.92) * (1.0 - uGrow) * exp(-r * r * 5.0) * 0.8;
    col = Steps3(col, 7.0, bay * 0.95);
    float edge = saturate((1.35 - r) * 4.0);
    return float4(saturate(col) * edge * uFade, 0.0) * vertexColor.a;
}

technique Technique1
{
    pass LightPass { PixelShader = compile ps_3_0 LightPS(); }
    pass CrownPass { PixelShader = compile ps_3_0 CrownPS(); }
    pass MoonPass { PixelShader = compile ps_3_0 MoonPS(); }
    pass HolePass { PixelShader = compile ps_3_0 HolePS(); }
    pass RemnantPass { PixelShader = compile ps_3_0 RemnantPS(); }
}
