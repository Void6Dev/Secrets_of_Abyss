// fxc: /Op
// Звери неба (SkyBeast.cs): огромное созвездие во плоти. Зверь собран из частей, каждая — клетка атласа SkyBeasts.png:
// R — расстояние до контура (0.5 — край, ±16 текселей), G — высота, B — светлые линии. Форма считается на месте, поэтому
// часть можно крутить, гнуть и растягивать, а пиксель остаётся ровным — 2 px мира.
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
    float there = Gathered(l) * inside.x * inside.y * step(px.y * 2.0, uCut);
    float heat = saturate(uLook.x), flash = uLook.w;
    float3 cold = float3(0.36, 0.66, 1.0), hot = float3(1.0, 0.60, 0.24);
    float3 tint = lerp(cold, hot, heat);
    float lick = N(float2(l.x / 60.0 + uSeed, l.y / 60.0 - uTime * 0.5));
    float wide = 15.0 + 9.0 * heat + 12.0 * flash;
    float glow = saturate(1.0 + d / (wide * (0.55 + 0.9 * lick)));
    glow *= saturate((d + 15.0 * min(uScale.x, uScale.y)) / 7.0);          // дальше карта расстояний молчит: гаснем раньше её края
    glow = floor(glow * glow * 5.0 + Bayer4(px) * 0.9) / 5.0;
    float edge = step(-4.0 - 2.0 * flash, d);
    float3 white = lerp(float3(0.82, 0.97, 1.0), float3(1.0, 0.95, 0.76), heat);
    float3 col = lerp(tint * glow * (0.42 + 0.30 * flash), white, edge);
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
    float there = Gathered(l) * inside.x * inside.y * step(px.y * 2.0, uCut) * step(0.0, d);
    float heat = saturate(uLook.x), flash = uLook.w;

    // свет сверху: наклон высоты, повёрнутый обратно в мир
    float2 g = float2(Map(cell + float2(1.6, 0.0)).g - Map(cell - float2(1.6, 0.0)).g, (Map(cell + float2(0.0, 1.6)).g - Map(cell - float2(0.0, 1.6)).g) * uTurn.z);
    g = float2(g.x * uTurn.x - g.y * uTurn.y, g.x * uTurn.y + g.y * uTurn.x);
    float lit = 0.36 + g.y * 2.1 - g.x * 0.5 + (m.g - 0.6) * 0.20;

    // туманность течёт внутри, у каждой части своя, но без скачков: берётся по миру части
    float2 p = l * uScale / 2.0;
    float2 bend = float2(N(p / 260.0 + uTime * 0.012 + uSeed), N(p / 260.0 + 0.47 - uTime * 0.010)) - 0.5;
    float neb = N(p / 190.0 + bend * 0.5 + uSeed);
    float fil = N(p / 64.0 + bend * 0.9 + 0.31);
    lit += (neb - 0.5) * 0.42 + (fil - 0.5) * 0.20 + flash * 0.35;
    float t = floor(saturate(lit) * 5.0 + Bayer4(px) * 0.55 - 0.1) / 5.0;

    float3 c0 = float3(0.045, 0.030, 0.150), c1 = float3(0.150, 0.085, 0.380), c2 = float3(0.300, 0.200, 0.720), c3 = float3(0.360, 0.560, 0.980), c4 = float3(0.740, 0.940, 1.000);
    float3 col = t < 0.15 ? c0 : t < 0.35 ? c1 : t < 0.55 ? c2 : t < 0.75 ? c3 : c4;
    // розовое сердце туманности
    float pink = floor(saturate((neb * 0.6 + fil * 0.4 - 0.47) * 4.5) * 3.0 + Bayer4(px) * 0.8) / 3.0;
    col = lerp(col, col * 0.55 + float3(0.62, 0.16, 0.52) * (0.25 + t), pink * 0.75);

    // звёзды внутри: в тени их больше
    float2 q = floor(p);
    float2 c = floor(q / 11.0);
    float h = Hash(c + uSeed * 40.0);
    float2 s = q - c * 11.0 - 1.0 - floor(float2(Hash(c + 3.7), Hash(c + 9.1)) * 8.0);
    float tw = 0.5 + 0.5 * sin(uTime * (1.5 + h * 4.0) + h * 50.0);
    float star = step(h, 0.50) * step(abs(s.x) + abs(s.y), h < 0.10 ? 1.2 : 0.2);
    col = lerp(col, float3(0.90, 0.97, 1.0), star * (0.35 + 0.65 * tw) * (t < 0.55 ? 1.0 : 0.5));

    // линии: по ним бежит свет
    float3 white = lerp(float3(0.78, 0.96, 1.0), float3(1.0, 0.92, 0.70), heat);
    float run = 0.62 + 0.38 * sin((l.x + l.y * 0.4) * 0.075 - uTime * 5.0);
    float ln = floor(saturate(m.b * 1.3 - 0.12) * run * 3.0 + Bayer4(px) * 0.7) / 3.0;
    col = lerp(col, white, saturate(ln));
    // отсвет кромки внутрь
    float rim = floor(saturate(1.0 - d / (9.0 + 12.0 * heat)) * 3.0 + Bayer4(px) * 0.8) / 3.0;
    col += lerp(float3(0.16, 0.36, 0.62), float3(0.80, 0.34, 0.10), heat) * rim * 0.75;
    col = lerp(col, white, flash * 0.5);
    float born = 1.0 - Gathered(l);
    col = lerp(col, white, born * 0.8);
    return float4(saturate(col), 1.0) * there * uLook.z * vertexColor.a;
}

technique SkyBeast
{
    pass RimPass { PixelShader = compile ps_3_0 RimPS(); }
    pass BodyPass { PixelShader = compile ps_3_0 BodyPS(); }
}
