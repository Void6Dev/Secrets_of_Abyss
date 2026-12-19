// fxc: /Op
// Украденное солнце Пустотного скитальца (StolenSun.cs). Те же формулы, палитра и дизеринг, которыми нарисован
// спрайт StolenSun.png: при uTime = 0 и uRadius = 132 картинка совпадает с его первым кадром. Здесь узор кипит
// непрерывно, шар вращается, языки короны растут наружу, а сетка арт-пикселя (2 px) цела при любом размере.
// Рисовать в Immediate + AlphaBlend (premultiplied). Без пре-шейдеров: FNA считает их неверно.

sampler uImage0 : register(s0);
sampler uNoise : register(s1);    // SwampNoise (линейно, повтор)

float uSide;       // сторона квада, арт-пиксели, чётная
float uRadius;     // радиус диска, арт-пиксели
float uTime;       // с; идёт шагами — как кадры пиксель-арта
float uReach;      // длина языков: 1 — как на спрайте
float uHeat;       // 0..1 — накал перед вспышкой: диск белеет, пятна выгорают
float uTwist;      // закрутка короны, рад на радиус: солнце сжимается в точку
float uGiant;      // 0..1 — красный гигант: остывает, зёрна крупнее, корона ниже; 0 — обычное солнце
float uFade;

float Bayer2(float2 a) { a = floor(a); return frac(a.x * 0.5 + a.y * a.y * 0.75); }
float Bayer4(float2 a) { return Bayer2(0.5 * a) * 0.25 + Bayer2(a); }

float4 Noise(float2 p) { return tex2Dlod(uNoise, float4(p, 0.0, 0.0)); }

// Растянуть шум на 0..1: границы — 2-й и 98-й процентили узора
float Level(float v, float lo, float hi) { return saturate((v - lo) / (hi - lo)); }

float3 BodyColor(float i)
{
    if (i < 4.5)
        return i < 0.5 ? float3(0.227, 0.039, 0.141) : i < 1.5 ? float3(0.431, 0.063, 0.141) : i < 2.5 ? float3(0.659, 0.125, 0.110)
            : i < 3.5 ? float3(0.847, 0.251, 0.102) : float3(0.957, 0.439, 0.118);
    return i < 5.5 ? float3(1.0, 0.627, 0.188) : i < 6.5 ? float3(1.0, 0.800, 0.314) : i < 7.5 ? float3(1.0, 0.925, 0.565) : float3(1.0, 0.988, 0.878);
}

float3 CoronaColor(float i)
{
    if (i < 2.5)
        return i < 0.5 ? float3(0.290, 0.047, 0.227) : i < 1.5 ? float3(0.541, 0.086, 0.204) : float3(0.800, 0.204, 0.125);
    return i < 3.5 ? float3(0.957, 0.455, 0.141) : i < 4.5 ? float3(1.0, 0.722, 0.267) : float3(1.0, 0.941, 0.659);
}

float4 SunPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 px = floor(uv * uSide) - uSide * 0.5;        // от середины: дизеринг не ползёт, когда квад растёт
    float2 d = (px + 0.5) * (132.0 / uRadius);          // в размерах спрайта
    float r = length(d);
    float dither = Bayer4(px + 512.0);
    float turn = uTime * 0.9;
    float2 o = 0.035 * float2(cos(turn), sin(turn));
    float4 result = 0.0;

    if (r <= 132.0)
    {
        // сфера: узор к краю сжимается
        float q = min(r / 132.0, 0.999);
        float bulge = asin(q) / max(q, 0.001) * 0.72;
        float2 p = d * bulge / 150.0 * (1.0 - 0.45 * uGiant) + float2(0.37 + uTime * 0.050, 0.71);
        float w1 = Noise(p * 0.9 + float2(0.2 + o.x, 0.6 + o.y)).g - 0.5;
        float w2 = Noise(p * 0.9 + float2(0.6 - o.y, 0.1 + o.x)).g - 0.5;
        float big = Level(Noise(p * 1.1 + float2(w1 * 0.55 + o.x * 0.6, w2 * 0.55 - o.y * 0.6)).r, 0.104, 0.898);
        float fine = Level(Noise(p * 3.1 + float2(w2 * 0.9 - o.x, w1 * 0.9 + o.y)).b, 0.102, 0.762);
        float cell = Level(Noise(p * 5.5 + float2(w1 * 0.6, w2 * 0.6 + o.x)).r, 0.095, 0.900);

        // жилы — яркие гребни между потоками, пятна — тёмные провалы
        float mu = sqrt(saturate(1.0 - q * q));
        float vein = pow(saturate(1.0 - abs(big - 0.52) * 7.0), 1.4);
        float lum = 0.30 + 0.50 * pow(mu, 0.65) + 0.20 * (fine - 0.5) + 0.18 * (cell - 0.5) + 0.30 * vein * pow(mu, 0.4) + 0.20 * (big - 0.5);
        lum -= saturate((0.17 - big) * 7.0) * 0.50 * (0.5 + 0.5 * mu) * (1.0 - 0.7 * uHeat);
        float core = r / 66.0;
        lum += 0.34 * exp(-core * core) * (1.0 - 0.75 * uGiant);
        lum -= 0.20 * uGiant;
        lum += 0.10 * saturate((q - 0.93) / 0.07);      // тонкий горящий край
        lum += 0.42 * uHeat;
        float soft = 0.62 - 0.5 * saturate(lum - 0.62) / 0.38;
        result = float4(BodyColor(clamp(floor(saturate(lum) * 8.2 + (dither - 0.45) * soft), 0.0, 8.0)), 1.0);
    }
    else
    {
        // корона: языки наружу, длина и изгиб — по шуму вдоль края
        float out1 = r - 132.0;
        float angle = atan2(d.y, d.x);
        float u = (angle + out1 * 0.006 / uReach * sin(angle * 3.0 + turn) + out1 / 132.0 * uTwist) / 6.2831853 + uTime * 0.004;
        float grow = uTime * 0.05;
        float tongue = 0.5 * Noise(float2(u * 3.0 + 0.1, 0.13 + o.x * 1.6 + grow)).r
            + 0.3 * Noise(float2(u * 7.0 + 0.4, 0.57 + o.y * 1.6 + grow * 1.4)).r
            + 0.2 * Noise(float2(u * 17.0 + 0.2, 0.31 - o.x * 2.0 - grow * 1.8)).b;
        tongue = Level(tongue, 0.261, 0.640);
        float flow = Level(Noise(float2(u * 6.0 + 0.3, out1 / (90.0 * uReach) + o.x * 2.5 + 0.2 - uTime * 0.45)).r, 0.108, 0.899);
        float reach = (8.0 + 58.0 * pow(tongue, 1.9)) * uReach * (1.0 - 0.45 * uGiant);
        float c = saturate(1.06 - out1 / reach) * (0.50 + 0.62 * flow);
        float level = floor(saturate(c) * 6.0 + (dither - 0.5) * 0.9);
        if (level >= 1.0)
            result = float4(CoronaColor(min(level - 1.0 + floor(uHeat * 1.6) * step(1.5, level), 5.0)), 1.0);
    }
    return result * uFade * vertexColor.a;
}

technique StolenSun
{
    pass SunPass { PixelShader = compile ps_3_0 SunPS(); }
}
