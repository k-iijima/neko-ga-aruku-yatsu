using System;
using System.Collections.Generic;
using System.Linq;

namespace Window.Core
{
    /// <summary>強化で変わる値。何も取っていないときの値が、初めの遊びになる。</summary>
    public sealed class HuntStats
    {
        public float Walk = 1f, Creep = 0.5f;             // 歩く速さと忍び足の速さ（ふつうの歩きに対する割合）
        public float Hear = Mouse.HearWalk;               // ふつうの歩きが聞こえる距離（m）。0 なら聞こえない
        public float TooClose = Mouse.TooClose;           // これより寄ると気づかれる距離（m）
        public float Grace = 0f;                          // 見られてから動いていても許す時間に足す（秒）
        public float Reach = CatPilot.BoundLength;        // 跳びつける距離（m）
        public float Quick = 1f;                          // 跳びつく速さの倍率
        public float Grab = Mouse.GrabReach;              // 前足の着く所とずれていても押さえられる距離（m）
        public bool Snap;                                 // 見られてから跳んでも間に合う
        public bool Second;                               // 外しても、もう一度だけ跳びつける
        public bool Scent;                                // 次に来る種類が、出る前に分かる
        public float Sooner = 0f;                         // 次のネズミが早く来る（秒）
        public float Points = 1f;                         // 基礎点の倍率
        public bool Strong;                               // ドブネズミを、一度で押さえられる
        public float Warn = 0f;                           // 顔を上げてから、こちらを見るまでが長くなる（秒）
        public float Savor = 0f;                          // 速さの倍率が下がり始めるのが遅くなる（秒）
        public bool Slowly;                               // 顔を上げてから見るまでが、スローで見える
        public bool Wood, Brown;                          // アカネズミ、ドブネズミが来る
        public int Rare;                                  // その2種類が来やすくなる段階
        public bool Whites;                               // 白いネズミが来やすい
        public bool Twins;                                // 2匹いっしょに来ることがある
        public float Lure = 0f;                           // いないときに鳴くと、早く出てくる（秒）
        public float Freeze = 0f;                         // 鳴くとすくむ長さ（秒）。0 なら、すくまずに逃げる
        public float Swift = 3f;                          // すぐ捕ったときの、速さの倍率
        public float Chain = 0.1f, ChainMost = 2f;        // 続けて捕ったときに、1匹ごとに増える倍率と、その上限
        public bool Third;                                // 続けて捕ると、3匹目ごとに ThirdBonus 倍
        public float NapHour = 0f, NapHours = 0f;         // 遊んでいない間に、1時間でたまる得点と、ためておける長さ（時間）
        public int Herd = 0;                              // 別のネコが去るときに、塀へ追い上げるネズミの数
        public float Cower = 0f;                          // 追い上げられたネズミが、すくんでいる長さ（秒）
        public bool Walls;                                // 次の塀へ続けて行ける

        public const float ThirdBonus = 3f;

        /// <summary>続けて捕った streak 匹目の倍率。</summary>
        public float ChainBonus(int streak) => Math.Min(ChainMost, 1f + Chain * (streak - 1)) * (IsThird(streak) ? ThirdBonus : 1f);
        public bool IsThird(int streak) => Third && streak > 0 && streak % 3 == 0;

        /// <summary>seconds 秒、遊んでいなかった間にたまる得点。1分より短ければ 0。</summary>
        public int Napped(double seconds) => seconds < 60.0 ? 0 : (int)(NapHour * Math.Min(NapHours, seconds / 3600.0));
    }

    /// <summary>
    /// 強化のネットワーク。猫の顔の形に点が並び、取った点の隣だけを取れる。全部で74点。
    /// 位置は、鼻を原点にした図の単位（右と下が正）。値段と伸び幅は仮。
    /// </summary>
    public sealed class HuntNet
    {
        /// <summary>
        /// 系統。ひげは、左が忍び（速さ、足音、寄り）、右が跳びつき（距離、速さ、もう一度）で、上から順。
        /// 目は、左が見切り、右が目利き。耳は、左が呼び寄せ、右が声。額のしまは倍率。
        /// 輪郭は、左が昼寝（遊んでいない間の得点）、右が仲間（別のネコが追い込む）、あごが次の塀。
        /// </summary>
        public enum Branch { Nose, Mouth, Creep, Silent, Near, Far, Quick, Again, Sight, Rare, Lure, Voice, Stripe, Nap, Ally, Chin }

        public sealed class Node
        {
            public string Id;
            public Branch Branch;
            public int Step;             // 系統の中で何番目か（0 から）
            public bool Big;             // 遊び方が変わる点
            public float X, Y;
            public int Cost;
            public string From;          // つながる元の点（鼻は null）
            public string Also;          // もう1つのつながる元（目の輪のように、どちらからでも来られる点）。なければ null
        }

        static readonly int[] WhiskerCost = { 150, 380, 850, 2200 };
        static readonly float[] WhiskerX = { 225f, 340f, 455f, 580f };
        static readonly float[][] WhiskerY = { new[] { 15f, -15f, -45f, -78f }, new[] { 85f, 85f, 83f, 80f }, new[] { 155f, 180f, 208f, 240f } };

        // 目の輪は、鼻に近い所（0）から両側へ回り、上（5）で会う。瞳は下（1）か上（5）から
        static readonly int[] RingCost = { 120, 260, 480, 800, 1200, 800, 480, 260 };
        const int RingTop = 5, PupilCost = 2200;
        // 耳。内側の付け根から、先（2。大きい点）を通って、外側の付け根へ
        static readonly float[] EarX = { 165f, 245f, 330f, 405f, 440f }, EarY = { -330f, -398f, -452f, -385f, -290f };
        static readonly int[] EarCost = { 1600, 2400, 5000, 3600, 4400 };

        // 輪郭。耳の外側の付け根の下（0。大きい点）から、ひげの間を通って、あごへ
        static readonly float[] CheekX = { 490f, 500f, 420f, 300f, 150f }, CheekY = { -175f, 0f, 290f, 325f, 345f };
        static readonly int[] CheekCost = { 9000, 6000, 7000, 8000, 9000 };

        public static readonly IReadOnlyList<Node> Nodes = Build();

        static List<Node> Build()
        {
            var list = new List<Node>
            {
                new Node { Id = "nose", Branch = Branch.Nose, Big = true, Cost = 40 },
                new Node { Id = "mouth", Branch = Branch.Mouth, Step = 0, Y = 75f, Cost = 60, From = "nose" },
                new Node { Id = "stripe0", Branch = Branch.Stripe, Step = 0, Y = -240f, Cost = 800, From = "nose" },
                new Node { Id = "stripe1", Branch = Branch.Stripe, Step = 1, Y = -320f, Cost = 1600, From = "stripe0" },
                new Node { Id = "stripe2", Branch = Branch.Stripe, Step = 2, Big = true, Y = -428f, Cost = 7500, From = "stripe1" },
                new Node { Id = "chin", Branch = Branch.Chin, Big = true, Y = 355f, Cost = 30000, From = "cheekL4", Also = "cheekR4" },
            };
            foreach (int side in new[] { -1, 1 })
            {
                string s = side < 0 ? "L" : "R";
                list.Add(new Node { Id = "mouth1" + s, Branch = Branch.Mouth, Step = 1, X = side * 62f, Y = 120f, Cost = 110, From = "mouth" });
                list.Add(new Node { Id = "mouth2" + s, Branch = Branch.Mouth, Step = 2, X = side * 130f, Y = 95f, Cost = 200, From = "mouth1" + s });
                for (int line = 0; line < 3; line++)
                    for (int i = 0; i < 4; i++)
                        list.Add(new Node
                        {
                            Id = $"whisker{s}{line}{i}", Branch = (side < 0 ? Branch.Creep : Branch.Far) + line, Step = i, Big = i == 3,
                            X = side * WhiskerX[i], Y = WhiskerY[line][i], Cost = WhiskerCost[i], From = i == 0 ? "mouth2" + s : $"whisker{s}{line}{i - 1}",
                        });
                for (int i = 0; i < 8; i++)
                {
                    // 内側の下（135度）から、下、外側…の順
                    double a = Math.PI / 4 * (3 - i);
                    list.Add(new Node
                    {
                        Id = $"eye{s}{i}", Branch = side < 0 ? Branch.Sight : Branch.Rare, Step = i, Cost = RingCost[i],
                        X = side * (205f + 108f * (float)Math.Cos(a)), Y = -185f + 74f * (float)Math.Sin(a),
                        From = i == 0 ? "nose" : i <= RingTop ? $"eye{s}{i - 1}" : $"eye{s}{(i + 1) % 8}", Also = i == RingTop ? $"eye{s}{i + 1}" : null,
                    });
                }
                list.Add(new Node
                {
                    Id = $"pupil{s}", Branch = side < 0 ? Branch.Sight : Branch.Rare, Step = 8, Big = true, X = side * 205f, Y = -185f, Cost = PupilCost,
                    From = $"eye{s}1", Also = $"eye{s}{RingTop}",
                });
                for (int i = 0; i < 5; i++)
                    list.Add(new Node
                    {
                        Id = $"ear{s}{i}", Branch = side < 0 ? Branch.Lure : Branch.Voice, Step = i, Big = i == 2, X = side * EarX[i], Y = EarY[i], Cost = EarCost[i],
                        From = i == 0 ? $"eye{s}{RingTop}" : $"ear{s}{i - 1}",
                    });
                list.Add(new Node { Id = "stripe" + s, Branch = Branch.Stripe, Step = 3, X = side * 82f, Y = -385f, Cost = 2600, From = "stripe1", Also = $"ear{s}0" });
                for (int i = 0; i < 5; i++)
                    list.Add(new Node
                    {
                        Id = $"cheek{s}{i}", Branch = side < 0 ? Branch.Nap : Branch.Ally, Step = i, Big = i == 0, X = side * CheekX[i], Y = CheekY[i], Cost = CheekCost[i],
                        From = i == 0 ? $"ear{s}4" : $"cheek{s}{i - 1}",
                    });
            }
            return list;
        }

        readonly HashSet<string> _taken = new HashSet<string>();

        /// <summary>使える得点。</summary>
        public long Points { get; private set; }
        public HuntStats Stats { get; private set; } = new HuntStats();
        public IEnumerable<string> Taken => _taken;
        public int Count => _taken.Count;
        /// <summary>前に ClearFresh を呼んでから取った点。取った物が、次の周の初めに味見できるようにするため。</summary>
        public IReadOnlyList<string> Fresh => _fresh;
        readonly List<string> _fresh = new List<string>();
        public void ClearFresh() => _fresh.Clear();

        public static Node Find(string id)
        {
            foreach (var n in Nodes) if (n.Id == id) return n;
            return null;
        }

        public bool Has(string id) => _taken.Contains(id);
        /// <summary>まだ取っておらず、隣まで来ている。</summary>
        public bool Open(Node n) => !Has(n.Id) && (n.From == null || Has(n.From) || (n.Also != null && Has(n.Also)) || Nodes.Any(m => (m.From == n.Id || m.Also == n.Id) && Has(m.Id)));
        public bool CanBuy(Node n) => Open(n) && Points >= n.Cost;

        public void Earn(int points) => Points += Math.Max(0, points);

        /// <summary>取る。得点が足りない、隣まで来ていない、もう取ってあるときは、何も減らさずに false。</summary>
        public bool Buy(string id)
        {
            var n = Find(id);
            if (n == null || !CanBuy(n)) return false;
            Points -= n.Cost;
            _taken.Add(id);
            _fresh.Add(id);
            Stats = Sum();
            return true;
        }

        /// <summary>保存から戻す。知らない点は捨てる。</summary>
        public void Load(long points, IEnumerable<string> taken)
        {
            Points = Math.Max(0, points);
            _taken.Clear();
            foreach (string id in taken) if (Find(id) != null) _taken.Add(id);
            Stats = Sum();
        }

        /// <summary>右目の輪の中で、アカネズミとドブネズミを呼ぶ点。初めの点と、上の点（どちら回りでも通る）。</summary>
        public const int WoodAt = 0, BrownAt = RingTop;
        /// <summary>左目の輪の i 番目が、予兆の点か（そうでなければ、木の実の点）。</summary>
        public static bool IsWarn(int i) => i % 2 == 0;

        HuntStats Sum()
        {
            int Small(Branch b)
            {
                int k = 0;
                foreach (var n in Nodes) if (n.Branch == b && !n.Big && Has(n.Id)) k++;
                return k;
            }
            bool Big(Branch b)
            {
                foreach (var n in Nodes) if (n.Branch == b && n.Big && Has(n.Id)) return true;
                return false;
            }
            var s = new HuntStats();
            s.Scent = Big(Branch.Nose);
            s.Sooner = s.Scent ? 0.6f : 0f;
            s.Points = 1f + 0.3f * Small(Branch.Mouth);
            s.Walk = 1f + 0.08f * Small(Branch.Silent);
            s.Creep = Big(Branch.Creep) ? s.Walk : 0.5f + 0.08f * Small(Branch.Creep);
            s.Hear = Big(Branch.Silent) ? 0f : Mouse.HearWalk - 0.15f * Small(Branch.Silent);
            s.TooClose = Mouse.TooClose - 0.05f * Small(Branch.Near);
            s.Grace = 0.05f * Small(Branch.Near) + (Big(Branch.Near) ? 0.45f : 0f);
            s.Reach = CatPilot.BoundLength + (Big(Branch.Far) ? 0.6f : 0.1f * Small(Branch.Far));
            s.Quick = 1f + 0.08f * Small(Branch.Quick) + (Big(Branch.Quick) ? 0.16f : 0f);
            s.Snap = Big(Branch.Quick);
            s.Grab = Mouse.GrabReach + 0.03f * Small(Branch.Again);
            s.Second = Big(Branch.Again);
            s.Strong = Small(Branch.Again) >= 2;
            // 目の輪: 左は、1つおきに、予兆が長くなる点と、木の実が長くもつ点。右は、2つがネズミを呼び、残りで来やすくなる
            for (int i = 0; i < 8; i++)
            {
                if (Has("eyeL" + i))
                {
                    if (IsWarn(i)) s.Warn += 0.06f;
                    else s.Savor += 0.6f;
                }
                if (Has("eyeR" + i) && i != WoodAt && i != BrownAt) s.Rare++;
            }
            s.Wood = Has("eyeR" + WoodAt);
            s.Brown = Has("eyeR" + BrownAt);
            s.Slowly = Big(Branch.Sight);
            s.Whites = Big(Branch.Rare);
            s.Sooner += 0.3f * Small(Branch.Lure);
            s.Twins = Big(Branch.Lure);
            s.Lure = (Has("earR0") ? 1f : 0f) + (Has("earR1") ? 0.8f : 0f);
            s.Freeze = Big(Branch.Voice) ? 1.2f + (Has("earR3") ? 0.5f : 0f) + (Has("earR4") ? 0.5f : 0f) : 0f;
            foreach (string id in new[] { "stripe0", "stripe1" })
                if (Has(id)) (s.Chain, s.ChainMost) = (s.Chain + 0.05f, s.ChainMost + 0.5f);
            s.Swift = 3f + (Has("stripeL") ? 0.5f : 0f) + (Has("stripeR") ? 0.5f : 0f);
            s.Third = Big(Branch.Stripe);
            // 輪郭の小さい点は、1つおきに、量と長さ。隣だけを取れるが、あごから逆にも回れるので、大きい点がなくても働き、大きい点は、最後に取っても上乗せになる
            int More(string side) => (Has($"cheek{side}1") ? 1 : 0) + (Has($"cheek{side}3") ? 1 : 0);
            int Longer(string side) => (Has($"cheek{side}2") ? 1 : 0) + (Has($"cheek{side}4") ? 1 : 0);
            if (Big(Branch.Nap) || Small(Branch.Nap) > 0) (s.NapHour, s.NapHours) = (1000f + (Big(Branch.Nap) ? 500f : 0f) + 750f * More("L"), 3f + 3f * Longer("L"));
            if (Big(Branch.Ally) || Small(Branch.Ally) > 0) (s.Herd, s.Cower) = (1 + (Big(Branch.Ally) ? 1 : 0) + More("R"), 1.2f + 0.6f * Longer("R"));
            s.Walls = Big(Branch.Chin);
            return s;
        }
    }
}
