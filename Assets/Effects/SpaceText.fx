// fxc: /Op
// Космический текст (Common/Graphics/SpaceText.cs): буквы — окно в тот же космос, что внутри Карманной
// пустоты (PocketSpace.fx: та же палитра и сетка арт-пикселя 2 px). Тон течёт по слову, наискосок бежит
// блик, внутри букв мерцают звёзды. Слои стоят на экране с параллаксом: подсказка едет за мышью, а
// космос за буквами отстаёт.
//   RimPass  — обводка: тёмная, с отсветом перелива.
//   FillPass — сами буквы.
// Файл отдельный от PocketSpace.fx не зря: здесь нужен вершинный шейдер (место буквы на экране), а
// проходам без своего SpriteBatch оставил бы чужой (см. DeepBeastMesh.fx).

sampler uImage0 : register(s0);   // страница шрифта
sampler uNoise : register(s1);    // SwampNoise (линейно, по кругу)

float4x4 uMatrix;
float2 uOrigin;     // начало строки, px интерфейса
float uTime;

static const float ArtPx = 2.0;

void TextVS(inout float4 color : COLOR0, inout float2 uv : TEXCOORD0, inout float4 position : POSITION0,
    out float2 at : TEXCOORD1)
{
    at = position.xy - uOrigin;
    position = mul(float4(position.xy, 0.0, 1.0), uMatrix);
}

float Hash(float2 p)
{
    p = p - 289.0 * floor(p / 289.0);
    return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
}

// Перелив: фиалка → бирюза → розовый → синий и снова фиалка
float3 Iris(float t)
{
    float3 c0 = float3(0.56, 0.34, 1.00);
    float3 c1 = float3(0.28, 0.72, 1.00);
    float3 c2 = float3(0.98, 0.46, 0.88);
    float3 c3 = float3(0.36, 0.42, 1.00);
    float s = frac(t) * 4.0;
    float f = frac(s);
    f = f * f * (3.0 - 2.0 * f);
    float3 a = s < 1.0 ? c0 : s < 2.0 ? c1 : s < 3.0 ? c2 : c3;
    float3 b = s < 1.0 ? c1 : s < 2.0 ? c2 : s < 3.0 ? c3 : c0;
    return lerp(a, b, f);
}

// Арт-пиксель слоя: k = 1 — приклеен к буквам, 0 — стоит на экране
float2 Layer(float2 at, float k)
{
    return floor(at / ArtPx) + floor(uOrigin * (1.0 - k) / ArtPx);
}

float Stars(float2 q, float cell, float chance, float seed)
{
    float2 c = floor(q / cell);
    float h = Hash(c + seed);
    float2 spot = c * cell + 1.0 + floor(float2(Hash(c + seed + 7.1), Hash(c + seed + 13.7)) * (cell - 2.0));
    float2 d = abs(q - spot);
    float twinkle = 0.5 + 0.5 * sin(uTime * (1.2 + h * 4.0) + h * 40.0);
    float core = step(d.x + d.y, 0.5);
    float arm = step(d.x + d.y, 1.5) - core;    // у крупных звёзд в пике вспыхивают лучи
    return step(h, chance) * (core * (0.25 + 0.75 * twinkle)
        + arm * step(h, chance * 0.4) * saturate(twinkle * 2.5 - 1.6) * 0.7);
}

float Hue(float2 q)
{
    return q.x * 0.011 + q.y * 0.02 - uTime * 0.16;
}

float4 RimPS(float4 color : COLOR0, float2 uv : TEXCOORD0, float2 at : TEXCOORD1) : COLOR0
{
    float3 rim = float3(0.035, 0.015, 0.09) + Iris(Hue(Layer(at, 1.0))) * 0.10;
    return float4(rim, 1.0) * tex2D(uImage0, uv).a * color.a;
}

float4 FillPS(float4 color : COLOR0, float2 uv : TEXCOORD0, float2 at : TEXCOORD1) : COLOR0
{
    float2 own = Layer(at, 1.0);
    float2 q = Layer(at, 0.4);
    float2 drift = float2(uTime * 0.012, uTime * -0.008);
    float n = tex2D(uNoise, q / 60.0 + drift).r;
    float warp = tex2D(uNoise, q / 95.0 - drift + float2(0.53, 0.11)).g;
    float hue = Hue(own) + n * 0.7 + warp * 0.4;

    float cloud = floor(saturate((n - 0.22) * 2.4) * 4.0 + 0.5) / 4.0;
    float3 iris = Iris(hue);
    float3 col = lerp(float3(0.44, 0.30, 0.90), iris, 0.40 + 0.60 * cloud);

    float wave = sin((own.x * 0.8 - own.y * 0.9) / 11.0 - uTime * 2.2 + n * 2.0);
    float sheen = pow(saturate(wave), 6.0);
    col = lerp(col, Iris(hue + 0.3) * 0.85 + 0.2, sheen * 0.55);

    float star = Stars(Layer(at, 0.55), 4.0, 0.70, 1.3) + Stars(Layer(at, 0.75), 6.0, 0.85, 5.7);
    col = lerp(col, float3(1.0, 0.98, 1.0), saturate(star));
    return float4(saturate(col), 1.0) * tex2D(uImage0, uv).a * color.a;
}

technique Technique1
{
    pass RimPass
    {
        VertexShader = compile vs_3_0 TextVS();
        PixelShader = compile ps_3_0 RimPS();
    }
    pass FillPass
    {
        VertexShader = compile vs_3_0 TextVS();
        PixelShader = compile ps_3_0 FillPS();
    }
}
