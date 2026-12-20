using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Window.Core;
using Window.View;

namespace Window.App
{
    /// <summary>
    /// 車窓の1場面。カメラに付ける。景色（3DGS）の中を横に進み、忍者を走る線の上に立て、押したら跳ばせる。
    /// 今は見え方を確かめるための最小の形で、落ちる、障害物、成長はない。
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(Camera))]
    public sealed class RoadStage : MonoBehaviour
    {
        [Header("景色")]
        public TextAsset splatData;
        public Shader splatShader;
        public Shader spriteShader;
        public Shader presentShader;
        public int maxWidth = 1920;

        [Header("見る側（撮影の線からのずれ、m）")]
        public float eyeHeightOffset;
        public float eyeDepthOffset;
        public float startX;
        public float kmh = RoadSpec.SpeedKmh;
        public float shutter = 250f;

        [Header("忍者（Unity の座標、m）")]
        public float lineHeight;
        public float lineDepth;
        public float ninjaHeight = 1.7f;
        [Tooltip("忍者の絵。なければ仮の絵")]
        public Texture2D ninjaArt;
        [Range(0f, 1f)] public float ninjaScreenX = 1f / 3f;

        SplatCloud _cloud;
        Material _splat, _sprite, _present;
        RenderTexture _target;
        Texture2D _ninja;
        bool _ownsNinja;
        GameObject _quad;
        Mesh _quadMesh;
        Camera _camera;
        readonly Runner _runner = new Runner();
        readonly List<SplatSprite> _sprites = new List<SplatSprite>(1);

        /// <summary>今のカメラの x。撮影の道具が場面を決めた位置で撮るのに使う。</summary>
        public float X => startX + (Application.isPlaying ? _runner.Distance : 0f);

        void OnEnable()
        {
            if (splatData == null || splatShader == null || spriteShader == null || presentShader == null) return;
            _camera = GetComponent<Camera>();
            _cloud = new SplatCloud(splatData.GetData<byte>());
            _splat = new Material(splatShader) { hideFlags = HideFlags.HideAndDontSave };
            _sprite = new Material(spriteShader) { hideFlags = HideFlags.HideAndDontSave };
            _present = new Material(presentShader) { hideFlags = HideFlags.HideAndDontSave };
            _ownsNinja = ninjaArt == null;
            _ninja = _ownsNinja ? PlaceholderNinja.Create() : ninjaArt;
            if (_ownsNinja) _ninja.hideFlags = HideFlags.HideAndDontSave;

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

            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        }

        void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            _cloud?.Dispose();
            _cloud = null;
            if (_target != null) _target.Release();
            _target = null;
            foreach (Object o in new Object[] { _quad, _quadMesh, _splat, _sprite, _present, _ownsNinja ? _ninja : null })
                if (o != null) DestroyImmediate(o);
        }

        void Update()
        {
            if (!Application.isPlaying || _cloud == null) return;
            if (Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.Space)) _runner.Jump();
            _runner.Advance(Time.deltaTime, kmh / 3.6f);
        }

        void OnBeginCamera(ScriptableRenderContext context, Camera cam)
        {
            if (cam != _camera || _cloud == null) return;
            int w = Mathf.Min(cam.pixelWidth, maxWidth);
            int h = Mathf.Max(1, Mathf.RoundToInt(w * (float)cam.pixelHeight / cam.pixelWidth));
            if (_target == null || _target.width != w || _target.height != h)
            {
                if (_target != null) _target.Release();
                _target = SplatDraw.CreateTarget(w, h);
                _present.mainTexture = _target;
            }

            // 景色はくり返さないので、撮影した区間の端まで行ったら頭に戻る（仮）
            float span = Mathf.Max(1f, _cloud.TrackMaxX - _cloud.TrackMinX);
            float x = _cloud.TrackMinX + Mathf.Repeat(X - _cloud.TrackMinX, span);
            var eye = new Vector3(x, _cloud.TrackHeight + eyeHeightOffset, _cloud.TrackDepth + eyeDepthOffset);
            var view = SplatView.Level(eye, RoadSpec.HorizontalFovDeg, w, h);
            view.ShutterTravel = kmh / 3.6f / shutter;

            float visible = ViewMath.VisibleWidth(lineDepth - eye.z, RoadSpec.HorizontalFovDeg);
            _sprites.Clear();
            _sprites.Add(new SplatSprite
            {
                Texture = _ninja, Tint = Color.white,
                Position = new Vector3(x + (ninjaScreenX - 0.5f) * visible, lineHeight + _runner.Height, lineDepth),
                Size = new Vector2(ninjaHeight * _ninja.width / _ninja.height, ninjaHeight),
            });
            SplatDraw.Render(_cloud, _splat, _sprite, _target, view, _sprites);
        }
    }
}
