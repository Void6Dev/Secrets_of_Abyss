// Чудовище в толще воды, сетка (DeepBeast.Model.cs): тело, гребень, ласты треугольниками в цель
// вполразмера кадра (пиксель цели = арт-пиксель), с буфером глубины — ближнее закрывает дальнее.
// Цвета здесь нет, только величины: R — тон 0..1, G — материал (строка DeepBeastPalette.png),
// B — огни на боку, A — насколько видно сквозь толщу. Цвет из них делает DeepBeast.fx.
// Целей две: толща за миром и, когда оно бросается, слой поверх мира (uFront = 1) — в нём только
// то, что вышло к самому игроку. Голова — спрайт, она отдельно.
// Файлы раздельные не зря: SpriteBatch даёт проходу без вершинного шейдера тот, что последним
// применялся у этого же эффекта, — с MeshVS в общем файле картинка выходила вдвое крупнее

float4x4 uMatrix;
float uFront;                   // 0 — толща, 1 — слой поверх мира
sampler uNoise : register(s1);  // тайловый шум, wrap
sampler uSkin : register(s2);   // развёртка кожи: R, G — наклон рельефа, B — тон

static const float BodyLength = 2600.0;                         // DeepBeast.BodyLength
static const float3 Light = float3(-0.270, -0.850, -0.452);     // с поверхности, чуть сбоку и от зрителя
static const float Relief = 1.30;
static const float Materials = 8.0;     // строк в палитре
static const float Skin = 0.0, Belly = 1.0, Bone = 2.0, Web = 3.0, Shell = 5.0;
static const float BellyEdge = 0.752;   // где на развёртке кончается бок

struct VertexInput
{
    float3 Position : POSITION0;
    float3 Normal : NORMAL0;        // на экране: x вправо, y вниз, z от зрителя
    float3 Tangent : TANGENT0;      // вдоль тела к хвосту
    float4 A : TEXCOORD0;           // вдоль; поперёк; полуширина, px цели; сторона тела
    float4 B : TEXCOORD1;           // видимость; вид; материал; тон или усиление
    float Front : TEXCOORD2;        // насколько вышло поверх мира
};

struct VertexOutput
{
    float4 Position : POSITION0;
    float3 Normal : TEXCOORD0;
    float3 Tangent : TEXCOORD1;
    float4 A : TEXCOORD2;
    float4 B : TEXCOORD3;
};

VertexOutput MeshVS(VertexInput input)
{
    VertexOutput output;
    output.Position = mul(float4(input.Position, 1.0), uMatrix);
    output.Normal = input.Normal;
    output.Tangent = input.Tangent;
    output.A = input.A;
    output.B = input.B;
    output.B.x = lerp(input.B.x, input.Front, uFront);
    return output;
}

float4 Put(float tone, float material, float vis)
{
    return float4(clamp(tone, 0.02, 0.98), (material + 0.5) / Materials, 0.0, vis);
}

// Кожа: рельеф с развёртки, по краю силуэта — тёмный контур в пиксель, как у головы
float4 SkinPS(VertexOutput input) : COLOR0
{
    float vis = input.B.x;
    clip(vis - 0.004);
    float3 normal = normalize(input.Normal);
    float3 along = normalize(input.Tangent - normal * dot(input.Tangent, normal));
    float3 around = cross(normal, along) * input.A.w;
    float across = input.A.y;
    float3 skin = tex2D(uSkin, float2(input.A.x / BodyLength, across)).rgb;
    float fine = smoothstep(2.5, 11.0, input.A.z);      // на тонком хвосте и вдали узор мельче пикселя — рябит
    float2 slope = (skin.rg * 2.0 - 1.0) * Relief * fine;
    float3 bumped = normalize(normal + along * slope.x + around * slope.y);

    float light = dot(bumped, Light);
    float top = saturate(light);
    float tone = 0.25 + 0.35 * light + 0.15 * top * top * top + (skin.b - 0.502) * 1.05 * fine;
    float belly = step(BellyEdge, across);
    tone += belly * 0.12 - 0.05 * saturate(normal.y);
    float facing = abs(normal.z);
    float rim = input.A.z * (1.0 - sqrt(saturate(1.0 - facing * facing)));
    tone = lerp(tone * 0.18, tone, step(1.0, rim));
    return Put(tone, lerp(Skin, Belly, belly), vis);
}

// Лента к зрителю: шип, луч, ус, древко, канат. Круглая в сечении, к концу светлее (усиление)
float4 RodPS(VertexOutput input) : COLOR0
{
    float vis = input.B.x;
    clip(vis - 0.004);
    float across = input.A.y;
    float3 normal = input.Normal * across;
    normal.z -= sqrt(saturate(1.0 - across * across));
    float light = dot(normalize(normal), Light);
    float tone = input.B.w + 0.30 * light;
    float fromEdge = (1.0 - abs(across)) * input.A.z;
    tone = lerp(tone, tone * 0.30, step(fromEdge, 0.9) * step(2.2, input.A.z));
    return Put(tone, input.B.z, vis);
}

// Перепонка гребня: поперёк 0 — у спины, 1 — свободный край; вдоль — номер луча с долей
float4 WebPS(VertexOutput input) : COLOR0
{
    float vis = input.B.x;
    clip(vis - 0.004);
    float up = input.A.y, u = input.A.x, height = input.A.z;
    float torn = tex2Dlod(uNoise, float4(u * 0.173, up * 0.31 + u * 0.071, 0.0, 0.0)).r;
    clip(0.80 - torn * smoothstep(0.30, 1.0, up));
    float fold = abs(frac(u * 3.0) - 0.5) * 2.0;
    float light = abs(dot(normalize(input.Normal), Light));
    float tone = 0.16 + 0.30 * up + 0.16 * light + 0.10 * (fold - 0.5);
    tone = lerp(tone, 0.05, step((1.0 - up) * height, 1.0));
    tone = lerp(tone, 0.05, step(0.74, torn * smoothstep(0.30, 1.0, up)));
    return Put(tone, input.B.z, vis);
}

// Ласта: вдоль 0 — плечо, 1 — кончик; поперёк 0 — передний край, 1 — задний, рваный между пальцами
float4 PaddlePS(VertexOutput input) : COLOR0
{
    float vis = input.B.x;
    clip(vis - 0.004);
    float q = input.A.x, c = input.A.y, width = input.A.z;
    float finger = abs(frac(c * 3.5 + 0.25 - q * 0.35) - 0.5) * 2.0;      // 1 — на кости пальца
    float edge = 1.0 - 0.20 * (1.0 - finger * finger) * smoothstep(0.15, 0.6, q);
    clip(edge - c);
    float3 normal = normalize(input.Normal);
    normal *= normal.z > 0.0 ? -1.0 : 1.0;
    float3 bent = normalize(normal + normalize(input.Tangent) * ((frac(c * 3.5 + 0.25 - q * 0.35) - 0.5) * 0.9));
    float light = dot(bent, Light);
    float bone = smoothstep(0.62, 0.92, finger);
    float lead = step(c, 0.20);
    float tone = 0.25 + 0.30 * light + 0.12 * bone + lead * 0.12 - 0.10 * c;
    float fromEdge = min(c, edge - c) * width * 2.0;
    tone = lerp(tone, tone * 0.25, step(fromEdge, 1.0) * step(3.0, width));
    return Put(tone, lerp(Web, Skin, saturate(lead + step(0.55, bone))), vis);
}

// Рачок: светлое кольцо, тёмное жерло
float4 KnobPS(VertexOutput input) : COLOR0
{
    float vis = input.B.x;
    clip(vis - 0.004);
    float2 at = input.A.xy;
    float r = length(at);
    clip(1.0 - r);
    float tone = input.B.w * (0.50 - 0.26 * dot(at, float2(0.35, 0.94)));
    tone = lerp(tone, 0.08, step(length(at - float2(0.0, -0.06)), 0.46));
    tone = lerp(tone, tone * 0.45, step((1.0 - r) * input.A.z, 0.8) * step(0.0, at.y + 0.2));
    return Put(tone, input.B.z, vis);
}

float4 MeshPS(VertexOutput input) : COLOR0
{
    float kind = input.B.y;
    if (kind < 0.5)
        return SkinPS(input);
    if (kind < 1.5)
        return RodPS(input);
    if (kind < 2.5)
        return WebPS(input);
    if (kind < 3.5)
        return PaddlePS(input);
    return KnobPS(input);
}

// Огонь на боку: точка с мягким ореолом. Пишет только в B, по максимуму
float4 GlowPS(VertexOutput input) : COLOR0
{
    float d2 = dot(input.A.xy, input.A.xy);
    float spot = saturate(1.0 - d2) * (0.34 * exp(-d2 * 5.0) + exp(-d2 * 26.0)) * input.B.w;
    spot *= lerp(1.0, input.B.x, uFront);
    return float4(0.0, 0.0, spot, 0.0);
}

technique Technique1
{
    pass MeshPass
    {
        VertexShader = compile vs_3_0 MeshVS();
        PixelShader = compile ps_3_0 MeshPS();
    }
    pass GlowPass
    {
        VertexShader = compile vs_3_0 MeshVS();
        PixelShader = compile ps_3_0 GlowPS();
    }
}
