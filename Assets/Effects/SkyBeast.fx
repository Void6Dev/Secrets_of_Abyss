// fxc: /Op
// Звери неба (SkyBeast.cs): огромное созвездие во плоти. Зверь собран из частей, каждая — клетка атласа SkyBeasts.png:
// R — расстояние до контура (0.5 — край, ±16 текселей), G — щели и рёбра (0.5 — ровно), B — светящийся узор; той же клеткой в
// нижней половине атласа: RG — нормаль, B — светлота материала (брюхо, зубы, концы шипов). Форма считается на месте,
// поэтому часть можно крутить, гнуть и растягивать, свет остаётся верным, а пиксель ровным — 2 px мира.
//   RimPass  — кромка и сияние вокруг. Рисуется у всех частей первым, тогда между частями швов нет.
//   BodyPass — тело: объём освещён вратами сверху, внутри ночь с туманностью и звёздами.
// Immediate + AlphaBlend (premultiplied). Без пре-шейдеров: FNA считает их неверно.

sampler uAtlas : register(s0);    // линейно
sampler uNoise : register(s1);    // шум (линейно, повтор)

float2 uSize;      // размер квада, px
float2 uAt;        // ось части от угла квада, px
float4 uCell;      // клетка атласа: x, y, ширина, высота, тексели
float2 uAtlasSize;
float2 uPivot;     // ось внутри клетки, тексели
float4 uTurn;      // cos, sin, отражение по Y (±1), изгиб (тексели на 100 текселей за осью)
float2 uScale;     // px мира на тексель, вдоль и поперёк
float uTime;
float uSeed;
float uAlong;      // где этот ломтик на длинном теле, тексели: туманность и огни текут через стыки
float4 uLook;      // x — жар (0 — спит, голубой; 1 — бьёт, янтарный), y — собран 0..1, z — прозрачность, w — вспышка
float uCut;        // рисовать только выше этой строки квада, px

float Hash(float2 p)
{
    p = p - 289.0 * floor(p / 289.0);
    return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
}

float Bayer2(float2 a) { a = floor(a); return frac(a.x * 0.5 + a.y * a.y * 0.75); }
float Bayer4(float2 a) { return Bayer2(0.5 * a) * 0.25 + Bayer2(a); }
float N(float2 p) { return tex2Dlod(uNoise, float4(p, 0.0, 0.0)).r; }

// Место пикселя внутри части, тексели от оси
float2 Local(float2 px)
{
    float2 d = px * 2.0 + 1.0 - uAt;
    float2 l = float2(d.x * uTurn.x + d.y * uTurn.y, (d.y * uTurn.x - d.x * uTurn.y) * uTurn.z) / uScale;
    float back = min(l.x, 0.0) / 100.0;
    l.y += uTurn.w * back * back;
    return l;
}

float4 Map(float2 cell)
{
    cell = clamp(cell, 1.0, uCell.zw - 1.0);
    return tex2Dlod(uAtlas, float4((uCell.xy + cell) / uAtlasSize, 0.0, 0.0));
}

// Нормаль и светлота — на пол-атласа ниже
float4 Skin(float2 cell)
{
    cell = clamp(cell, 1.0, uCell.zw - 1.0);
    return tex2Dlod(uAtlas, float4((uCell.xy + cell) / uAtlasSize + float2(0.0, 0.5), 0.0, 0.0));
}

// 0..1 — сколько здесь уже собралось: зверь проступает пятнами
float Gathered(float2 l)
{
    float n = N(l / 150.0 + uSeed) * 0.7 + N(l / 47.0 + uSeed * 3.0) * 0.3;
    return saturate((uLook.y * 1.5 - 0.25 - n) * 6.0);
}

float4 RimPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 l = Local(px);
    float2 cell = l + uPivot;
    float2 inside = step(0.0, cell) * step(cell, uCell.zw);
    float d = (Map(cell).r - 0.5) * 32.0 * min(uScale.x, uScale.y);          // px до края, внутри — больше нуля
    float2 w = l + float2(uAlong, 0.0);
    float there = Gathered(w) * inside.x * inside.y * step(px.y * 2.0, uCut);
    float heat = saturate(uLook.x), flash = uLook.w;
    float3 cold = float3(0.36, 0.66, 1.0), hot = float3(1.0, 0.60, 0.24);
    float3 tint = lerp(cold, hot, heat);
    float lick = N(float2(w.x / 60.0 + uSeed, w.y / 60.0 - uTime * 0.5));
    float wide = 15.0 + 9.0 * heat + 12.0 * flash;
    float glow = saturate(1.0 + d / (wide * (0.55 + 0.9 * lick)));
    glow *= saturate((d + 15.0 * min(uScale.x, uScale.y)) / 7.0);          // дальше карта расстояний молчит: гаснем раньше её края
    glow = floor(glow * glow * 5.0 + Bayer4(px) * 0.9) / 5.0;
    // кромка освещена вратами: сверху широкая и белая, снизу — тонкая и в тон, а не ровная обводка
    float2 g = float2(Map(cell + float2(2.0, 0.0)).r - Map(cell - float2(2.0, 0.0)).r, (Map(cell + float2(0.0, 2.0)).r - Map(cell - float2(0.0, 2.0)).r) * uTurn.z);
    g = float2(g.x * uTurn.x - g.y * uTurn.y, g.x * uTurn.y + g.y * uTurn.x);
    float lit = saturate(0.42 + 0.78 * g.y / (length(g) + 0.004) + 0.5 * flash);
    float edge = step(-1.6 - 2.4 * lit - 2.0 * flash, d);
    float3 white = lerp(float3(0.82, 0.97, 1.0), float3(1.0, 0.95, 0.76), heat);
    float3 dusk = lerp(float3(0.20, 0.22, 0.66), float3(0.66, 0.20, 0.30), heat);
    float tone = floor(lit * 3.0 + Bayer4(px) * 0.7) / 3.0;
    float3 line2 = tone < 0.34 ? dusk : tone < 0.67 ? tint : white;
    float3 col = lerp(tint * glow * (0.42 + 0.30 * flash), line2, edge);
    float a = max(edge, glow * 0.12);
    return float4(saturate(col), a) * there * uLook.z * vertexColor.a;
}

float4 BodyPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSize / 2.0);
    float2 l = Local(px);
    float2 cell = l + uPivot;
    float4 m = Map(cell);
    float2 inside = step(0.0, cell) * step(cell, uCell.zw);
    float d = (m.r - 0.5) * 32.0 * min(uScale.x, uScale.y);
    float2 w = l + float2(uAlong, 0.0);
    float there = Gathered(w) * inside.x * inside.y * step(px.y * 2.0, uCut) * step(0.0, d);
    float heat = saturate(uLook.x), flash = uLook.w;

    // свет врат сверху и слабый отсвет круга снизу
    float4 skin = Skin(cell);
    float2 n = (skin.rg * 2.0 - 1.0) * float2(1.0, uTurn.z);
    float up = sqrt(saturate(1.0 - dot(n, n)));
    n = float2(n.x * uTurn.x - n.y * uTurn.y, n.x * uTurn.y + n.y * uTurn.x);
    float pale = floor(saturate((skin.b - 0.25) * 2.2) * 2.0 + 0.5) / 2.0;
    float lit = 0.06 + 0.60 * saturate(dot(float3(n, up), float3(-0.34, -0.80, 0.42))) + 0.13 * saturate(n.y * 0.9 - 0.1) + (m.g - 0.5) * 0.85 + (skin.b - 0.1) * 0.14;

    // туманность течёт внутри, у каждой части своя, но без скачков: берётся по миру части
    float2 p = w * uScale / 2.0;
    float2 bend = float2(N(p / 260.0 + uTime * 0.012 + uSeed), N(p / 260.0 + 0.47 - uTime * 0.010)) - 0.5;
    float neb = N(p / 190.0 + bend * 0.5 + uSeed);
    float fil = N(p / 64.0 + bend * 0.9 + 0.31);
    lit += (neb - 0.5) * 0.20 + flash * 0.20;
    float t = clamp(floor(lit * 7.0 + (Bayer4(px) - 0.47) * 0.32), 0.0, 6.0);

    float3 night = t < 0.5 ? float3(0.035, 0.027, 0.133) : t < 1.5 ? float3(0.102, 0.071, 0.290) : t < 2.5 ? float3(0.204, 0.149, 0.502) : t < 3.5 ? float3(0.329, 0.282, 0.722)
        : t < 4.5 ? float3(0.408, 0.525, 0.886) : t < 5.5 ? float3(0.620, 0.808, 0.980) : float3(0.894, 0.965, 1.000);
    float3 bone = t < 0.5 ? float3(0.094, 0.063, 0.235) : t < 1.5 ? float3(0.227, 0.173, 0.439) : t < 2.5 ? float3(0.408, 0.337, 0.643) : t < 3.5 ? float3(0.588, 0.533, 0.808)
        : t < 4.5 ? float3(0.769, 0.745, 0.925) : t < 5.5 ? float3(0.902, 0.910, 0.980) : float3(1.0, 1.0, 1.0);
    float3 col = lerp(night, bone, pale);
    // розовое сердце туманности — в тени, свету не мешает
    float pink = floor(saturate((neb * 0.6 + fil * 0.4 - 0.47) * 4.5) * 3.0 + Bayer4(px) * 0.5) / 3.0;
    col = lerp(col, col * 0.62 + float3(0.50, 0.13, 0.46) * (0.16 + 0.11 * t), pink * saturate(1.15 - t * 0.24) * (1.0 - 0.6 * pale));

    // звёзды внутри: в тени их больше
    float2 q = floor(p);
    float2 c = floor(q / 11.0);
    float h = Hash(c + uSeed * 40.0);
    float2 s = q - c * 11.0 - 1.0 - floor(float2(Hash(c + 3.7), Hash(c + 9.1)) * 8.0);
    float tw = 0.5 + 0.5 * sin(uTime * (1.5 + h * 4.0) + h * 50.0);
    float star = step(h, 0.50) * step(abs(s.x) + abs(s.y), h < 0.10 ? 1.2 : 0.2);
    col = lerp(col, float3(0.90, 0.97, 1.0), star * (0.35 + 0.65 * tw) * (t < 2.5 ? 1.0 : 0.0));

    // линии: по ним бежит свет
    float3 white = lerp(float3(0.78, 0.96, 1.0), float3(1.0, 0.92, 0.70), heat);
    float run = 0.62 + 0.38 * sin((w.x + w.y * 0.4) * 0.075 - uTime * 5.0);
    float ln = floor(saturate(m.b * 1.35 - 0.12) * run * 4.0 + 0.5) / 4.0;
    col = lerp(col, white, saturate(ln));
    // отсвет кромки внутрь
    float rim = floor(saturate(1.0 - d / (6.0 + 13.0 * heat)) * 3.0 + Bayer4(px) * 0.6) / 3.0 * (0.35 + 0.65 * heat);
    col += lerp(float3(0.16, 0.36, 0.62), float3(0.80, 0.34, 0.10), heat) * rim * 0.75;
    col = lerp(col, white, flash * 0.30);
    float born = 1.0 - Gathered(w);
    col = lerp(col, white, born * 0.8);
    return float4(saturate(col), 1.0) * there * uLook.z * vertexColor.a;
}

technique SkyBeast
{
    pass RimPass { PixelShader = compile ps_3_0 RimPS(); }
    pass BodyPass { PixelShader = compile ps_3_0 BodyPS(); }
}
