// Луч маяка. Один квад от лампы вдоль луча: uv.y = 0..1 вдоль, uv.x = 0..1 поперёк.
// Квад шириной с раструб на дальнем конце, сам конус вырезает шейдер: у лампы он
// сужается до uStartWidth от полной ширины. Форма процедурная, текстура квада не читается.
//
// Внутри луча:
//   - лучи-полосы: шум по углу внутри конуса, поэтому полосы расходятся от лампы вдоль луча,
//     как свет в тумане, и медленно переливаются;
//   - туман: крупные пятна плотности, плывут вдоль луча;
//   - вспышка: светлая полоса бежит от лампы к концу луча — сигнал маяка. При зажигании
//     той же полосой светится фронт выходящего луча.

sampler uImage0 : register(s0); // квад (не используется)
sampler uImage1 : register(s1); // мягкий бесшовный шум (LighthouseBeamRenderer.FogNoise, 128 px, 8 ячеек, wrap)

float uTime;
float uOpacity;
float3 uColor;
float uLength;        // длина луча в пикселях: до первой стены или до предела
float uMaxLength;     // предельная дальность: от неё, а не от uLength, считается затухание
float uStartWidth;    // ширина конуса у лампы, доля от ширины квада
float uSeed;          // свой узор полос у каждой лампы
float uPulse;         // где бежит вспышка, px от лампы; далеко за лучом — вспышки нет
float uPulseWidth;    // полуширина вспышки, px
float uPulseStrength;
float uTailPx;        // на сколько px гаснет конец луча; при зажигании длиннее — фронт мягкий

float4 BeamPS(float2 uv : TEXCOORD0) : COLOR0
{
    float along = uv.y;
    float alongPx = along * uLength;

    // Поперёк: -1..1 внутри конуса, за ним больше 1
    float halfWidth = lerp(uStartWidth, 1.0, along);
    float across = (uv.x * 2.0 - 1.0) / halfWidth;
    float d = abs(across);

    // Мягкий край конуса и плотная середина
    float cone = saturate(1.0 - d);
    cone = cone * cone * (3.0 - 2.0 * cone);
    float core = exp(-d * d * 9.0);

    // Лучи-полосы: шум зависит только от угла внутри конуса и от времени
    float r1 = tex2D(uImage1, float2(across * 0.35 + uSeed, uTime * 0.02)).r;
    float r2 = tex2D(uImage1, float2(across * 0.9 - uSeed * 1.7, 0.5 + uTime * 0.03)).r;
    float rays = 1.0 + 1.1 * (r1 * 0.6 + r2 * 0.4 - 0.5);

    // Туман: крупные пятна в мировом масштабе (8 на полную дальность), медленно плывут от лампы
    float fog = tex2D(uImage1, float2(across * 0.12 + 0.25 + uSeed, alongPx / 3840.0 - uTime * 0.02)).r;
    fog = 1.0 + 0.7 * (fog - 0.5);

    // Ярко у лампы, к пределу дальности сходит на нет. Считается по расстоянию,
    // а не по доле длины: луч, упёршийся в близкую скалу, у скалы ещё яркий
    float falloff = pow(saturate(1.0 - alongPx / uMaxLength), 1.2);
    float headFade = saturate(alongPx / 20.0);
    float tailFade = saturate((uLength - alongPx) / uTailPx);

    float pulseX = (alongPx - uPulse) / uPulseWidth;
    float pulse = 1.0 + uPulseStrength * exp(-pulseX * pulseX);

    float intensity = (cone * 0.55 + core * 0.45) * rays * fog * pulse * falloff * headFade * tailFade;

    // Альфа = 1: аддитивный бленд, чёрное не светится
    return float4(uColor * intensity * uOpacity, 1.0);
}

technique Technique1
{
    pass BeamPass
    {
        PixelShader = compile ps_3_0 BeamPS();
    }
}
