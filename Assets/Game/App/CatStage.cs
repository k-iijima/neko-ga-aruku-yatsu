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
        float _lastViewTime = -1f, _pressY;
        bool _flicked, _onButton, _wasHissing;
        AudioSource _voice;
        Texture2D _hissIcon;
        const float FlickUp = 0.08f;       // 押したまま、画面の高さのこの割合だけ上へ動かしたら跳ぶ
        readonly List<SplatSprite> _sprites = new List<SplatSprite>(4);

        /// <summary>直前のコマで描いた粒の数（計測用）。</summary>
        public int Drawn { get; private set; }

        void OnEnable()
        {
            if (splatData == null || terrainData == null || laneData == null || splatShader == null || spriteShader == null || presentShader == null) return;
            _camera = GetComponent<Camera>();
            _cloud = new SplatCloud(splatData.GetData<byte>());
            _lane = JsonUtility.FromJson<LaneData>(laneData.text);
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
        }

        void Update()
        {
            if (!Application.isPlaying || _director == null) return;
            ReadInput();
            _director.Advance(Mathf.Min(Time.deltaTime, 0.1f));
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
        /// 画面の右半分を押している間は右へ、左半分なら左へ歩く。離すと止まる。押したまま上へはじくと跳ぶ。
        /// キーボードでは、左右の矢印（A、D）で歩き、スペースか上の矢印で跳ぶ。どれも CatDirector の同じ入口に入れる。
        /// </summary>
        void ReadInput()
        {
            int move = 0;
            if (Input.GetKey(KeyCode.RightArrow) || Input.GetKey(KeyCode.D)) move = 1;
            else if (Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.A)) move = -1;
            if (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.UpArrow)) _director.Jump();
            if (Input.GetKeyDown(KeyCode.M) || Input.GetKeyDown(KeyCode.DownArrow)) _director.Call();
            if (Input.GetKeyDown(KeyCode.H)) _director.Hiss();
            if (Input.GetMouseButtonDown(0))
            {
                _pressY = Input.mousePosition.y;
                _flicked = false;
                // 威嚇のボタンを押したら、その押し方では歩かない
                _onButton = HissButton().Contains(new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y));
                if (_onButton) _director.Call();
            }
            if (Input.GetMouseButton(0) && !_onButton)
            {
                move = Input.mousePosition.x >= Screen.width * 0.5f ? 1 : -1;
                if (!_flicked && Input.mousePosition.y - _pressY > Screen.height * FlickUp)
                {
                    _flicked = true;
                    _director.Jump();
                }
            }
            _director.Move = move;
        }

        /// <summary>威嚇のボタンの場所（画面の右下。左上が原点の画素）。大きさは画面の高さの 16%。</summary>
        Rect HissButton()
        {
            float size = Screen.height * 0.16f, margin = Screen.height * 0.05f;
            return new Rect(Screen.width - size - margin, Screen.height - size - margin, size, size);
        }

        /// <summary>
        /// 声のボタン（ふだんは鳴き、別のネコが近いと威嚇する）。画面に文字を出さない決まりなので、絵だけで示す（開いた口）。
        /// 景色の邪魔にならないように、半透明にする。
        /// </summary>
        void OnGUI()
        {
            if (!Application.isPlaying || _director == null) return;
            if (_hissIcon == null) _hissIcon = HissIcon(128);
            var old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, _director.Motion.Calling ? 0.9f : 0.55f);
            GUI.DrawTexture(HissButton(), _hissIcon);
            GUI.color = old;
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
            _sprites.Clear();
            _director.Sprites(_sprites, view.Position.y);
            if (_blit != null && sceneScale < 0.999f) SplatDraw.RenderSplit(_cloud, _splat, _sprite, _blit, _target, view, _sprites, sceneScale);
            else SplatDraw.Render(_cloud, _splat, _sprite, _target, view, _sprites);
            Drawn = SplatDraw.LastDrawn;
        }
    }
}
