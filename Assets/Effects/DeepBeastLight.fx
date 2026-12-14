// Свет из глаз чудовища (DeepBeast.Light.cs). Геометрия — веер лучей, уже обрезанный блоками;
// здесь рисунок: ровная граница, по которой видно, где кончается смерть, и взвесь в луче.
// Складывается с миром (альфа 0). Всё по сетке арт-пикселя мира

float4x4 uMatrix;
sampler uNoise : register(s1);  // тайловый шум, wrap

float2 uGaze;       // куда смотрит, единичный
float uHalf;        // половина угла, рад
float uLength;      // px мира
float2 uEyeGrid;    // остаток положения глаза по сетке 2 px
float2 uEyeNoise;   // и по периоду шума
float uTime;
float3 uColor;
float uGain;

struct VertexOutput
{
    float4 Position : POSITION0;
    float2 Offset : TEXCOORD0;
};

VertexOutput LightVS(float4 position : POSITION0, float2 offset : TEXCOORD0)
{
    VertexOutput output;
    output.Position = mul(float4(position.xy, 0.0, 1.0), uMatrix);
    output.Offset = offset;
    return output;
}

float4 LightPS(VertexOutput input) : COLOR0
{
    float2 d = floor((input.Offset + uEyeGrid) / 2.0) * 2.0 + 1.0 - uEyeGrid;
    float r = length(d) + 0.001;
    float along = saturate(r / uLength);
    float off = atan2(uGaze.x * d.y - uGaze.y * d.x, dot(uGaze, d));
    float edge = (uHalf - abs(off)) * r;                // px до края конуса
    float tip = (1.0 - along) * uLength;                // px до его конца

    // Взвесь: крупные клубы и мелкие пылинки, ползут в разные стороны
    float2 world = uEyeNoise + d;
    float cloud = tex2Dlod(uNoise, float4(world / 420.0 + float2(uTime * 0.021, -uTime * 0.013), 0.0, 0.0)).r * 0.6
                + tex2Dlod(uNoise, float4(world / 170.0 - float2(uTime * 0.034, uTime * 0.009), 0.0, 0.0)).r * 0.4;
    float speck = smoothstep(0.80, 0.90, tex2Dlod(uNoise, float4(world / 60.0 + float2(uTime * 0.05, uTime * 0.02), 0.0, 0.0)).r);

    float fill = lerp(0.34, 0.13, along) * (0.55 + 0.9 * cloud) + 0.16 * speck * (1.0 - along);
    // Сердцевина ярче краёв, по границе — тонкая светлая кромка
    fill *= 0.75 + 0.45 * saturate(1.0 - abs(off) / uHalf);
    float rim = (1.0 - smoothstep(1.0, 5.0, edge)) * lerp(0.30, 0.14, along)
              + (1.0 - smoothstep(1.0, 6.0, tip)) * 0.14;
    float inside = step(0.0, edge) * step(0.0, tip);
    float near = 1.0 + 0.9 * exp(-r / 46.0);
    return float4(uColor * ((fill + rim) * near * inside * uGain), 0.0);
}

technique Technique1
{
    pass LightPass
    {
        VertexShader = compile vs_3_0 LightVS();
        PixelShader = compile ps_3_0 LightPS();
    }
}
