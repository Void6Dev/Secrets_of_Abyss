// Огонь Косы огненной бури (ScytheFireFx.cs), общая палитра с её торнадо (FireTornado.fx):
//   BladePass    — языки растут из силуэта лезвия и сносятся ветром: на зарядке вверх, во взмахе назад;
//   HeatPass     — накал самого лезвия: жар ползёт от древка к кончику, рисунок спрайта сохраняется;
//   SweepPass    — огненный серп взмаха; после удара остаётся висеть и догорает;
//   CrescentPass — летящий серп короткого клика.
//
// Форма — по сетке 2x2 в мировых px, цвет — ступени палитры, без дизеринга и ореолов.
// Квад без поворота, угол на сетке, uPivot — опорная точка внутри него (кроме HeatPass: он рисует сам
// спрайт). Immediate + AlphaBlend (premultiplied), сэмплер точечный.
// fxc: /Op

sampler uImage0 : register(s0); // HeatPass — спрайт косы, остальные не читают
sampler uNoise : register(s1);  // WaveNoise, wrap (SoAVfx.BindNoise)
sampler uSprite : register(s2); // маска лезвия, point clamp

float uOpacity;
float uTime;
float2 uSizePx;   // размер квада, px
float2 uPivot;    // опорная точка от левого верхнего угла квада, px
float2 uRot;      // cos и sin минус поворота
float uSeed;
float4 uA;        // параметры прохода — см. начало каждого
float4 uB;
// Спрайт косы (BladePass, HeatPass)
float uScale;
float uFlip;      // -1 — спрайт отражён по X
float2 uOrigin;   // точка хвата, px спрайта
float2 uTexSize;
float4 uEdge;     // начало лезвия у древка и его кончик, px спрайта
float uFloor;     // сколько px от uPivot вниз до земли под ногами — ниже огня нет (BladePass, SweepPass)

static const float PixelPx = 2.0;
static const float TwoPi = 6.2831853;
static const int Steps = 9;

static const float3 CSoot = float3(58.0, 20.0, 16.0) / 255.0;
static const float3 CMaroon = float3(112.0, 24.0, 10.0) / 255.0;
static const float3 CEmber = float3(176.0, 40.0, 6.0) / 255.0;
static const float3 CRed = float3(232.0, 66.0, 6.0) / 255.0;
static const float3 COrange = float3(254.0, 121.0, 10.0) / 255.0;
static const float3 CGold = float3(255.0, 176.0, 44.0) / 255.0;
static const float3 CYellow = float3(255.0, 221.0, 110.0) / 255.0;
static const float3 CPale = float3(255.0, 246.0, 206.0) / 255.0;

float3 Ramp(float t)
{
    float3 c = CSoot;
    c = lerp(c, CMaroon, step(0.10, t));
    c = lerp(c, CEmber, step(0.22, t));
    c = lerp(c, CRed, step(0.35, t));
    c = lerp(c, COrange, step(0.50, t));
    c = lerp(c, CGold, step(0.66, t));
    c = lerp(c, CYellow, step(0.80, t));
    c = lerp(c, CPale, step(0.92, t));
    return c;
}

float Noise(float x, float y)
{
    return tex2Dlod(uNoise, float4(x, y, 0.0, 0.0)).r;
}

float2 Cell(float2 uv)
{
    return (floor(uv * uSizePx / PixelPx) + 0.5) * PixelPx - uPivot;
}

// Доля пути вдоль лезвия: 0 — у древка, 1 — кончик
float AlongBlade(float2 texel)
{
    float2 axis = uEdge.zw - uEdge.xy;
    return dot(texel - uEdge.xy, axis) / dot(axis, axis);
}

// Лезвие и его зубцы, но не светлые блики на древке под ними
float IsBlade(float2 texel)
{
    return max(step(texel.y, uEdge.y + 12.0), step(uEdge.x + 4.0, texel.x));
}

// Лезвие в точке d (px мира от хвата): x — альфа маски, y — место вдоль лезвия
float2 Blade(float2 d)
{
    float2 l = float2(d.x * uRot.x - d.y * uRot.y, d.x * uRot.y + d.y * uRot.x) / uScale;
    l.x *= uFlip;
    float2 texel = uOrigin + l;
    float2 uv = texel / uTexSize;
    float inside = step(0.0, uv.x) * step(uv.x, 0.999) * step(0.0, uv.y) * step(uv.y, 0.999);
    return float2(tex2Dlod(uSprite, float4(uv, 0.0, 0.0)).a * inside * IsBlade(texel), AlongBlade(texel));
}

// uA: ветер (куда сносит языки, единичный вектор), их длина в px, заряд 0..1
float4 BladePS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = Cell(uv);
    float2 wind = uA.xy;
    float2 side = float2(-wind.y, wind.x);
    float t = uTime + uSeed * 37.0;
    float across = dot(p, side);
    float down = dot(p, wind);

    float heat = 0.0;
    for (int i = 0; i < Steps; i++)
    {
        float k = i / (Steps - 1.0);
        float sway = (Noise(across * 0.004 + i * 0.071 + uSeed, down * 0.0025 - t * 0.20) - 0.5) * 12.0 * k;
        float2 blade = Blade(p - wind * (k * uA.z) + side * sway);
        // Горит только накалённая часть: огонь идёт по лезвию вместе с жаром
        float lit = step(blade.y, uA.w * 1.5 - 0.1);
        heat = max(heat, blade.x * lit * pow(1.0 - k + 0.0001, 0.8));
    }

    float n = Noise(across * 0.0075 + 0.1 + uSeed, (down - t * 38.0) * 0.0024);
    float f = heat * (0.28 + 1.05 * saturate((n - 0.3) * 2.1)) - 0.24;
    float on = step(0.0, f) * step(p.y, uFloor);
    float3 color = Ramp(0.24 + f * (0.75 + 0.35 * uA.w));
    float alpha = lerp(0.85, 1.0, step(0.16, f)) * on * uOpacity;
    return float4(color * alpha, alpha);
}

// uA: заряд 0..1, вспышка 0..1. Рисуется самим спрайтом поверх обычной косы: только пиксели лезвия
float4 HeatPS(float4 tint : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float4 c = tex2D(uImage0, uv);
    float2 texel = floor(uv * uTexSize / PixelPx) * PixelPx + 1.0;
    float blade = step(0.6, c.r) * step(0.5, c.a) * IsBlade(texel);
    float u = AlongBlade(texel);
    float front = uA.x * 1.5 - 0.1;               // докуда дошёл жар
    float behind = front - u;
    float hot = smoothstep(-0.05, 0.6, behind);
    float edge = step(0.0, behind) * step(behind, 0.10) * step(uA.x, 0.98) * step(0.02, uA.x);

    // Свет спрайта раскладывается по той же палитре и сдвигается к белому накалу
    float lum = dot(c.rgb, float3(0.45, 0.45, 0.10));
    float pulse = 0.05 * sin(uTime * 4.0 - u * 7.0) * uA.x;
    float t = lum * 0.86 + hot * 0.10 - 0.03 + pulse + 0.35 * uA.y;
    t = max(t, edge * 0.95);
    float glow = saturate(0.25 + hot + edge + uA.y);
    float3 color = lerp(c.rgb * tint.rgb, Ramp(t), glow);
    float alpha = blade * c.a * uOpacity;
    return float4(color * alpha, alpha);
}

// uA: угол кончика от вертикали по ходу удара, длина серпа в рад, догорание 0..1, заряд 0..1
// uB: радиус кончика, толщина, высота языков наружу, сторона удара ±1
float4 SweepPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = Cell(uv);
    float burn = uA.z;
    float above = step(p.y, uFloor);
    // Догорая, огонь поднимается
    p.y += burn * 14.0;
    float r = length(p);
    float ang = atan2(p.x * uB.w, -p.y);
    float behind = frac((uA.x - ang) / TwoPi) * TwoPi;
    float u = behind / max(uA.y, 0.01);           // 0 — у кончика лезвия, 1 — хвост
    float arc = behind * uB.x;                    // px вдоль дуги
    float out_ = r - uB.x;                        // наружу от следа кончика

    // Струи вдоль дуги: шум вытянут по ходу и сносится к хвосту
    float flow = arc * 0.0021 - uTime * 0.55 + uSeed;
    float n = Noise(flow, r * 0.0095 + uSeed);
    float n2 = Noise(flow * 2.1 + 0.4, r * 0.017 - behind * 0.05 + uSeed);
    float streak = n * 0.6 + n2 * 0.4;

    float open = smoothstep(0.0, 0.10, u);
    float close = pow(saturate(1.0 - u), 0.45);
    float body = uB.y * open * close;
    // Языки наружу срываются назад: чем дальше от следа, тем позже вдоль дуги
    float lean = Noise((arc - out_ * 1.8) * 0.0060 + uSeed, uTime * 0.35 + uSeed);
    float tongue = uB.z * open * saturate(close * 1.2) * saturate((lean - 0.36) * 2.6);

    float inward = saturate(-out_ / max(body, 1.0));
    float outward = saturate(out_ / max(tongue, 1.0));
    float on = above * step(u, 1.0) * step(-body, out_) * step(out_, tongue + 1.0);

    float heat = 1.0 - 0.62 * pow(inward, 0.8) - 0.55 * outward;
    heat *= 1.0 - 0.42 * u;
    // Раскалённая кромка по следу лезвия держится дольше тела; струи — кольцами вдоль дуги
    heat += 0.22 * step(-7.0, out_) * step(out_, 0.0) * (1.0 - 0.6 * u);
    heat += (streak - 0.55) * 1.15;
    heat *= lerp(0.74, 1.0, uA.w);
    heat -= burn * 0.40;

    // Хвост и изнанка рвутся на струи
    float tear = (streak - 0.32) * 1.7 - 0.42 * u * u - 0.50 * inward * inward - 1.30 * burn + 0.48;
    on *= step(0.0, tear);
    float alpha = lerp(0.82, 1.0, step(0.24, heat)) * on * uOpacity;
    return float4(Ramp(heat) * alpha, alpha);
}

// Локальная ось X — по полёту. uA: радиус серпа, толщина в вершине, длина хвоста языков, догорание 0..1
float4 CrescentPS(float2 uv : TEXCOORD0) : COLOR0
{
    float2 d = Cell(uv);
    float2 p = float2(d.x * uRot.x - d.y * uRot.y, d.x * uRot.y + d.y * uRot.x);
    float R = uA.x;
    // Центр внешней дуги позади снаряда на полрадиуса — как у зоны частиц
    float2 q = p + float2(R * 0.5, 0.0);
    float r = length(q);
    float y = p.y / R;
    float horn = saturate(1.0 - y * y);           // 1 — вершина, 0 — рога
    float lead = sqrt(max(R * R - q.y * q.y, 0.0)) - q.x; // px от передней кромки назад вдоль полёта
    float thick = uA.y * horn * (1.0 - 0.6 * uA.w);

    float n = Noise(p.y * 0.0085 + uSeed, p.x * 0.0026 + uTime * 0.75);
    float n2 = Noise(p.y * 0.018 + uSeed + 0.5, p.x * 0.006 + uTime * 1.3);
    float tail = thick + uA.z * pow(horn, 0.6) * saturate((n * 0.65 + n2 * 0.35 - 0.36) * 2.5) * (1.0 - 0.5 * uA.w);

    float on = step(abs(y), 0.985) * step(0.0, lead) * step(lead, tail);
    float blade = saturate(1.0 - lead / max(thick, 1.0));
    float flame = saturate(1.0 - (lead - thick) / max(tail - thick, 1.0));
    float heat = lerp(0.62 * flame, 0.58 + 0.5 * blade, step(lead, thick));
    heat *= 0.72 + 0.28 * horn;
    heat += (n2 - 0.55) * 0.22 * step(4.0, lead) - uA.w * 0.45;
    on *= step(uA.w * 0.9, n * 0.8 + 0.25 * horn + 0.05);
    float alpha = lerp(0.85, 1.0, step(0.24, heat)) * on * uOpacity;
    return float4(Ramp(heat) * alpha, alpha);
}

technique Technique1
{
    pass BladePass { PixelShader = compile ps_3_0 BladePS(); }
    pass HeatPass { PixelShader = compile ps_3_0 HeatPS(); }
    pass SweepPass { PixelShader = compile ps_3_0 SweepPS(); }
    pass CrescentPass { PixelShader = compile ps_3_0 CrescentPS(); }
}
