// Эффекты поставленных реликвий боссов (Tiles/Trophies).
//   TidePass — кольцо воды вокруг Короля-краба (KingCrabRelic.cs): лента с пенным гребнем бежит по
//              эллипсу. Рисуется дважды: дальняя половина до статуи, ближняя после (uFront);
//   TollPass — круг от удара колокола за старостой (DrownedElderRelic.cs).
// Сетка 2 px от середины квада, без дизеринга и ореолов. Immediate + AlphaBlend (premultiplied).

sampler uImage0 : register(s0);     // квад, не читается
float uOpacity;
float uSpin;            // рад, полный круг за цикл реликвии: все скорости — целые, на стыке не дёргается
float2 uSizePx;         // размер квада, px
float3 uRing;           // TidePass: радиусы эллипса и высота воды; TollPass: радиус, толщина (арт-пиксели)
float uFront;           // 1 — ближняя половина, -1 — дальняя
float3 uLight;          // свет мира

static const float ArtPx = 2.0;

static const float3 Foam  = float3(0.88, 0.97, 1.00);
static const float3 Light = float3(0.45, 0.82, 0.90);
static const float3 Body  = float3(0.13, 0.54, 0.70);
static const float3 Dark  = float3(0.07, 0.36, 0.54);
static const float3 Deep  = float3(0.04, 0.22, 0.38);

float4 TidePS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = floor(uv * uSizePx / ArtPx) + 0.5 - uSizePx * 0.5 / ArtPx;
    float x = p.x / uRing.x;
    float s = sqrt(saturate(1.0 - x * x));
    float ang = acos(clamp(x, -1.0, 1.0)) * uFront;

    float swell = 0.62 + 0.28 * sin(ang * 3.0 - uSpin * 7.0) + 0.14 * sin(ang * 5.0 + uSpin * 4.0);
    float h = uRing.z * swell * (uFront > 0.0 ? 1.0 : 0.85);
    float up = uFront * uRing.y * s - p.y;          // над нижней кромкой ленты
    float depth = h - up;
    float on = step(abs(x), 0.999) * step(0.0, up) * step(0.0, depth);

    float strand = sin(ang * 9.0 - uSpin * 16.0 + up * 0.9) + 0.6 * sin(ang * 14.0 - uSpin * 23.0 - up * 0.5);
    float3 col = strand < -0.75 ? Dark : strand > 0.95 ? Light : Body;
    col = up < 1.0 ? Deep : col;
    col = depth < 2.2 ? Light : col;
    float torn = sin(ang * 17.0 - uSpin * 19.0) * sin(ang * 11.0 + uSpin * 9.0);
    float foam = step(depth, 1.05 + step(0.35, torn) * 1.2);
    col = foam > 0.5 ? Foam : col;
    col *= uFront > 0.0 ? 1.0 : 0.72;               // дальняя половина в тени

    float alpha = on * (foam > 0.5 ? 0.95 : 0.80) * uOpacity;
    return float4(col * uLight * alpha, alpha) * vertexColor.a;
}

float4 TollPS(float4 vertexColor : COLOR0, float2 uv : TEXCOORD0) : COLOR0
{
    float2 p = floor(uv * uSizePx / ArtPx) + 0.5 - uSizePx * 0.5 / ArtPx;
    float ang = atan2(p.y, p.x);
    // К концу круг рвётся на дуги
    float off = length(p) - uRing.x;
    float torn = 0.5 + 0.5 * sin(ang * 6.0 + 1.3) * sin(ang * 5.0 - 0.4);
    float whole = step(1.0 - uOpacity, torn + 0.35);
    float core = step(abs(off), uRing.y * 0.5);
    float edge = step(abs(off), uRing.y * 0.5 + 1.0) * (1.0 - core);
    float3 col = core > 0.5 ? float3(1.0, 0.62, 0.40) : float3(0.86, 0.17, 0.18);
    float alpha = (core + edge * 0.7) * whole * uOpacity;
    return float4(col * alpha, alpha * 0.6) * vertexColor.a;
}

technique Technique1
{
    pass TidePass
    {
        PixelShader = compile ps_3_0 TidePS();
    }
    pass TollPass
    {
        PixelShader = compile ps_3_0 TollPS();
    }
}
