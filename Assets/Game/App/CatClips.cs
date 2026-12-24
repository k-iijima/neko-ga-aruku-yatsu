using System;
using System.Collections.Generic;
using UnityEngine;
using Window.Core;

namespace Window.App
{
    /// <summary>tools/video_frames.py が書く meta.json。長さの単位は、その動きの絵の画素。</summary>
    [Serializable]
    public sealed class CatClipMeta
    {
        /// <summary>絵を縮めて配るとき（ブラウザ版。tools/web_project.py）の、元の大きさに対する割合。ほかの値は、元の絵の画素のまま。</summary>
        public float tex_scale = 1f;
        public float cx, cy, fps = 24f, ground_px_per_frame, mpp_scale = 1f, dx_px, dy_px, duration, air_accel_px, land_px, standoff_px, catch_at, floor_px, spot_px;
        public float air_from = 0.25f, air_to = 0.9f, enter_phase, exit_phase;
        public float[] path_u, path_v, foot_px, lift_px;
        /// <summary>
        /// よじ登る・届かずに落ちる動き（tools/climb_clip.py）。コマごとに、踏み切る足、前足の先、着地する足の位置
        /// （絵の左下からの画素。x, y の順に6つ）と、その3つを混ぜる割合（3つ）。
        /// </summary>
        public float[] anchor_px, anchor_w;
        /// <summary>体の各部の位置（コマごとに23点の x, y。絵の左下からの画素。負なら、そのコマにはない。tools/cat_marks.py）。</summary>
        public float[] marks_px;
        /// <summary>
        /// 塀の手前に描くコマ（front_from から front_count 枚。tools/lie_clip.py）。垂らしたしっぽが、塀の上端より下に写っている。
        /// ほかのコマは、いつもどおり塀の手前の面より奥に描く。
        /// </summary>
        public int front_from, front_count;
        /// <summary>寝そべっている絵の中で、立つ絵の最初のコマと同じ姿のコマ（tools/lie_clip.py）。</summary>
        public int[] rise_from;
        /// <summary>つつく動きで、前足が塀に着くコマ。つつかれる物の横位置は spot_px（tools/sit_clip.py）。</summary>
        public int[] taps;
    }

    /// <summary>ネコの動き1つぶんの連番と、その置き方。</summary>
    public sealed class CatClipData
    {
        public readonly List<Texture2D> Frames = new List<Texture2D>();
        public CatClipMeta Meta = new CatClipMeta();

        /// <summary>この動きの絵の、1画素あたりの長さ（m）。baseMpp は基準の動きでの値。</summary>
        public float Mpp(float baseMpp) => baseMpp * (Meta.mpp_scale > 0f ? Meta.mpp_scale : 1f);

        /// <summary>
        /// くり返す動きの絵の、1秒あたりの枚数。元の動画は 24 で、コマの間を埋めた動きはその数倍になる。
        /// 画面は1秒に60回描くので、絵の刻みが粗いと、同じ絵が続く回と続かない回ができて動きががたつく。
        /// </summary>
        public float Fps => Meta.fps > 0f ? Meta.fps : 24f;

        /// <summary>絵の、元の大きさ（画素）。</summary>
        public float Width(Texture2D tex) => tex.width / Meta.tex_scale;
        public float Height(Texture2D tex) => tex.height / Meta.tex_scale;

        float[] Lift(float mpp)
        {
            if (Meta.lift_px == null || Meta.lift_px.Length < 2) return null;
            var lift = new float[Meta.lift_px.Length];
            for (int i = 0; i < lift.Length; i++) lift[i] = Meta.lift_px[i] * mpp;
            return lift;
        }

        /// <summary>体の通り道（跳び乗る、降りる、跳び越す）。</summary>
        public CatPath Path(float baseMpp)
        {
            float mpp = Mpp(baseMpp);
            return new CatPath
            {
                Duration = Meta.duration, NaturalDx = Meta.dx_px * mpp, NaturalDy = Meta.dy_px * mpp, AirAccel = Meta.air_accel_px * mpp, AirFrom = Meta.air_from, AirTo = Meta.air_to,
                U = Meta.path_u, V = Meta.path_v, Lift = Lift(mpp), LandIn = Meta.land_px * mpp, Standoff = Meta.standoff_px * mpp,
                Exact = Meta.anchor_px != null && Meta.anchor_px.Length > 0, CatchAt = Meta.catch_at,
            };
        }
    }

    /// <summary>ネコの動きひとそろい。名前は tools の出力と同じ（walk、run、air、fall、land、squeeze、jumpup、jumpdown、turn、idle）。</summary>
    public sealed class CatClips
    {
        public static readonly (CatClip clip, string name)[] Names =
        {
            (CatClip.Walk, "walk"), (CatClip.Run, "run"), (CatClip.Air, "air"), (CatClip.Fall, "fall"),
            (CatClip.Land, "land"), (CatClip.Squeeze, "squeeze"), (CatClip.JumpUp, "jumpup"), (CatClip.JumpDown, "jumpdown"),
            (CatClip.Turn, "turn"), (CatClip.Idle, "idle"), (CatClip.JumpOver, "jumpover"), (CatClip.Hiss, "hiss"), (CatClip.Meow, "meow"),
            (CatClip.SitDown, "sitdown"), (CatClip.Sit, "sit"), (CatClip.Wash, "wash"), (CatClip.Poke, "poke"), (CatClip.Rise, "rise"),
            (CatClip.Scramble, "scramble"), (CatClip.Slip, "slip"),
            (CatClip.LieDown, "liedown"), (CatClip.Lie, "lie"), (CatClip.LieRise, "lierise"),
            (CatClip.Curl, "curl"), (CatClip.Sleep, "sleep"), (CatClip.Stretch, "stretch"),
        };

        readonly Dictionary<CatClip, CatClipData> _clips = new Dictionary<CatClip, CatClipData>();

        public CatClipData this[CatClip clip] => _clips[clip];

        public void Add(CatClip clip, CatClipData data) => _clips[clip] = data;

        /// <summary>配布物に入れた連番を読む。置き場は Resources/<root>/<名前>/ で、絵は名前の順、meta は meta.json。</summary>
        public static CatClips FromResources(string root)
        {
            var set = new CatClips();
            foreach (var (clip, name) in Names)
            {
                set.Add(clip, Load($"{root}/{name}") ?? throw new InvalidOperationException($"ネコの動きがない: {root}/{name}"));
            }
            return set;
        }

        /// <summary>配布物に入れた動きを1つ読む。なければ null。</summary>
        public static CatClipData Load(string folder)
        {
            var frames = Resources.LoadAll<Texture2D>(folder);
            var meta = Resources.Load<TextAsset>($"{folder}/meta");
            if (frames.Length == 0 || meta == null) return null;
            Array.Sort(frames, (a, b) => string.CompareOrdinal(a.name, b.name));
            var data = new CatClipData { Meta = JsonUtility.FromJson<CatClipMeta>(meta.text) };
            data.Frames.AddRange(frames);
            return data;
        }
    }

    /// <summary>塀の奥行き（x ごと）。tools/splat_terrain.py が書く lane.json。</summary>
    [Serializable]
    public sealed class LaneData
    {
        public float x0, step;
        public float[] z;
        /// <summary>塀の上の明るさ（舞台全体を 1 とした倍率）。tools/splat_light.py が足す。なければ一様。</summary>
        public float[] light;
        /// <summary>
        /// 足を置く高さの直し（m。x0 が lip_x0、刻みが lip_step）。見た目の塀の上端（手前のふちの粒）は、当たり判定の上端から
        /// 場所ごとに数cm 上下する。tools/splat_lip.py が足す。なければ直さない。
        /// </summary>
        public float lip_x0, lip_step;
        public float[] lip;

        public float LipAt(float x)
        {
            if (lip == null || lip.Length < 2 || lip_step <= 0f) return 0f;
            float f = Mathf.Clamp((x - lip_x0) / lip_step, 0f, lip.Length - 1.001f);
            int i = Mathf.FloorToInt(f);
            return Mathf.Lerp(lip[i], lip[i + 1], f - i);
        }

        public float LightAt(float x)
        {
            if (light == null || light.Length != z.Length) return 1f;
            float f = Mathf.Clamp((x - x0) / step, 0f, light.Length - 1.001f);
            int i = Mathf.FloorToInt(f);
            return Mathf.Lerp(light[i], light[i + 1], f - i);
        }

        public float At(float x)
        {
            float f = Mathf.Clamp((x - x0) / step, 0f, z.Length - 1.001f);
            int i = Mathf.FloorToInt(f);
            return Mathf.Lerp(z[i], z[i + 1], f - i);
        }
    }
}
