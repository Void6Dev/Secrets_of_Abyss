using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Xna.Framework;
using Terraria;
using SoADev.Dev;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // РИГ В ЛАБОРАТОРИИ (Dev/Crab/RigLab.cs; только dev-сборка). Здесь — модель ручек:
    // где точки рига передней клешни и правых ног стоят в мире, как сдвиг ручки меняет число,
    // снимки для отмены и запись чисел прямо в King_crab.Rig.cs (в ModSources) —
    // после пересборки они остаются. Мышь, клавиши и рисование ручек — в окне лаборатории.
    public partial class King_crab
    {
        internal enum RigHandle { ArmBig, ArmSmall, Shoulder, Wrist, Hip, Foot }

        internal readonly record struct RigPoint(RigHandle Kind, int Index, string Name, Vector2 World);

        internal sealed class RigSnapshot
        {
            public Vector2 ArmBig, ArmSmall, Shoulder, Wrist;
            public Vector2[] Hips;
            public float[] Feet;

            public bool SameAs(RigSnapshot o)
                => o != null && ArmBig == o.ArmBig && ArmSmall == o.ArmSmall && Shoulder == o.Shoulder
                    && Wrist == o.Wrist && Hips.AsSpan().SequenceEqual(o.Hips) && Feet.AsSpan().SequenceEqual(o.Feet);
        }

        // Числа на момент первого открытия лаборатории в этой сессии — для «Reset»
        internal static RigSnapshot RigInitial;

        internal static RigSnapshot TakeRigSnapshot() => new()
        {
            ArmBig = ArmUpperOnClaw,
            ArmSmall = ArmLowerOnClaw,
            Shoulder = new Vector2(ClawShoulderX, ClawShoulderY),
            Wrist = ClawWristRest,
            Hips = (Vector2[])HipLocal.Clone(),
            Feet = (float[])FootSpread.Clone(),
        };

        // king — если король есть, стопы сразу встают по новому FootSpread
        internal static void ApplyRigSnapshot(RigSnapshot s, King_crab king)
        {
            ArmUpperOnClaw = s.ArmBig;
            ArmLowerOnClaw = s.ArmSmall;
            ClawShoulderX = s.Shoulder.X;
            ClawShoulderY = s.Shoulder.Y;
            ClawWristRest = s.Wrist;
            s.Hips.CopyTo(HipLocal, 0);
            s.Feet.CopyTo(FootSpread, 0);
            if (king?._legs != null)
            {
                for (int i = 0; i < HipLocal.Length; i++)
                    king.SnapFeet(i);
            }
        }

        // /soacrab rig — то же, что кнопки лаборатории
        internal string DebugRig(string arg)
        {
            switch (arg.ToLowerInvariant())
            {
                case "on":
                    RigLab.Show();
                    return "Rig Lab open (F7 toggles it too).";
                case "off":
                    RigLab.Hide();
                    return "Rig Lab closed (values stay until the mod reloads; 'save' keeps them).";
                case "reset":
                    if (RigInitial == null)
                        return "Nothing to reset.";
                    ApplyRigSnapshot(RigInitial, this);
                    return "Rig reset to the values from the start of this session.";
                case "save":
                    return SaveRigToSource();
                default:
                    return "Usage: /soacrab rig on|off|save|reset";
            }
        }

        internal static ArmStyle LabArmLook
        {
            get => ArmLook;
            set => ArmLook = value;
        }

        internal bool RigReady => _legs != null && _clawFrame != null;

        internal RigPoint[] RigPoints()
        {
            ref ClawFrame claw = ref _clawFrame[0];
            int legCount = _legs == null ? 0 : HipLocal.Length;
            var points = new RigPoint[4 + legCount * 2];
            points[0] = new(RigHandle.ArmBig, 0, "arm big", ArmPieceWorld(claw, ArmUpperOnClaw));
            points[1] = new(RigHandle.ArmSmall, 0, "arm small", ArmPieceWorld(claw, ArmLowerOnClaw));
            points[2] = new(RigHandle.Shoulder, 0, "shoulder", claw.Shoulder);
            points[3] = new(RigHandle.Wrist, 0, "claw wrist", claw.Wrist);
            for (int i = 0; i < legCount; i++)
            {
                points[4 + i] = new(RigHandle.Hip, i, $"hip {i + 1}", _legs[i * 2 + 1].Hip);
                points[4 + legCount + i] = new(RigHandle.Foot, i, $"foot {i + 1}", _legs[i * 2 + 1].Foot);
            }
            return points;
        }

        internal static string RigValue(in RigPoint p) => p.Kind switch
        {
            RigHandle.ArmBig => Fmt(ArmUpperOnClaw),
            RigHandle.ArmSmall => Fmt(ArmLowerOnClaw),
            RigHandle.Shoulder => Fmt(new Vector2(ClawShoulderX, ClawShoulderY)),
            RigHandle.Wrist => Fmt(ClawWristRest),
            RigHandle.Hip => Fmt(HipLocal[p.Index]),
            _ => "spread " + Num(FootSpread[p.Index]),
        };

        // Сдвиг ручки в мире → сдвиг числа в его собственных осях
        internal void RigMove(in RigPoint p, Vector2 worldDelta)
        {
            float bodyRot = AnimatedBodyRotation();
            Vector2 fromBody = (p.World - AnimatedBodyCenter()).RotatedBy(-bodyRot);
            float mirror = fromBody.X < 0f ? -1f : 1f;
            Vector2 bodyDelta = worldDelta.RotatedBy(-bodyRot) / NPC.scale;
            bodyDelta.X *= mirror;

            switch (p.Kind)
            {
                case RigHandle.ArmBig:
                case RigHandle.ArmSmall:
                {
                    ref ClawFrame claw = ref _clawFrame[0];
                    Vector2 d = worldDelta.RotatedBy(-claw.BaseRot) / claw.Scale;
                    if (claw.Flip)
                        d.X = -d.X;
                    if (p.Kind == RigHandle.ArmBig)
                        ArmUpperOnClaw += d;
                    else
                        ArmLowerOnClaw += d;
                    break;
                }
                case RigHandle.Shoulder:
                    ClawShoulderX += bodyDelta.X;
                    ClawShoulderY += bodyDelta.Y;
                    break;
                case RigHandle.Wrist:
                    ClawWristRest += bodyDelta;
                    break;
                case RigHandle.Hip:
                    HipLocal[p.Index] += bodyDelta;
                    break;
                case RigHandle.Foot:
                {
                    float footMirror = p.World.X < _legs[p.Index * 2 + 1].Hip.X ? -1f : 1f;
                    FootSpread[p.Index] += worldDelta.X * footMirror / (NPC.scale * LegScale);
                    SnapFeet(p.Index);
                    break;
                }
            }
        }

        // Стопы пары сразу встают на новое место, а не ждут шага
        private void SnapFeet(int index)
        {
            float legScale = NPC.scale * LegScale;
            for (int s = 0; s < 2; s++)
            {
                Leg leg = _legs[index * 2 + s];
                float sign = s == 0 ? -1f : 1f;
                leg.Foot.X = leg.Hip.X + sign * FootSpread[index] * legScale;
                leg.StepFrom = leg.StepTo = leg.Foot;
                leg.StepTimer = 0;
            }
        }

        private static string Num(float v)
            => (MathF.Round(v * 2f) / 2f).ToString("0.#", CultureInfo.InvariantCulture);

        private static string Fmt(Vector2 v) => $"({Num(v.X)}, {Num(v.Y)})";

        private static string NewF(Vector2 v) => $"new({Num(v.X)}f, {Num(v.Y)}f)";

        // Числа — прямо в исходник рига, только в строках этих полей
        internal static string SaveRigToSource()
        {
            string path = Path.Combine(Main.SavePath, "ModSources", "SoADev", "Content", "NPCs", "Bosses", "KingCrab", "Body", "King_crab.Rig.cs");
            if (!File.Exists(path))
                return "Not found: " + path;

            string src = File.ReadAllText(path);
            string nl = src.Contains("\r\n") ? "\r\n" : "\n";
            int misses = 0;
            string Sub(string text, string pattern, string replacement)
            {
                var re = new Regex(pattern);
                if (!re.IsMatch(text))
                {
                    misses++;
                    return text;
                }
                return re.Replace(text, replacement, 1);
            }

            src = Sub(src, @"(static float ClawShoulderX = )-?[\d.]+f", "${1}" + Num(ClawShoulderX) + "f");
            src = Sub(src, @"(static float ClawShoulderY = )-?[\d.]+f", "${1}" + Num(ClawShoulderY) + "f");
            src = Sub(src, @"(static Vector2 ClawWristRest = )new\([^)]*\)", "${1}" + NewF(ClawWristRest));
            src = Sub(src, @"(static Vector2 ArmUpperOnClaw = )new\([^)]*\)", "${1}" + NewF(ArmUpperOnClaw));
            src = Sub(src, @"(static Vector2 ArmLowerOnClaw = )new\([^)]*\)", "${1}" + NewF(ArmLowerOnClaw));

            var hips = new StringBuilder();
            foreach (Vector2 h in HipLocal)
                hips.Append(nl).Append("            ").Append(NewF(h)).Append(',');
            src = Sub(src, @"(HipLocal =\s*\{)[^}]*(\})", "${1}" + hips + nl + "        ${2}");

            src = Sub(src, @"(static ArmStyle ArmLook = ArmStyle\.)\w+", "${1}" + ArmLook);

            string feet = string.Join(", ", Array.ConvertAll(FootSpread, f => Num(f) + "f"));
            src = Sub(src, @"(FootSpread = \{ )[^}]*( \};)", "${1}" + feet + "${2}");

            File.WriteAllText(path, src, new UTF8Encoding(true));
            return misses > 0
                ? $"Saved with {misses} field(s) NOT found — check King_crab.Rig.cs."
                : "Saved to King_crab.Rig.cs.";
        }
    }
}
