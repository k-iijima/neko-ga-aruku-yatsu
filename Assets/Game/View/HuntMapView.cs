using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Window.Core;

namespace Window.View
{
    /// <summary>
    /// 強化の画面（猫の顔のネットワーク）と、遊んでいる間の得点。塀の端まで歩いて止まったときに開く。
    /// 点を押すと名前と効果と値段が出て、右のボタンで取る（押す前に費用を見せる）。位置は画面の画素（左下が原点）で受ける。
    /// </summary>
    public sealed class HuntMapView
    {
        public enum Tap { None, Selected, Bought, Refused, Go }

        sealed class Mark
        {
            public HuntNet.Node Node;
            public RectTransform At;
            public RawImage Glow, Fill, Edge;
            public Image Line, Other;     // From と Also からの線
            public float Since = 99f;
        }

        readonly GameObject _root, _map, _play;
        readonly List<Mark> _marks = new List<Mark>();
        readonly Text _total, _mapTotal, _name, _effect, _cost;
        readonly RectTransform _buy, _go, _select;
        readonly RawImage _buyBack, _goBack;
        readonly Texture2D _disc, _ring, _soft, _arrow, _pawTex;
        readonly Font _plain, _bold;
        readonly float _w, _h, _k;
        Mark _chosen;
        float _shown, _time;

        public bool Open => _map.activeSelf;
        public Vector2 Size => new Vector2(_w, _h);

        public HuntMapView(Camera camera, int width, int height)
        {
            (_w, _h) = (width, height);
            _k = Mathf.Min(_h / 900f, _w * 0.62f / 1180f);
            (_plain, _bold) = (Face(false), Face(true));
            _disc = HuntShow.Draw(64, (u, v) => (1f - Mathf.Sqrt(u * u + v * v)) * 24f);
            _ring = HuntShow.Draw(64, (u, v) => (0.13f - Mathf.Abs(Mathf.Sqrt(u * u + v * v) - 0.85f)) * 24f);
            _soft = HuntShow.Draw(64, (u, v) => Mathf.Pow(Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v)), 1.6f));
            _arrow = HuntShow.Draw(64, (u, v) => Mathf.Min((0.62f - u) * 0.8f - Mathf.Abs(v), u + 0.35f) * 14f);
            _pawTex = HuntShow.Draw(64, HuntShow.Paw);

            _root = new GameObject("Hunt UI", typeof(Canvas)) { hideFlags = HideFlags.HideAndDontSave };
            var canvas = _root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = camera.nearClipPlane + 0.2f;

            _play = Group("Play");
            Raw(_play.transform, _pawTex, new Vector2(_h * 0.075f, _h * 0.925f), _h * 0.065f, new Color(1f, 1f, 1f, 0.85f));
            _total = Label(_play.transform, new Vector2(_h * 0.125f, _h * 0.925f), new Vector2(_h, _h * 0.1f), _h * 0.06f, TextAnchor.MiddleLeft, Color.white, true);

            _map = Group("Map");
            var dim = Box(_map.transform, new Vector2(_w * 0.5f, _h * 0.5f), new Vector2(_w * 1.02f, _h * 1.02f), new Color(0.03f, 0.035f, 0.06f, 0.93f));
            dim.name = "Dim";
            foreach (var n in HuntNet.Nodes)
            {
                var m = new Mark { Node = n };
                Image Link(string id) => id == null ? null : Line(At(HuntNet.Find(id).X, HuntNet.Find(id).Y), At(n.X, n.Y), 5f * _k, Color.white);
                m.Line = Link(n.From);
                m.Other = Link(n.Also);
                _marks.Add(m);
            }
            foreach (var m in _marks)
            {
                float r = (m.Node.Big ? 60f : 34f) * _k;
                m.Glow = Raw(_map.transform, _soft, At(m.Node.X, m.Node.Y), r * 2.6f, Color.clear);
                m.Fill = Raw(_map.transform, _disc, At(m.Node.X, m.Node.Y), r, Color.white);
                m.Edge = Raw(_map.transform, _ring, At(m.Node.X, m.Node.Y), r, Color.white);
                m.At = m.Fill.rectTransform;
            }
            _select = Raw(_map.transform, _ring, Vector2.zero, 90f * _k, Color.white).rectTransform;

            // 左上に得点、右に説明と、取るボタン、進むボタン
            Raw(_map.transform, _pawTex, new Vector2(_h * 0.075f, _h * 0.925f), _h * 0.065f, new Color(1f, 0.86f, 0.4f));
            _mapTotal = Label(_map.transform, new Vector2(_h * 0.125f, _h * 0.925f), new Vector2(_h, _h * 0.1f), _h * 0.06f, TextAnchor.MiddleLeft, new Color(1f, 0.86f, 0.4f), true);
            float left = At(620f, 0f).x, wide = _w * 0.985f - left;
            _name = Label(_map.transform, new Vector2(left, _h * 0.80f), new Vector2(wide, _h * 0.08f), _h * 0.046f, TextAnchor.MiddleLeft, Color.white, true);
            // 幅の狭い画面では、長い名前を1行に収まるまで縮める。2行に折れると、下の説明に重なる
            (_name.resizeTextForBestFit, _name.resizeTextMinSize, _name.resizeTextMaxSize) = (true, 8, _name.fontSize);
            _name.verticalOverflow = VerticalWrapMode.Truncate;
            _effect = Label(_map.transform, new Vector2(left, _h * 0.655f), new Vector2(wide, _h * 0.20f), _h * 0.033f, TextAnchor.UpperLeft, new Color(0.86f, 0.88f, 0.95f), false);
            float button = Mathf.Min(wide, _h * 0.34f);
            _buyBack = Panel(new Vector2(left + button * 0.5f, _h * 0.44f), new Vector2(button, _h * 0.13f));
            _buy = _buyBack.rectTransform;
            Raw(_buy, _pawTex, Vector2.zero, _h * 0.055f, new Color(0.12f, 0.1f, 0.05f)).rectTransform.anchoredPosition = new Vector2(-button * 0.32f, 0f);
            _cost = Label(_buy, Vector2.zero, new Vector2(button * 0.7f, _h * 0.1f), _h * 0.05f, TextAnchor.MiddleLeft, new Color(0.12f, 0.1f, 0.05f), true);
            _cost.rectTransform.anchoredPosition = new Vector2(-button * 0.18f, 0f);
            _goBack = Raw(_map.transform, _disc, new Vector2(_w - _h * 0.13f, _h * 0.14f), _h * 0.17f, new Color(1f, 1f, 1f, 0.92f));
            _go = _goBack.rectTransform;
            Raw(_go, _arrow, Vector2.zero, _h * 0.10f, new Color(0.1f, 0.1f, 0.14f)).rectTransform.anchoredPosition = Vector2.zero;
            _map.SetActive(false);
        }

        public void Dispose()
        {
            foreach (var o in new Object[] { _root, _disc, _ring, _soft, _arrow, _pawTex }) if (o != null) Object.DestroyImmediate(o);
        }

        /// <summary>画面の文字の書体。ブラウザ版は OS の書体を借りられず、入っていない字は消えるので、同梱した物を使う。</summary>
        public static Font Face(bool bold) => Resources.Load<Font>(bold ? "Fonts/NotoSansJP-Bold" : "Fonts/NotoSansJP-Regular");

        // 図の単位（鼻が原点、下が正）から画面の画素へ
        Vector2 At(float x, float y) => new Vector2(_w * 0.43f + x * _k, _h * 0.5f - (y + 52f) * _k);

        static Color Tone(HuntNet.Branch b)
        {
            switch (b)
            {
                case HuntNet.Branch.Nose:
                case HuntNet.Branch.Mouth: return new Color(1f, 0.59f, 0.63f);
                case HuntNet.Branch.Creep:
                case HuntNet.Branch.Silent:
                case HuntNet.Branch.Near: return new Color(0.47f, 0.84f, 1f);
                case HuntNet.Branch.Sight:
                case HuntNet.Branch.Rare: return new Color(0.55f, 0.92f, 0.59f);
                case HuntNet.Branch.Lure:
                case HuntNet.Branch.Voice: return new Color(0.78f, 0.63f, 1f);
                case HuntNet.Branch.Stripe: return new Color(1f, 0.91f, 0.35f);
                case HuntNet.Branch.Nap:
                case HuntNet.Branch.Ally:
                case HuntNet.Branch.Chin: return new Color(0.94f, 0.95f, 1f);
                default: return new Color(1f, 0.75f, 0.35f);
            }
        }

        public static (string name, string effect) Words(HuntNet.Node n)
        {
            switch (n.Branch)
            {
                case HuntNet.Branch.Nose: return ("かぎつける鼻", "次に来るネズミが、出る前に匂いで分かる。少し早く来る");
                case HuntNet.Branch.Mouth: return ("舌なめずり", "ネズミの得点 +30%");
                case HuntNet.Branch.Creep: return n.Big ? ("疾風のぬき足", "忍び足が、ふつうの歩きと同じ速さになる") : ("ぬき足", "忍び足が速くなる");
                case HuntNet.Branch.Silent: return n.Big ? ("無音の肉球", "ふつうに歩いても、足音で気づかれない") : ("肉球みがき", "足音が遠くまで届かない。歩くのも少し速くなる");
                case HuntNet.Branch.Near: return n.Big ? ("わたしは置物", "見られていても、一歩だけ動ける") : ("気配うすめ", "もっと近くまで寄れる。止まるのが少し遅れても許される");
                case HuntNet.Branch.Far: return n.Big ? ("ネコ大砲", "画面の端から端まで跳びつける") : ("ばね足", "遠くから跳びつける");
                case HuntNet.Branch.Quick: return n.Big ? ("神速の肉球", "見られてから跳んでも、間に合う") : ("おしりフリフリ", "跳びつくのが速くなる");
                case HuntNet.Branch.Sight:
                    return n.Big ? ("止まって見える瞳", "ネズミが振り返る瞬間が、スローで見える")
                        : HuntNet.IsWarn(n.Step) ? ("見切り", "顔を上げてから、こちらを見るまでが長くなる") : ("じっと見る目", "木の実が減り始めるのが遅い。得点の倍率が長く続く");
                case HuntNet.Branch.Rare:
                    return n.Big ? ("お宝を見抜く瞳", "白いネズミが、3倍来やすくなる")
                        : n.Step == HuntNet.WoodAt ? ("アカネズミに目をつける", "60点のアカネズミが来る。跳ねて場所を変える")
                        : n.Step == HuntNet.BrownAt ? ("ドブネズミに目をつける", "100点のドブネズミが来る。1回目は振りほどくので、もう一度跳ぶ")
                        : ("目利き", "点の高いネズミが来やすくなる");
                case HuntNet.Branch.Lure: return n.Big ? ("うわさの塀", "ネズミが2匹いっしょに来ることがある。一度に両方捕れる") : ("聞き耳", "次のネズミが早く来る");
                case HuntNet.Branch.Voice:
                    return n.Big ? ("王様のひと声", "鳴くと、ネズミがすくんで動けなくなる（1匹に1回）")
                        : n.Step < 2 ? ("猫なで声", "ネズミがいないときに鳴くと、早く出てくる") : ("腹から声を出す", "すくむ時間が長くなる");
                case HuntNet.Branch.Stripe:
                    return n.Big ? ("額の大当たり", "続けて捕ると、3匹目ごとに得点が3倍になる")
                        : n.Step == 3 ? ("電光石火のしま", "すぐ捕ったときの倍率が大きくなる（+0.5倍）") : ("連続のしま", "続けて捕ったときの倍率が、早く大きくなる。上限も +0.5倍");
                case HuntNet.Branch.Nap:
                    return n.Big ? ("寝ながら狩る", "遊んでいない間も、寝ているネコが得点をためる（3時間分まで）")
                        : n.Step % 2 == 1 ? ("寝る子は育つ", "寝ている間にたまる得点が増える") : ("ながながと寝る", "寝ている間の得点を、3時間分長くためておける");
                case HuntNet.Branch.Ally:
                    return n.Big ? ("となりのネコと仲直り", "別のネコが塀から降りると、ネズミを続けて追い上げてくれる。ネズミはすくんでいる")
                        : n.Step % 2 == 1 ? ("追いこみ上手", "追い上げてくれるネズミが、1匹増える") : ("にらみをきかせる", "追い上げられたネズミが、長くすくむ");
                case HuntNet.Branch.Chin: return ("なわばり拡大", "右の端の先に、新しい塀がつながる");
                default: return n.Big ? ("執念の二度跳び", "外しても、もう一度だけ跳びつける") : ("でっかい肉球", "少しずれても押さえられる。2つ取ると、ドブネズミも一度で押さえられる");
            }
        }

        public void Show(HuntNet net)
        {
            _map.SetActive(true);
            _play.SetActive(false);
            _shown = net.Points;
            // 買える点のうち、いちばん安い点を選んでおく。なければ、次に取れる点
            _chosen = null;
            foreach (var m in _marks)
                if (net.Open(m.Node) && (_chosen == null || m.Node.Cost < _chosen.Node.Cost)) _chosen = m;
            Paint(net);
        }

        /// <summary>得点が、画面の外で増えた。</summary>
        public void Refresh(HuntNet net)
        {
            if (Open) Paint(net);
        }

        public void Hide()
        {
            _map.SetActive(false);
            _play.SetActive(true);
        }

        /// <summary>画面を押した。点を選ぶ、取る、進む、のどれになったかを返す。</summary>
        public Tap Press(Vector2 at, HuntNet net)
        {
            if (Inside(_goBack.rectTransform, at, new Vector2(_w - _h * 0.13f, _h * 0.14f), 1.15f)) return Tap.Go;
            if (_chosen != null && _buyBack.gameObject.activeSelf && Inside(_buy, at, _buyAt, 1.1f))
            {
                if (!net.Buy(_chosen.Node.Id)) return Tap.Refused;
                _chosen.Since = 0f;
                Paint(net);
                return Tap.Bought;
            }
            // いちばん近い点を選ぶ。点は小さいので、まわりを押しても選べる
            Mark near = null;
            float best = 62f * _k;
            foreach (var m in _marks)
            {
                float d = Vector2.Distance(at, At(m.Node.X, m.Node.Y)) - (m.Node.Big ? 14f * _k : 0f);
                if (d < best) (best, near) = (d, m);
            }
            if (near == null) return Tap.None;
            _chosen = near;
            Paint(net);
            return Tap.Selected;
        }

        Vector2 _buyAt;

        /// <summary>点、取るボタン、進むボタンの、画面での場所（テストと、操作の案内用）。</summary>
        public Vector2 PlaceOf(string id) => At(HuntNet.Find(id).X, HuntNet.Find(id).Y);
        public Vector2 BuyPlace => _buy.anchoredPosition;
        public Vector2 GoPlace => _go.anchoredPosition;

        static bool Inside(RectTransform r, Vector2 at, Vector2 centre, float loose)
        {
            Vector2 half = r.sizeDelta * 0.5f * loose, d = at - centre;
            return Mathf.Abs(d.x) < half.x && Mathf.Abs(d.y) < half.y;
        }

        /// <summary>得点の数え上げと、取った点の弾み。</summary>
        public void Advance(HuntNet net, float dt)
        {
            _time += dt;
            _shown = Mathf.Abs(net.Points - _shown) < 1f ? net.Points : Mathf.Lerp(_shown, net.Points, 1f - Mathf.Exp(-dt * 7f));
            string text = Mathf.RoundToInt(_shown).ToString("N0");
            if (_total.text != text) _total.text = _mapTotal.text = text;
            if (!Open) return;
            foreach (var m in _marks)
            {
                m.Since += dt;
                float t = Mathf.Clamp01(m.Since / 0.5f), pop = 1f + (m.Node.Big ? 1.6f : 1f) * (1f - t) * (1f - t);
                m.Fill.rectTransform.localScale = m.Edge.rectTransform.localScale = Vector3.one * pop;
                m.Glow.rectTransform.localScale = Vector3.one * (1f + (pop - 1f) * 2.5f);
                // 今すぐ取れる点は、ゆっくり息をするように明るくなる（2.4秒に1回）
                if (net.CanBuy(m.Node))
                {
                    var c = Tone(m.Node.Branch);
                    c.a = 0.30f + 0.22f * Mathf.Sin(_time * 2.6f);
                    m.Glow.color = c;
                }
            }
        }

        void Paint(HuntNet net)
        {
            foreach (var m in _marks)
            {
                bool has = net.Has(m.Node.Id), open = net.Open(m.Node);
                Color tone = Tone(m.Node.Branch), dark = Color.Lerp(new Color(0.09f, 0.1f, 0.15f), tone, open ? 0.22f : 0.06f);
                dark.a = 1f;
                m.Fill.color = has ? tone : dark;
                m.Edge.color = has ? Color.Lerp(tone, Color.white, 0.5f) : new Color(tone.r, tone.g, tone.b, open ? 0.95f : 0.32f);
                m.Glow.color = has ? new Color(tone.r, tone.g, tone.b, 0.55f) : Color.clear;
                // 線は、両端を取ったら濃く、片方だけなら「ここから行ける」と分かる濃さにする
                void Colour(Image line, string id)
                {
                    if (line != null) line.color = new Color(tone.r, tone.g, tone.b, has && net.Has(id) ? 0.95f : has || net.Has(id) ? 0.45f : 0.16f);
                }
                Colour(m.Line, m.Node.From);
                Colour(m.Other, m.Node.Also);
            }
            _select.gameObject.SetActive(_chosen != null);
            _buyBack.gameObject.SetActive(_chosen != null && net.Open(_chosen.Node));
            if (_chosen == null)
            {
                _name.text = _effect.text = "";
                return;
            }
            var n = _chosen.Node;
            _select.anchoredPosition = At(n.X, n.Y);
            _select.sizeDelta = Vector2.one * (n.Big ? 88f : 60f) * _k;
            (_name.text, _effect.text) = Words(n);
            _name.color = Color.Lerp(Tone(n.Branch), Color.white, 0.25f);
            _cost.text = n.Cost.ToString("N0");
            _buyAt = _buy.anchoredPosition;
            // 足りないときは、暗くする。色だけで分けず、値段の横の数字（左上の得点）と比べられる
            _buyBack.color = net.CanBuy(n) ? new Color(1f, 0.86f, 0.4f) : new Color(0.42f, 0.42f, 0.46f);
        }

        GameObject Group(string name)
        {
            var g = new GameObject(name, typeof(RectTransform)) { hideFlags = HideFlags.HideAndDontSave };
            Place(g.GetComponent<RectTransform>(), _root.transform, new Vector2(_w * 0.5f, _h * 0.5f), new Vector2(_w, _h));
            return g;
        }

        // 左下を原点にした画素で置く
        static void Place(RectTransform r, Transform parent, Vector2 at, Vector2 size)
        {
            r.SetParent(parent, false);
            r.anchorMin = r.anchorMax = parent is RectTransform p && p.GetComponent<Canvas>() == null && p.GetComponent<Graphic>() != null ? new Vector2(0.5f, 0.5f) : Vector2.zero;
            r.sizeDelta = size;
            r.anchoredPosition = at;
        }

        T Make<T>(Transform parent, Vector2 at, Vector2 size) where T : Graphic
        {
            var g = new GameObject(typeof(T).Name, typeof(RectTransform)) { hideFlags = HideFlags.HideAndDontSave };
            Place(g.GetComponent<RectTransform>(), parent, at, size);
            var graphic = g.AddComponent<T>();
            graphic.raycastTarget = false;
            return graphic;
        }

        RawImage Raw(Transform parent, Texture tex, Vector2 at, float size, Color colour)
        {
            var i = Make<RawImage>(parent, at, new Vector2(size, size));
            i.texture = tex;
            i.color = colour;
            return i;
        }

        RawImage Panel(Vector2 at, Vector2 size) => Make<RawImage>(_map.transform, at, size);

        Image Box(Transform parent, Vector2 at, Vector2 size, Color colour)
        {
            var i = Make<Image>(parent, at, size);
            i.color = colour;
            return i;
        }

        Image Line(Vector2 a, Vector2 b, float wide, Color colour)
        {
            var i = Box(_map.transform, (a + b) * 0.5f, new Vector2(Vector2.Distance(a, b), wide), colour);
            i.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg);
            return i;
        }

        Text Label(Transform parent, Vector2 at, Vector2 size, float height, TextAnchor anchor, Color colour, bool bold)
        {
            var t = Make<Text>(parent, at, size);
            t.rectTransform.pivot = new Vector2(0f, 0.5f);
            t.rectTransform.anchoredPosition = at;
            t.font = bold ? _bold : _plain;
            t.fontSize = Mathf.RoundToInt(height);
            t.alignment = anchor;
            t.color = colour;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }
    }
}
