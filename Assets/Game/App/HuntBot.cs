using Window.Core;

namespace Window.App
{
    /// <summary>
    /// ネズミ狩りを人の代わりに操作する、確認用の操縦（撮影とテスト）。人と同じ入口（Move、Creeping、Jump）だけを使う。
    /// 顔を上げたのに気づいてから止まるまでに、人の反応の遅れを入れる。
    /// </summary>
    public sealed class HuntBot
    {
        public const float Reaction = 0.3f;          // 見てから手が動くまで（秒）
        readonly int _side;
        readonly float _from;
        float _warned, _calm;

        /// <param name="from">ネズミがこの距離より近くなってから跳ぶ（m）。届く限度より遠ければ、届いたらすぐ跳ぶ。</param>
        public HuntBot(int side, float from = 9f) => (_side, _from) = (side, from);

        /// <summary>1コマ分の操作を入れる。跳んだら true。</summary>
        public bool Play(CatDirector d, float dt)
        {
            var mouse = d.Hunt.Mouse;
            bool alert = mouse.Now == Mouse.Act.Listening || mouse.Now == Mouse.Act.Watching;
            _warned = alert ? _warned + dt : 0f;
            bool still = mouse.Now == Mouse.Act.Nibbling || mouse.Now == Mouse.Act.Cowering || mouse.Now == Mouse.Act.Frozen;
            _calm = still ? _calm + dt : 0f;
            d.Creeping = mouse.Present;
            bool stop = _warned > Reaction || (alert && d.Move == 0) || mouse.Now == Mouse.Act.Held || mouse.Now == Mouse.Act.Coming || mouse.Now == Mouse.Act.Fleeing;
            if (still && _calm < Reaction && d.Move == 0) stop = true;
            bool reach = still && _calm > Reaction && d.Hunt.InReach(d.Body, d.Motion)
                && (mouse.X - d.Body.X) * _side < _from;
            d.Move = stop || reach ? 0 : _side;
            return reach && d.Jump();
        }
    }
}
