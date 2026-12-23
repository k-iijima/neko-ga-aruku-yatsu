using System;
using System.IO;
using UnityEngine;
using Window.Core;
using Window.View;

namespace Window.App
{
    /// <summary>実機の場面で、狩りの記録、強化の画面、その画面への入力を受け持つ。場面を頭から始め直しても、数は続く。</summary>
    public sealed class HuntStage
    {
        readonly Camera _camera;
        readonly MouseArt _art;
        readonly HuntShow _show;
        readonly HuntNet _net = new HuntNet();
        readonly HuntStore _store = new HuntStore(Path.Combine(Application.persistentDataPath, "hunt.json"));
        MouseHunt _hunt;
        HuntMapView _view;
        bool _held;
        int _round = -1;

        HuntStage(Camera camera, MouseArt art, HuntShow show)
        {
            _camera = camera;
            _art = art;
            _show = show;
            _store.Load(_net);
        }

        /// <summary>絵がなければ null（狩りを出さない）。</summary>
        public static HuntStage Create(Camera camera)
        {
            var art = MouseArt.FromResources("Mouse");
            var show = HuntShow.FromResources("Mouse");
            return art == null || show == null ? null : new HuntStage(camera, art, show);
        }

        public bool MapOpen => _view != null && _view.Open;
        /// <summary>強化の画面を閉じて、場面を頭から始める時。</summary>
        public bool Leaving { get; private set; }

        /// <summary>場面の頭から始める。</summary>
        public MouseHunt Begin(uint seed)
        {
            int streak = _hunt?.Mouse.Streak ?? 0;
            _hunt = new MouseHunt(_art, _show, _net, seed) { Scored = Save };
            // 取ったばかりの強化は、次の1匹で味見できるようにする
            foreach (string id in _net.Fresh)
            {
                if (id == "eyeR" + HuntNet.WoodAt) _hunt.Mouse.Invite(MouseKind.Wood);
                else if (id == "eyeR" + HuntNet.BrownAt) _hunt.Mouse.Invite(MouseKind.Brown);
                else if (id == "pupilR") _hunt.Mouse.Invite(MouseKind.White);
                else if (id == "earL2") _hunt.Mouse.Invite(MouseKind.Roof, true);
            }
            _net.ClearFresh();
            _hunt.Mouse.Carry(_store.Caught, streak, _store.Escaped);
            Leaving = false;
            _round++;
            if (_round == 0) Return();
            return _hunt;
        }

        /// <summary>音楽を決めるための、今の様子。</summary>
        public MusicCue Music(CatBody body)
        {
            var cue = _hunt.Music(body);
            cue.Map = MapOpen;
            cue.Round = _round;
            return cue;
        }

        static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        void Save() => _store.Save(_net, _hunt.Mouse, Now);

        /// <summary>遊ぶのを中断した。ここから、寝ている間の得点を数え始める。</summary>
        public void Leave() => Save();

        /// <summary>
        /// 遊びに戻った。寝ている間の強化があれば、離れていた分の得点を入れる。端末の時計が戻されていれば、何も入れない。
        /// すぐに書くので、続けて閉じても二重には入らない。
        /// </summary>
        public void Return()
        {
            Napped = _store.Left > 0 ? _net.Stats.Napped(Now - _store.Left) : 0;
            if (Napped > 0)
            {
                _net.Earn(Napped);
                _hunt.Gift(Napped);
                _view?.Refresh(_net);
            }
            Save();
        }

        /// <summary>最後に戻ったときに入った得点。</summary>
        public int Napped { get; private set; }
        /// <summary>次の塀へ続けて行ける。</summary>
        public bool Walls => _net.Stats.Walls;

        public void OpenMap()
        {
            Save();
            _view?.Show(_net);
            // 歩くために押していた指を、離して押し直すまで受けない（開いたとたんに、下の点を押さない）
            _held = true;
        }

        /// <summary>1コマ進める。強化の画面を開いていれば true。</summary>
        public bool Update(float dt)
        {
            if (_view == null || _view.Size != new Vector2(Screen.width, Screen.height))
            {
                bool open = MapOpen;
                _view?.Dispose();
                _view = new HuntMapView(_camera, Screen.width, Screen.height);
                if (open) _view.Show(_net);
            }
            _view.Advance(_net, dt);
            if (!_view.Open) return false;
            bool down = Input.touchCount > 0 || Input.GetMouseButton(0);
            if (down && !_held)
            {
                var tap = _view.Press(Input.touchCount > 0 ? Input.GetTouch(Input.touchCount - 1).position : (Vector2)Input.mousePosition, _net);
                if (tap == HuntMapView.Tap.Bought) Save();
                if (tap == HuntMapView.Tap.Go)
                {
                    _view.Hide();
                    Leaving = true;
                }
            }
            _held = down;
            return true;
        }

        public void Dispose()
        {
            _view?.Dispose();
            _view = null;
        }
    }
}
