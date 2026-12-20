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
            });
            _lastViewTime = -1f;
        }

        void Update()
        {
            if (!Application.isPlaying || _director == null) return;
            if (Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.Space)) _director.Jump();
            _director.Advance(Mathf.Min(Time.deltaTime, 0.1f));
            // 景色はくり返さないので、撮影した区間の端まで行ったら頭に戻る（仮）
            if (_director.CameraPosition.x > _cloud.TrackMaxX - 1.5f) Restart();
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
            view.ShutterTravel = kmh / 3.6f / shutter;
            view.Now = _director.Time;
            _sprites.Clear();
            _director.Sprites(_sprites, view.Position.y);
            if (_blit != null && sceneScale < 0.999f) SplatDraw.RenderSplit(_cloud, _splat, _sprite, _blit, _target, view, _sprites, sceneScale);
            else SplatDraw.Render(_cloud, _splat, _sprite, _target, view, _sprites);
            Drawn = SplatDraw.LastDrawn;
        }
    }
}
