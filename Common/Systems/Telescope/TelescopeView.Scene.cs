using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Systems.CloakArena;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Common.Systems.Telescope
{
    // Призыв глазами смотрящего. Вокруг созвездия гаснет всё небо, его звёзды вспыхивают по одной, проступает
    // тело; он поворачивается лицом к стеклу и в три шага оказывается вплотную, раскрывает мешок — и пустота
    // из мешка съедает окуляр вместе с трубой. Под картинкой экран уже закрыт той же пустотой
    // (CloakArenaView.Cover), поэтому шва нет. Звёзды срываются вниз, пустота сходит, и рядом с телескопом
    // они же падают с неба и собираются в босса (VoidWanderer, Arrive).
    public partial class TelescopeView
    {
        private const int DarkFrom = 10, DarkTo = 104;
        private const int LitFrom = 36;
        private const float LitStep = 3.2f;
        private const int FleshFrom = 92, FleshTo = 134;
        private const int TurnAt = 142, TurnStep = 7;
        private const int StareFrom = 160, StareTo = 192;
        private const int StepFirst = 196, StepEvery = 18, StepBlink = 4;
        private const int OpenAt = 250, OpenFrames = 6, WideFrames = 7;
        private const int HoleFrom = 258, HoleTo = 308;
        private const int MeltFrom = 302, MeltTo = 318;
        private const int FallFrom = 310;
        private const int CoverFrom = StepFirst;
        private const int RevealFrom = TelescopeSummon.SpawnTick + 2, RevealTicks = 46;
        private const int SceneEnd = RevealFrom + RevealTicks;

        private const float CatchRange = 62f;           // от середины стекла до него, арт-пиксели
        private const int CatchTicks = 40;
        private const int GazeTicks = 60;               // столько смотреть в ночное небо, чтобы он попал в чеклист

        // Насколько близко он подошёл: кратно половине, чтобы пиксели оставались ровными
        private static readonly float[] Steps = { 1f, 1.5f, 2f, 3f };

        private static int _scene = -1;
        private static int _caught;
        private static int _gazed;
        private static float _near;                     // линии созвездия видны, когда оно у середины стекла

        internal static bool SceneHush => _scene >= 0;

        private static bool HidesInterface => _scene >= 0 && _scene < RevealFrom + RevealTicks / 2;

        internal static void PlayScene()
        {
            if (Main.dedServ || !_open || _scene >= 0)
                return;
            _scene = 0;
            _meteor.Age = 0;
        }

        // Он стоит на верху неба и пойман в середину стекла
        private static void Watch()
        {
            bool night = _open && _show >= 1f && StarsShown > 0.5f && TelescopeSummon.InSky;
            _gazed = night ? _gazed + 1 : 0;
            if (_gazed == GazeTicks)
                WandererEntry.Sight();

            bool caught = _open && _show >= 1f && StarsShown > 0.5f && TelescopeSummon.CanCall()
                && Vector2.Distance(WandererAt, _aim) < MathF.Min(CatchRange, _lens * 0.8f / _zoom);
            _caught = caught ? _caught + 1 : 0;
            if (_caught != CatchTicks)
                return;
            _caught = -120;                             // сервер не ответил — попробует ещё
            TelescopeSummon.Call();
        }

        private static void UpdateScene()
        {
            int t = ++_scene;
            _power = 0;                                 // шагает он к стеклу уже без приближения
            _base = Vector2.Zero;
            EaseZoom();
            _aim = Vector2.Lerp(_aim, WandererAt, 0.07f);
            SceneSounds(t);

            if (t >= CoverFrom && t < SceneEnd)
                CloakArenaView.Cover(Main.LocalPlayer.Center, 1f, (t - RevealFrom) / (float)RevealTicks, inward: false, Vector4.Zero);
            if (t >= TelescopeSummon.SpawnTick && _open)
            {
                _open = false;                          // картинку уже съела пустота
                _show = 0f;
            }
            if (t >= SceneEnd)
                _scene = -1;
        }

        private static void SceneSounds(int t)
        {
            for (int i = 0; i < VoidWanderer.SkyStars; i += 2)
            {
                if (t == LitFrom + (int)(i * LitStep))
                    SoundEngine.PlaySound(SoundID.Item25 with { Volume = 0.4f, Pitch = -0.6f + i * 0.06f, MaxInstances = 4 });
            }
            if (t == FleshFrom)
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.55f, Volume = 0.7f });
            for (int i = 0; i < Steps.Length - 1; i++)
            {
                if (t == StepFirst + i * StepEvery)
                    SoundEngine.PlaySound(SoundID.DeerclopsStep with { Pitch = -0.5f + i * 0.12f, Volume = 0.7f + i * 0.15f, MaxInstances = 3 });
            }
            if (t == OpenAt)
                SoundEngine.PlaySound(SoundID.DD2_EtherianPortalOpen with { Pitch = -0.4f, Volume = 0.9f });
            else if (t == HoleFrom + 6)
                SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = -0.5f, Volume = 0.8f });
            else if (t == FallFrom)
                SoundEngine.PlaySound(SoundID.Item9 with { Pitch = -0.4f, Volume = 0.9f });
        }

        // ---------- что видно в тик сцены ----------

        // Темнота смыкается к нему: дальше этого расстояния звёзды уже погасли
        private static float DarkReach => _scene < 0 ? float.MaxValue : MathHelper.Lerp(640f, -4f, Ease(Ramp(_scene, DarkFrom, DarkTo)));

        private static float Darkness => _scene < 0 ? 0f : Ease(Ramp(_scene, DarkFrom, DarkTo + 10));

        private static int StepsDone => _scene < StepFirst ? 0 : Math.Min((_scene - StepFirst) / StepEvery + 1, Steps.Length - 1);

        private static float SceneScale => Steps[StepsDone];

        private static float HoleShare => _scene < 0 ? 0f : Ramp(_scene, HoleFrom, HoleTo);

        private static VoidWanderer.SkyPose ScenePose()
        {
            int t = _scene;
            var pose = new VoidWanderer.SkyPose
            {
                Alpha = 1f,
                Lines = 1f - Ramp(t, MeltFrom, MeltTo),
                Flesh = Ramp(t, FleshFrom, FleshTo) * (1f - Ramp(t, MeltFrom, MeltTo)),
                Lit = (t - LitFrom) / LitStep,
                Face = t is >= StareFrom and <= StareTo ? MathF.Sin(Ramp(t, StareFrom, StareTo) * MathHelper.Pi) : 0f,
                Fall = Ramp(t, FallFrom, TelescopeSummon.SpawnTick),
            };
            // Перед каждым шагом на миг пропадает: ближе он уже стоит, а не подходит
            int toStep = StepFirst + StepsDone * StepEvery - t;
            if (StepsDone < Steps.Length - 1 && toStep is > 0 and <= StepBlink)
                pose.Alpha = 0f;

            if (t < TurnAt)
                pose.Frame = 0;
            else if (t < OpenAt)
                pose.Frame = Math.Min(VoidWanderer.SkyTurnFirst + (t - TurnAt) / TurnStep, VoidWanderer.SkyFaceUs);
            else if (t < OpenAt + OpenFrames)
                pose.Frame = VoidWanderer.SkyFaceUs + 1;
            else
                pose.Frame = VoidWanderer.SkyOpenWide + (t - OpenAt - OpenFrames) / WideFrames % 6;
            return pose;
        }
    }
}
