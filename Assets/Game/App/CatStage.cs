using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Window.Core;
using Window.View;

namespace Window.App
{
    /// <summary>
    /// 車窓の1場面を実機で動かす。カメラに付ける。景色（3DGS）の横を車が進み、塀の上をネコが物理で歩く。
    /// 画面を押すとネコが跳ぶ。跳び乗る・降りるは、今は確認用の操縦が決める。
    /// 場面の進め方は CatDirector で、撮影の道具（Shot）と同じ物。
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(Camera))]
    public sealed class CatStage : MonoBehaviour
    {
        [Header("景色")]
        public TextAsset splatData;
        public TextAsset terrainData;
        public TextAsset laneData;
        public Shader splatShader;
        public Shader spriteShader;
        public Shader presentShader;
        public Shader blitShader;
        public int maxWidth = 1920;
        [Tooltip("景色を描く解像度の、画面に対する割合。ネコは画面の解像度で描く")]
        [Range(0.25f, 1f)] public float sceneScale = 0.5f;

        [Header("ネコ（Resources の中のフォルダ）")]
        public string clipsRoot = "Cat";
        public float metersPerPixel = 0.00065f;
        public float catOffset = -0.35f;

        [Header("見る側")]
        public float startX;
        public float kmh = 1.8f;
        public float shutter = 120f;
        public float fovDeg = 40f;
        [Range(0f, 1f)] public float follow = 0.36f;
        public Vector2 sun = new Vector2(35f, 55f);
        public bool autopilot = true;

        [Header("音")]
        public AudioClip meowSound;
        public AudioClip hissSound;
        [Range(0f, 1f)] public float hissVolume = 0.8f;
        public float hissDelay = 0.1f;      // 威嚇を始めてから、口が開くまで（秒）。音はそこで鳴らす
        public float meowDelay = 0.4f;      // 鳴き始めてから声を出すまで（秒）。口が開くのは 0.76秒で、声は頭の 0.35秒が小さい
        public float edgeMargin = 1.5f;
        public bool loopAtEnd = true;

        [Header("塀の肌と電線（なければ使わない）")]
        public Texture2D wallDetail;            // 塀の肌の模様（tools/wall_detail.py）
        public Vector2 wallDetailSize = Vector2.one;   // 模様1枚の、実際の大きさ（m）
        [Range(0f, 1f)] public float wallDetailStrength = 0.5f;
        public TextAsset wireData;              // 描き足す電線（tools/splat_wires.py）

        [Header("別のネコ（Resources の中のフォルダ。屋根の縁がなければ出さない）")]
        public TextAsset roofData;
        public string visitorRoot = "Visitor";
        public float visitorRoofX = -4.0f;      // 待つ屋根の横位置
        public float visitorWallX = -3.4f;      // 塀の上の着地点
        public float visitorTriggerX = -5.4f;   // 主役がここを過ぎたら動き出す

        SplatCloud _cloud;
        TerrainGrid _terrain;
        LaneData _lane;
        CatClips _clips;
        CatDirector _director;
        Material _splat, _sprite, _present, _blit;
        RenderTexture _target;
        GameObject _quad;
        Mesh _quadMesh;
        Camera _camera;
        float _lastViewTime = -1f;
        bool _wasHissing, _stickJumped, _jumpPressed;
        const int NoFinger = -99;
        int _stickFinger = NoFinger;
        Vector2 _stickOrigin, _stickNow;
        AudioSource _voice;
        Texture2D _hissIcon, _jumpIcon, _discIcon;
        readonly List<SplatSprite> _sprites = new List<SplatSprite>(96);
        WireSet _wires;
        static readonly Comparer<SplatSprite> FarFirst = Comparer<SplatSprite>.Create((p, q) => q.Position.z.CompareTo(p.Position.z));

        /// <summary>直前のコマで描いた粒の数（計測用）。</summary>
        public int Drawn { get; private set; }

        void OnEnable()
        {
            if (splatData == null || terrainData == null || laneData == null || splatShader == null || spriteShader == null || presentShader == null) return;
            _camera = GetComponent<Camera>();
            _cloud = new SplatCloud(splatData.GetData<byte>());
            _lane = JsonUtility.FromJson<LaneData>(laneData.text);
            _wires = wireData != null ? new WireSet(JsonUtility.FromJson<WireData>(wireData.text)) : null;
            _clips = CatClips.FromResources(clipsRoot);
            _splat = new Material(splatShader) { hideFlags = HideFlags.HideAndDontSave };
            _sprite = new Material(spriteShader) { hideFlags = HideFlags.HideAndDontSave };
            _present = new Material(presentShader) { hideFlags = HideFlags.HideAndDontSave };
            _blit = blitShader != null ? new Material(blitShader) { hideFlags = HideFlags.HideAndDontSave } : null;

            // 画面いっぱいの板。位置は Present.shader が決めるので、ここでは視界から省かれない大きさにするだけ
            _quadMesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            _quadMesh.SetVertices(new[]
            {
                new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f), new Vector3(0.5f, 0.5f), new Vector3(-0.5f, 0.5f),
            });
            _quadMesh.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
            _quadMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1000f);
            _quad = new GameObject("Present") { hideFlags = HideFlags.HideAndDontSave };
            _quad.transform.SetParent(transform, false);
            _quad.transform.localPosition = new Vector3(0f, 0f, 1f);
            _quad.AddComponent<MeshFilter>().sharedMesh = _quadMesh;
            _quad.AddComponent<MeshRenderer>().sharedMaterial = _present;

            // 音は、ネコの声だけ。聞く側（AudioListener）がなければ、カメラに付ける
            _voice = gameObject.GetComponent<AudioSource>();
            if (_voice == null) _voice = gameObject.AddComponent<AudioSource>();
            _voice.playOnAwake = false;
            _voice.spatialBlend = 0f;
            if (FindFirstObjectByType<AudioListener>() == null) gameObject.AddComponent<AudioListener>();

            Restart();
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        }

        void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            _cloud?.Dispose();
            _cloud = null;
            _director = null;
            if (_target != null) _target.Release();
            _target = null;
            foreach (Object o in new Object[] { _quad, _quadMesh, _splat, _sprite, _present, _blit })
                if (o != null) DestroyImmediate(o);
        }

        /// <summary>場面を頭から始める。当たり判定は読み直す（掘った跡などを元に戻すため）。</summary>
        public void Restart()
        {
            _terrain = TerrainGrid.FromBytes(terrainData.bytes);
            _director = new CatDirector(_terrain, _lane, _clips, new CatDirector.Settings
            {
                Mpp = metersPerPixel, Speed = kmh / 3.6f, CatOffset = catOffset, FovDeg = fovDeg, Follow = follow,
                ToSun = CatDirector.SunDirection(sun.x, sun.y),
                Start = new Vector3(startX, _cloud.TrackHeight, _cloud.TrackDepth), Autopilot = autopilot,
                // 景色のある区間の中だけを歩ける。端では止まる
                MinX = _cloud.TrackMinX + edgeMargin, MaxX = _cloud.TrackMaxX - edgeMargin,
            });
            _lastViewTime = -1f;
            _director.Visitor = Visitor();
        }

        /// <summary>奥の屋根で待つ別のネコ。絵か屋根の縁がなければ null（出さない）。</summary>
        CatVisitor Visitor()
        {
            if (roofData == null || !Application.isPlaying) return null;
            var roofs = JsonUtility.FromJson<RoofData>(roofData.text);
            CatClipData sit = CatClips.Load(visitorRoot + "/sit"), drop = CatClips.Load(visitorRoot + "/drop"),
                up = CatClips.Load(visitorRoot + "/up"), stand = CatClips.Load(visitorRoot + "/stand");
            if (roofs.edges == null || roofs.edges.Length == 0 || sit == null || drop == null || up == null || stand == null) return null;
            float wx = visitorWallX;
            return new CatVisitor(sit, drop, up, stand, metersPerPixel, new CatVisitor.Plan
            {
                Roof = roofs.Nearest(visitorRoofX), Wall = new Vector3(wx, _terrain.GroundBelow(wx, 3f), _lane.At(wx) + 0.05f), TriggerX = visitorTriggerX,
            });
        }

        void Update()
        {
            if (!Application.isPlaying || _director == null) return;
            ReadInput();
            _director.Advance(Mathf.Min(Time.deltaTime, 0.1f));
            // 景色はくり返さないので、右の端まで歩いて、まだ右へ進もうとしていたら、頭に戻る（仮）。右へは歩き続けられる
            if (loopAtEnd && _director.AtEnd > 0 && _director.Move > 0 && _director.Body.Grounded && _director.Body.Maneuver == CatManeuver.None)
            {
                Restart();
                return;
            }
            // 威嚇が始まったら、口が開く頃に声を出す。絵だけ、音だけで伝えない
            bool calling = _director.Motion.Calling;
            if (calling && !_wasHissing)
            {
                bool hiss = _director.Motion.Call == CatClip.Hiss;
                _voice.clip = hiss ? hissSound : meowSound;
                _voice.volume = hissVolume;
                if (_voice.clip != null) _voice.PlayDelayed(hiss ? hissDelay : meowDelay);
            }
            _wasHissing = calling;
        }

        /// <summary>
        /// 左の親指でスティック、右の親指でボタン。
        /// - スティック: 画面の左半分のどこでも、押した所が中心になる。左右に倒している間その向きへ歩き、戻すと止まる。
        ///   上へ倒すと跳ぶ（倒すたびに1回）。
        /// - 右下のボタン: 声（ふだんは鳴き、別のネコが近いと威嚇）。その上のボタン: 跳ぶ。
        /// キーボードは、左右の矢印（A、D）で歩き、スペースか上の矢印で跳び、M か下の矢印で声。
        /// どれも CatDirector の同じ入口に入れる。
        /// </summary>
        void ReadInput()
        {
            int move = 0;
            if (Input.GetKey(KeyCode.RightArrow) || Input.GetKey(KeyCode.D)) move = 1;
            else if (Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.A)) move = -1;
            // 跳ぶのは、押している向きを入れた後にする（跳ぶ向きは、その向きで決まる）
            _jumpPressed = false;
            bool jump = Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.UpArrow);
            if (Input.GetKeyDown(KeyCode.M) || Input.GetKeyDown(KeyCode.DownArrow)) _director.Call();
            if (Input.GetKeyDown(KeyCode.H)) _director.Hiss();

            if (Input.touchCount > 0)
            {
                for (int i = 0; i < Input.touchCount; i++)
                {
                    var touch = Input.GetTouch(i);
                    Press(touch.fingerId, touch.position, touch.phase == TouchPhase.Began,
                        touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled);
                }
            }
            else if (Input.GetMouseButton(0) || Input.GetMouseButtonUp(0))
            {
                Press(-1, Input.mousePosition, Input.GetMouseButtonDown(0), Input.GetMouseButtonUp(0));
            }
            jump |= _jumpPressed;
            if (_stickFinger != NoFinger)
            {
                Vector2 lean = _stickNow - _stickOrigin;
                float dead = StickRadius() * 0.25f;
                // ほぼ真上に倒したときの小さな左右のぶれは、向きとして読まない（跳ぶつもりが振り向きになる）
                bool upright = lean.y > Mathf.Abs(lean.x) * 2f;
                if (lean.x > dead && !upright) move = 1;
                else if (lean.x < -dead && !upright) move = -1;
                // 上へ倒したら跳ぶ。戻すまで、もう一度は跳ばない。斜め上なら、その向きへ跳ぶ
                bool up = lean.y > StickRadius() * 0.6f && lean.y > Mathf.Abs(lean.x);
                if (up && !_stickJumped) jump = true;
                _stickJumped = up;
            }
            _director.Move = move;
            if (jump) _director.Jump();
        }

        /// <summary>1本の指（かマウス）の押し方を受ける。位置は画面の画素（左下が原点）。</summary>
        void Press(int finger, Vector2 at, bool began, bool ended)
        {
            var gui = new Vector2(at.x, Screen.height - at.y);
            if (began)
            {
                if (HissButton().Contains(gui)) _director.Call();
                else if (JumpButton().Contains(gui)) _jumpPressed = true;
                else if (at.x < Screen.width * 0.5f && _stickFinger == NoFinger)
                {
                    _stickFinger = finger;
                    _stickOrigin = _stickNow = at;
                    _stickJumped = false;
                }
            }
            if (finger != _stickFinger) return;
            _stickNow = at;
            if (ended) _stickFinger = NoFinger;
        }

        float StickRadius() => Screen.height * 0.13f;

        /// <summary>声のボタンの場所（画面の右下。左上が原点の画素）。大きさは画面の高さの 16%。</summary>
        Rect HissButton()
        {
            float size = Screen.height * 0.16f, margin = Screen.height * 0.05f;
            return new Rect(Screen.width - size - margin, Screen.height - size - margin, size, size);
        }

        /// <summary>跳ぶボタンの場所（声のボタンの左上）。</summary>
        Rect JumpButton()
        {
            Rect voice = HissButton();
            return new Rect(voice.x - voice.width * 1.15f, voice.y - voice.height * 0.55f, voice.width, voice.height);
        }

        /// <summary>
        /// スティックとボタンを描く。画面に文字を出さない決まりなので、絵だけで示す（開いた口、上向きの矢印）。
        /// 景色の邪魔にならないように、半透明にする。スティックは、押している間だけ出す。
        /// </summary>
        void OnGUI()
        {
            if (!Application.isPlaying || _director == null) return;
            if (_hissIcon == null)
            {
                _hissIcon = HissIcon(128);
                _jumpIcon = Disc(128, true);
                _discIcon = Disc(128, false);
            }
            var old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, _director.Motion.Calling ? 0.9f : 0.55f);
            GUI.DrawTexture(HissButton(), _hissIcon);
            GUI.color = new Color(1f, 1f, 1f, 0.55f);
            GUI.DrawTexture(JumpButton(), _jumpIcon);
            if (_stickFinger != NoFinger)
            {
                float r = StickRadius();
                var centre = new Vector2(_stickOrigin.x, Screen.height - _stickOrigin.y);
                Vector2 lean = Vector2.ClampMagnitude(_stickNow - _stickOrigin, r);
                var knob = centre + new Vector2(lean.x, -lean.y);
                GUI.color = new Color(1f, 1f, 1f, 0.35f);
                GUI.DrawTexture(new Rect(centre.x - r, centre.y - r, r * 2f, r * 2f), _discIcon);
                GUI.color = new Color(1f, 1f, 1f, 0.7f);
                GUI.DrawTexture(new Rect(knob.x - r * 0.45f, knob.y - r * 0.45f, r * 0.9f, r * 0.9f), _discIcon);
            }
            GUI.color = old;
        }

        /// <summary>丸い板。arrow なら、上向きの矢印（跳ぶ）を入れる。</summary>
        static Texture2D Disc(int n, bool arrow)
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f, r = Mathf.Sqrt(u * u + v * v);
                    float disc = Mathf.Clamp01((1f - r) * n * 0.5f);
                    float ring = Mathf.Clamp01((0.06f - Mathf.Abs(r - 0.92f)) * n * 0.5f);
                    float a = Mathf.Max(disc * 0.35f, ring * disc);
                    byte c = 255;
                    // 上向きの矢印: 三角の頭と、短い軸
                    bool head = v > 0.05f && v < 0.55f && Mathf.Abs(u) < (0.55f - v) * 0.9f;
                    bool shaft = v > -0.5f && v <= 0.05f && Mathf.Abs(u) < 0.14f;
                    if (arrow && (head || shaft)) { a = disc * 0.85f; c = 40; }
                    px[y * n + x] = new Color32(c, c, c, (byte)(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false);
            return tex;
        }

        static Texture2D HissIcon(int n)
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f, r = Mathf.Sqrt(u * u + v * v);
                    float disc = Mathf.Clamp01((1f - r) * n * 0.5f);
                    float ring = Mathf.Clamp01((0.06f - Mathf.Abs(r - 0.92f)) * n * 0.5f);
                    // 開いた口: 横長の楕円。その中に、上から2本、下から2本の牙
                    bool mouth = u * u / 0.36f + v * v / 0.16f < 1f;
                    float ax = Mathf.Abs(u);
                    // 鳴いている口。牙は描かない（ふだんは鳴くボタンで、怖い絵にしない）。下に舌を入れる
                    bool upper = false;
                    bool lower = mouth && v < -0.08f && ax * ax / 0.10f + (v + 0.40f) * (v + 0.40f) / 0.09f < 1f;
                    float a = disc * 0.35f;
                    byte c = 255;
                    if (mouth && !upper && !lower) { a = disc * 0.85f; c = 40; }
                    if (ring > 0f) { a = Mathf.Max(a, ring * disc); c = 255; }
                    px[y * n + x] = new Color32(c, c, c, (byte)(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false);
            return tex;
        }

        void OnBeginCamera(ScriptableRenderContext context, Camera cam)
        {
            if (cam != _camera || _cloud == null || _director == null) return;
            int w = Mathf.Min(cam.pixelWidth, maxWidth);
            int h = Mathf.Max(1, Mathf.RoundToInt(w * (float)cam.pixelHeight / cam.pixelWidth));
            if (_target == null || _target.width != w || _target.height != h)
            {
                if (_target != null) _target.Release();
                _target = SplatDraw.CreateTarget(w, h);
                _present.mainTexture = _target;
            }
            float dt = _lastViewTime < 0f ? 0f : _director.Time - _lastViewTime;
            _lastViewTime = _director.Time;
            var view = _director.View(w, h, dt);
            view.ShutterTravel = _director.CameraSpeed / shutter;
            view.Now = _director.Time;
            if (wallDetail != null && wallDetailStrength > 0f)
            {
                view.Detail = wallDetail;
                view.DetailDepth = _lane.At(_director.Body.X);
                view.DetailBand = 0.3f;
                view.DetailStrength = wallDetailStrength;
                view.DetailSize = wallDetailSize;
            }
            _sprites.Clear();
            _director.Sprites(_sprites, view.Position.y);
            if (_wires != null)
            {
                _wires.Sprites(_sprites);
                _sprites.Sort(FarFirst);
            }
            if (_blit != null && sceneScale < 0.999f) SplatDraw.RenderSplit(_cloud, _splat, _sprite, _blit, _target, view, _sprites, sceneScale);
            else SplatDraw.Render(_cloud, _splat, _sprite, _target, view, _sprites);
            Drawn = SplatDraw.LastDrawn;
        }
    }
}
