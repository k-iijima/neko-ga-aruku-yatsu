using System;
using System.Collections.Generic;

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
    }

    /// <summary>
    /// 強化のネットワーク。猫の顔の形に点が並び、取った点の隣だけを取れる。今は、鼻、口、左右のひげの30点。
    /// 位置は、鼻を原点にした図の単位（右と下が正）。値段と伸び幅は仮。
    /// </summary>
    public sealed class HuntNet
    {
        /// <summary>系統。ひげは、左が忍び（速さ、足音、寄り）、右が跳びつき（距離、速さ、もう一度）で、上から順。</summary>
        public enum Branch { Nose, Mouth, Creep, Silent, Near, Far, Quick, Again }

        public sealed class Node
        {
            public string Id;
            public Branch Branch;
            public int Step;             // 系統の中で何番目か（0 から）
            public bool Big;             // 遊び方が変わる点
            public float X, Y;
            public int Cost;
            public string From;          // つながる元の点（鼻は null）
        }

        static readonly int[] WhiskerCost = { 150, 380, 850, 2200 };
        static readonly float[] WhiskerX = { 225f, 340f, 455f, 580f };
        static readonly float[][] WhiskerY = { new[] { 15f, -15f, -45f, -78f }, new[] { 85f, 85f, 83f, 80f }, new[] { 155f, 180f, 208f, 240f } };

        public static readonly IReadOnlyList<Node> Nodes = Build();

        static List<Node> Build()
        {
            var list = new List<Node>
            {
                new Node { Id = "nose", Branch = Branch.Nose, Big = true, Cost = 40 },
                new Node { Id = "mouth", Branch = Branch.Mouth, Step = 0, Y = 75f, Cost = 60, From = "nose" },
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
            }
            return list;
        }

        readonly HashSet<string> _taken = new HashSet<string>();

        /// <summary>使える得点。</summary>
        public long Points { get; private set; }
        public HuntStats Stats { get; private set; } = new HuntStats();
        public IEnumerable<string> Taken => _taken;
        public int Count => _taken.Count;

        public static Node Find(string id)
        {
            foreach (var n in Nodes) if (n.Id == id) return n;
            return null;
        }

        public bool Has(string id) => _taken.Contains(id);
        /// <summary>まだ取っておらず、隣まで来ている。</summary>
        public bool Open(Node n) => !Has(n.Id) && (n.From == null || Has(n.From));
        public bool CanBuy(Node n) => Open(n) && Points >= n.Cost;

        public void Earn(int points) => Points += Math.Max(0, points);

        /// <summary>取る。得点が足りない、隣まで来ていない、もう取ってあるときは、何も減らさずに false。</summary>
        public bool Buy(string id)
        {
            var n = Find(id);
            if (n == null || !CanBuy(n)) return false;
            Points -= n.Cost;
            _taken.Add(id);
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
            return s;
        }
    }
}
