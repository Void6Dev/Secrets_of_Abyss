// Чудовище в толще воды, сетка (DeepBeast.Render.cs): тело, плавники, огни треугольниками в цель
// вполразмера кадра (пиксель цели = арт-пиксель). Цвета здесь нет, только величины, и
// смешиваются они по максимуму: R — насколько часть заслоняет толщу, G — свет сверху на спине,
// B — огни на боку. Максимум вместо обычного наложения: ближняя часть всегда плотнее
// дальней, а сгибы и стыки не темнеют вдвое. На экран цель кладёт DeepBeast.fx.
// Целей две: толща за миром и, когда оно бросается, слой поверх мира (uFront = 1) — в нём только
// то, что вышло к самому игроку. Голова — спрайт, она отдельно.
// Файлы раздельные не зря: SpriteBatch даёт проходу без вершинного шейдера тот, что последним
// применялся у этого же эффекта, — с MeshVS в общем файле картинка выходила вдвое крупнее

float4x4 uMatrix;
float uFront;                   // 0 — толща, 1 — слой поверх мира
sampler uNoise : register(s1);  // тайловый шум, wrap

static const float PlatePx = 26.0;      // пластины на спине, px вдоль тела
static const float RayPx = 44.0;        // лучи плавника, px вдоль тела

struct VertexInput
{
    float4 Position : POSITION0;
    float4 A : TEXCOORD0;   // поперёк -1..1; полуширина, px цели; мягкость края, px цели; вдоль, px тела
    float4 B : TEXCOORD1;   // плотность; куда смотрит +поперёк по вертикали; вид; усиление
    float Front : TEXCOORD2;    // насколько вышло поверх мира
};

struct VertexOutput
{
    float4 Position : POSITION0;
    float4 A : TEXCOORD0;
    float4 B : TEXCOORD1;
};

VertexOutput MeshVS(VertexInput input)
{
    VertexOutput output;
    output.Position = mul(float4(input.Position.xy, 0.0, 1.0), uMatrix);
    output.A = input.A;
    output.B = input.B;
    output.B.x = lerp(input.B.x, input.Front, uFront);
    if (input.B.z > 2.5)
        output.B.w *= lerp(1.0, input.Front, uFront);
    return output;
}

// Свет с поверхности на выпуклом боку: полоса чуть ниже верхнего края
float TopLight(float up)
{
    return smoothstep(0.15, 0.7, up) * (1.0 - 0.6 * smoothstep(0.82, 1.0, up));
}

// Виды: 0 — трубка, 1 — шар (стык там, где тело повёрнуто к зрителю), 2 — перепонка,
// 3 — огонь
float4 MeshPS(VertexOutput input) : COLOR0
{
    float across = input.A.x;
    float halfWidth = input.A.y;
    float soft = max(input.A.z, 0.5);
    float along = input.A.w;
    float vis = input.B.x;
    float kind = input.B.z;
    float gain = input.B.w;

    if (kind > 2.5)
    {
        // Точка с мягким ореолом; поперёк и вдоль оба -1..1
        float d2 = across * across + along * along;
        float spot = saturate(1.0 - d2) * (0.42 * exp(-d2 * 5.0) + exp(-d2 * 26.0)) * gain;
        return float4(0.0, 0.0, spot, 0.0);
    }

    if (kind > 1.5)
    {
        // Перепонка: от тела (-1) к свободному краю (+1), между лучами край вогнут
        float ray = abs(frac(along / RayPx) - 0.5) * 2.0;
        float edge = 1.0 - 0.34 * (1.0 - ray * ray);
        float fromEdge = (edge - (across * 0.5 + 0.5)) * halfWidth * 2.0;
        float web = smoothstep(0.0, soft * 2.0, fromEdge);
        float bone = smoothstep(0.72, 0.95, ray);
        return float4(vis * web * lerp(gain, 1.0, bone), 0.0, 0.0, 0.0);
    }

    float radial = abs(across);
    float up = -across * input.B.y;
    if (kind > 0.5)
    {
        radial = length(float2(across, along));
        up = -along;
    }

    float cover = smoothstep(0.0, soft * 2.0, (1.0 - radial) * halfWidth);
    float plate = 1.0;
    if (kind < 0.5)
    {
        float row = frac(along / PlatePx + across * across * 0.45);
        plate = 0.45 + 0.55 * smoothstep(0.06, 0.34, row);
    }
    float blotch = 0.55 + 0.75 * tex2Dlod(uNoise, float4(along / 520.0, across * 0.18 + 0.3, 0.0, 0.0)).r;
    float sheen = TopLight(up) * plate * blotch * gain;
    return float4(vis * cover, vis * cover * sheen, 0.0, 0.0);
}

technique Technique1
{
    pass MeshPass
    {
        VertexShader = compile vs_3_0 MeshVS();
        PixelShader = compile ps_3_0 MeshPS();
    }
}
