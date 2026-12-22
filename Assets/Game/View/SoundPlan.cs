using System;
using Window.Core;

namespace Window.View
{
    /// <summary>1つの音の鳴らし方。Name は Assets/Art/Audio/ の中の名前。</summary>
    public struct SoundShot
    {
        public string Name;
        /// <summary>大きさ（0〜1）、高さ（1 がそのまま）、左右（-1〜1）と、鳴り終わる時の左右、鳴らし始めるまでの秒数。</summary>
        public float Volume, Pitch, Pan, PanTo, Delay;
    }

    /// <summary>
    /// どの音を、どの大きさで、いつ鳴らすかを決める。実機（SoundPlayer）と撮影の道具（Shot）の両方が、これを使う。
    /// - ネコの体の音: CatFoley の合図で鳴らす。同じ音が続けて出ないように選び、高さを少しずつ変える。
    /// - 周りの音: 遠くの街の音をくり返し、その上に、鳥、カラス、車をばらばらの間合いで鳴らす。
    /// 見る人は道の向かいにいるので、ネコの声より、ほかの音はずっと小さい。
    /// </summary>
    public sealed class SoundPlan
    {
        public const string Town = "amb_town";       // 切れ目なくくり返す音
        public const float TownVolume = 0.16f;
        const float HissDelay = 0.1f;                // 威嚇を始めてから、口が開くまで（秒）。音はそこで鳴らす
        const float MeowDelay = 0.4f;                // 鳴き始めてから声を出すまで（秒）。口が開くのは 0.76秒で、声は頭の 0.35秒が小さい
        const float VoiceVolume = 0.8f;

        /// <summary>音を鳴らす所で呼ぶ。</summary>
        public Action<SoundShot> Play;

        // 見た目用と同じく、遊びの乱数とは別
        readonly Random _random;
        readonly int[] _last = new int[4];
        float _sparrow, _bulbul, _crow, _car;
        bool _wasCalling;

        public SoundPlan(int seed)
        {
            _random = new Random(seed);
            _sparrow = Between(1f, 4f);
            _bulbul = Between(8f, 20f);
            _crow = Between(20f, 45f);
            _car = Between(12f, 30f);
        }

        /// <summary>ネコの体の音。</summary>
        public void On(CatCue cue, float strength)
        {
            switch (cue)
            {
                case CatCue.Land:
                    Shoot("cat_land_" + Pick(0, 3), 0.60f * strength, Between(0.94f, 1.06f), 0f);
                    break;
                case CatCue.OtherLand:
                    Shoot("cat_land_" + Pick(0, 3), 0.30f * strength, Between(0.88f, 0.96f), 0.2f);
                    break;
                case CatCue.Hook:
                    Shoot("cat_claw_hook", 0.30f, Between(0.95f, 1.05f), 0f);
                    break;
                case CatCue.Scrape:
                    Shoot("cat_claw_scrape_" + Pick(1, 3), Between(0.14f, 0.22f), Between(0.93f, 1.08f), 0f);
                    break;
                case CatCue.Slide:
                    Shoot("cat_claw_slide", 0.30f, Between(0.96f, 1.04f), 0f);
                    break;
                case CatCue.BreathIn:
                    Shoot("cat_breath_in", 0.14f, Between(0.98f, 1.03f), 0f);
                    break;
                case CatCue.BreathOut:
                    Shoot("cat_breath_out", 0.14f, Between(0.98f, 1.03f), 0f);
                    break;
            }
        }

        /// <summary>時間を進める。声は、鳴く・威嚇する動きが始まった時に、口が開く頃に合わせて出す。</summary>
        public void Advance(CatMotion motion, float dt)
        {
            if (motion.Calling && !_wasCalling)
            {
                bool hiss = motion.Call == CatClip.Hiss;
                Shoot(hiss ? "cat_hiss" : "cat_meow", VoiceVolume, 1f, 0f, hiss ? HissDelay : MeowDelay);
            }
            _wasCalling = motion.Calling;

            if ((_sparrow -= dt) <= 0f)
            {
                // 1羽が1〜4回鳴く。鳴く間は、同じ所にいる
                float pan = Between(-0.7f, 0.7f), volume = Between(0.08f, 0.16f), pitch = Between(0.95f, 1.06f), at = 0f;
                for (int n = 1 + _random.Next(4); n > 0; n--)
                {
                    Shoot("amb_sparrow_" + Pick(2, 6), volume * Between(0.7f, 1f), pitch * Between(0.98f, 1.02f), pan, at);
                    at += Between(0.35f, 1.1f);
                }
                _sparrow = at + Between(3f, 14f);
            }
            if ((_bulbul -= dt) <= 0f)
            {
                Shoot("amb_bulbul_" + Pick(3, 2), Between(0.05f, 0.11f), Between(0.95f, 1.05f), Between(-0.8f, 0.8f));
                _bulbul = Between(15f, 45f);
            }
            if ((_crow -= dt) <= 0f)
            {
                Shoot("amb_crow", Between(0.06f, 0.10f), Between(0.95f, 1.04f), Between(-0.8f, 0.8f));
                _crow = Between(35f, 90f);
            }
            if ((_car -= dt) <= 0f)
            {
                float side = _random.Next(2) == 0 ? -0.7f : 0.7f;
                Play?.Invoke(new SoundShot { Name = "amb_car", Volume = Between(0.12f, 0.22f), Pitch = Between(0.92f, 1.06f), Pan = side, PanTo = -side });
                _car = Between(25f, 70f);
            }
        }

        void Shoot(string name, float volume, float pitch, float pan, float delay = 0f)
            => Play?.Invoke(new SoundShot { Name = name, Volume = volume, Pitch = pitch, Pan = pan, PanTo = pan, Delay = delay });

        /// <summary>1〜count から、直前と違う番号を選ぶ。slot は、直前を覚えておく場所。</summary>
        int Pick(int slot, int count)
        {
            int n = 1 + _random.Next(count);
            if (n == _last[slot]) n = n % count + 1;
            return _last[slot] = n;
        }

        float Between(float a, float b) => a + (b - a) * (float)_random.NextDouble();
    }
}
