// Красная вода кровавой луны: удар причальной сваи (MooringPostClub) и волна старосты (ElderWave).
//   • CrownPass — всплеск от удара о землю: столб воды раскалывается на два гребня с загнутой
//                 губой, они расходятся, рвутся на струи и оседают;
// Палитра снята со спрайта ElderWave, чтобы всплеск и волна были одной водой.
// Сетка 2 px, без дизеринга и ореолов. Immediate + AlphaBlend (premultiplied), сэмплер точечный.

sampler uImage0 : register(s0); // текстура квада не читается
float uOpacity;
float uProgress;        // CrownPass: 0..1 жизнь
float3 uColor;          // свет мира в точке эффекта
float2 uSizePx;         // размер квада в мировых px
float uSeed;
float uDir;             // наклон -1..1, 0 — гребни равны
float uClear;           // 1 — та же вода, но чистая, бирюзовая (всплытие с Тёплым осколком)
float2 uSpan;           // CrownPass: какую полосу всплеска рисует квад, uv.x от и до

static const float PixelPx = 2.0;

static const float3 Foam = float3(1.000, 0.715, 0.600);
static const float3 Light = float3(0.878, 0.360, 0.305);
static const float3 Body = float3(0.694, 0.172, 0.212);
static const float3 Dark = float3(0.430, 0.086, 0.165);
static const float3 Deep = float3(0.170, 0.036, 0.110);

float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    p *= p + p;
    return frac(p);
}

float Noise(float x, float s)
{
    float i = floor(x);
    float f = x - i;
    f = f * f * (3.0 - 2.0 * f);
    return lerp(Hash11(i + s), Hash11(i + 1.0 + s), f);
}

float4 CrownPS(float2 uv : TEXCOORD0) : COLOR0
{
    uv.x = lerp(uSpan.x, uSpan.y, uv.x);
    float2 cells = max(uSizePx / PixelPx, 1.0);
    float2 p = (floor(uv * cells) + 0.5) * PixelPx;
    float W = uSizePx.x;
    float H = uSizePx.y;
    float x = p.x - W * 0.5;
    float up = H - p.y;
    float t = saturate(uProgress);

    // Половины живут отдельно: у каждой своя высота и свой рваный край
    float side = x >= 0.0 ? 1.0 : -1.0;
    float s = abs(x);
    float seed = uSeed + side * 5.3;
    float weak = side * uDir < 0.0 ? 1.0 - 0.55 * abs(uDir) : 1.0;

    float spread = 1.0 - pow(1.0 - t, 2.2);
    float grow = 1.0 - saturate(t / 0.16);
    grow = 1.0 - grow * grow;
    float fall = smoothstep(0.38, 1.0, t);
    float own = smoothstep(0.0, 16.0, s);       // у середины половины сходятся: без шва
    float crest = H * 0.72 * grow * pow(saturate(1.0 - fall), 1.1) * (0.84 + 0.3 * lerp(0.5, Hash11(seed * 3.1), own));
    crest *= lerp(lerp(1.0, 1.0 - 0.275 * abs(uDir), abs(uDir)), weak, own);
    float c = W * 0.33 * spread * weak;

    // Гребень загибается наружу: чем выше, тем сильнее снесён
    float v = up / H;
    float xs = s - W * 0.17 * smoothstep(0.0, 0.45, t) * v * v * 2.6;
    float front = step(c, xs);
    float w1 = W * (0.075 - 0.015 * t);         // крутой фронт
    float w2 = W * (0.10 + 0.16 * spread);      // пологая спина
    float z = front > 0.5 ? (xs - c) / w1 : (c - xs) / w2;
    float profile = exp(-pow(abs(z), 2.6) * lerp(1.1, 1.0, front));
    float ragged = lerp(0.5, Noise(xs / 13.0, seed) * 0.6 + Noise(xs / 5.5, seed + 9.0) * 0.4, own);
    float h = crest * profile * (0.74 + 0.5 * ragged);
    float depth = h - up;
    float body = step(0.0, depth) * step(0.5, h);

    // Вода уходит: спина рвётся на отдельные струи
    float gap = Noise(xs / 4.0 + 1.7, seed + 3.0);
    body *= 1.0 - step(gap, smoothstep(0.45, 1.0, t) * 0.75) * step(xs, c - 4.0) * step(3.0, up);

    // Тон: пена по краю, тело, тёмные и светлые струи вдоль изгиба, тень под губой
    float strand = Noise(xs / 2.7 + v * 1.5, seed + 21.0);
    float low = step(h * 0.55, depth);
    float isDark = step(strand, 0.33);
    float3 color = lerp(Body, Dark, saturate(low + step(c + w1 * 0.2, xs)));
    color = lerp(color, Dark, isDark * step(7.0, depth));
    color = lerp(color, Deep, isDark * step(h * 0.5, depth) * step(7.0, depth));
    color = lerp(color, Light, step(0.72, strand) * step(4.0, depth) * step(depth, h * 0.8) * step(xs, c + w1 * 0.3));
    color = lerp(color, Light, step(depth, 7.0));
    color = lerp(color, Foam, step(depth, 3.6));

    color = lerp(color, float3(color.b * 1.05, color.r * 0.82, color.r * 0.98), uClear);

    float alpha = body * uOpacity;
    return float4(color * uColor * alpha, alpha);
}

technique Technique1
{
    pass CrownPass
    {
        PixelShader = compile ps_3_0 CrownPS();
    }
}
