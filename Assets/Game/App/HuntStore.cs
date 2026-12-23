using System;
using System.IO;
using System.Linq;
using UnityEngine;
using Window.Core;

namespace Window.App
{
    /// <summary>
    /// 狩りの記録（得点、捕った数、取った強化）を端末に残す。読めない記録は、別の名前で残してから始め直す。
    /// 新しい版で書かれた記録は、上書きしない（この起動では保存しない）。
    /// </summary>
    public sealed class HuntStore
    {
        public const int Version = 1;

        [Serializable]
        sealed class Data
        {
            public int version;
            public long points;
            public int caught, escaped;
            public string[] taken;
            public long left;            // 最後に書いた時刻（1970年からの秒）。なければ 0
        }

        readonly string _path;
        bool _locked;

        public HuntStore(string path) => _path = path;

        public int Caught { get; private set; }
        public int Escaped { get; private set; }
        /// <summary>最後に書いた時刻（1970年からの秒）。分からなければ 0。</summary>
        public long Left { get; private set; }

        public void Load(HuntNet net)
        {
            if (!File.Exists(_path)) return;
            Data data = null;
            try
            {
                data = JsonUtility.FromJson<Data>(File.ReadAllText(_path));
            }
            catch (Exception e) when (e is ArgumentException || e is IOException)
            {
                Debug.LogWarning("[Hunt] 記録を読めない: " + e.Message);
            }
            if (data != null && data.version > Version)
            {
                _locked = true;
                return;
            }
            if (data == null || data.version < 1 || data.taken == null)
            {
                string aside = _path + ".unreadable";
                try
                {
                    if (!File.Exists(aside)) File.Move(_path, aside);
                    else _locked = true;               // 前に退けた記録も残す
                }
                catch (IOException)
                {
                    _locked = true;
                }
                return;
            }
            net.Load(data.points, data.taken);
            (Caught, Escaped, Left) = (data.caught, data.escaped, data.left);
        }

        public void Save(HuntNet net, Mouse mouse, long now = 0)
        {
            (Caught, Escaped) = (mouse.Caught, mouse.Escaped);
            if (_locked) return;
            Left = now;
            var data = new Data { version = Version, points = net.Points, caught = mouse.Caught, escaped = mouse.Escaped, taken = net.Taken.ToArray(), left = now };
            // 書いている途中で落ちても前の記録が残るように、別の名前で書いてから入れ替える
            string part = _path + ".part";
            try
            {
                File.WriteAllText(part, JsonUtility.ToJson(data));
                if (File.Exists(_path)) File.Replace(part, _path, null);
                else File.Move(part, _path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogWarning("[Hunt] 記録を書けない: " + e.Message);
            }
        }
    }
}
