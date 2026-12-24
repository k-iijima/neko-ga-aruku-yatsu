using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Window.View;

namespace Window.App
{
    /// <summary>
    /// 開発用。数秒ごとに、1コマにかかった時間をログに出す（画面には何も出さない）。
    /// 実機では `adb logcat -s Unity` で読む。
    /// 重さの切り分け用に、数字キーで条件を変えられる（実機へは `adb shell input keyevent KEYCODE_1`）:
    /// 1/2/3 = 描く幅 1920/1280/960、8 = 時速80km、9 = 止まる（ぶれなし）。
    /// ネコの場面では、4/5/6 = 景色を描く解像度 1.0/0.67/0.5 倍（ネコは画面の解像度のまま）。
    /// 0 = 描き方ごとの重さを自動で測る（約1分半）。ふだんの GPU の時間は、余裕があるとクロックが下がって長く出るので、比べるのに使えない。
    /// 同じ場面を1コマに何回も描いて GPU を休ませず、回数を変えたときの差から、1回あたりの重さを出す。
    /// </summary>
    public sealed class FrameProbe : MonoBehaviour
    {
        public float interval = 3f;
        public int targetFrameRate = 120;

        readonly List<float> _frames = new List<float>(512);
        readonly FrameTiming[] _timing = new FrameTiming[1];
        double _cpuSum, _gpuSum;
        int _timed;
        float _elapsed;

        static void Set(RoadStage stage, int width, float kmh)
        {
            stage.maxWidth = width;
            stage.kmh = kmh;
            Debug.Log($"[Probe] 条件: 幅 {width} 時速 {kmh}");
        }

        static void SetScale(CatStage stage, float scale)
        {
            stage.sceneScale = scale;
            Debug.Log($"[Probe] 条件: 景色の解像度 {scale:F2} 倍");
        }

        static void SetCat(CatStage stage, int width, float shutter)
        {
            stage.maxWidth = width;
            stage.shutter = shutter;
            Debug.Log($"[Probe] 条件: 幅 {width} 露光 1/{shutter:F0}");
        }

        IEnumerator Bench(CatStage stage)
        {
            var pipeline = UniversalRenderPipeline.asset;
            float startX = stage.Now.startX, scale = stage.sceneScale;
            AudioListener.volume = 0f;
            foreach (var (name, wall, lean, heavy, s) in new[]
            {
                ("前", 0, false, true, 0.5f), ("粒を選ぶ", 0, true, true, 0.5f), ("粒を選ぶ+設定", 0, true, false, 0.5f), ("同0.67倍", 0, true, false, 0.67f), ("同1.0倍", 0, true, false, 1f),
                ("次の塀", stage.walls.Length - 1, true, false, 0.5f),
            })
            {
                stage.Now.startX = startX;
                float read = Time.realtimeSinceStartup;
                stage.Select(wall);
                Debug.Log($"[Bench] 塀 {stage.Now.name} を選ぶ {(Time.realtimeSinceStartup - read) * 1000f:F0}ms");
                startX = stage.Now.startX;
                SplatDraw.Lean = lean;
                pipeline.msaaSampleCount = heavy ? 4 : 1;
                pipeline.supportsHDR = heavy;
                pipeline.supportsCameraDepthTexture = heavy;
                stage.sceneScale = s;
                foreach (float x in new[] { -5f, 1f, 4f })
                {
                    stage.Now.startX = x;
                    float before = Time.realtimeSinceStartup;
                    stage.Restart();
                    float restart = (Time.realtimeSinceStartup - before) * 1000f;
                    var ms = new float[2];
                    int[] times = lean ? new[] { 4, 12 } : new[] { 2, 6 };
                    for (int k = 0; k < 2; k++)
                    {
                        stage.renderRepeat = times[k];
                        for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime) yield return null;
                        float sum = 0f;
                        int n = 0;
                        for (; sum < 1.5f; n++, sum += Time.unscaledDeltaTime) yield return null;
                        ms[k] = sum / n * 1000f;
                    }
                    float each = (ms[1] - ms[0]) / (times[1] - times[0]);
                    Debug.Log($"[Bench] {name} x{x:F0}: 景色1回 {each:F2}ms、ほか {ms[0] - each * times[0]:F2}ms（{times[0]}回 {ms[0]:F1}ms、{times[1]}回 {ms[1]:F1}ms）粒 {stage.Drawn} 分け {SplatDraw.LastSplits} 選ぶCPU {SplatDraw.LastPickMs:F2}ms 始め直し {restart:F0}ms");
                }
            }
            stage.renderRepeat = 1;
            stage.Now.startX = startX;
            stage.Select(0);
            stage.sceneScale = scale;
            stage.Restart();
            AudioListener.volume = 1f;
            Debug.Log("[Bench] 終わり");
        }

        void Start()
        {
            QualitySettings.vSyncCount = 0;
            // ブラウザでは、画面の更新に合わせるのをブラウザに任せる
            Application.targetFrameRate = Application.platform == RuntimePlatform.WebGLPlayer ? -1 : targetFrameRate;
            Debug.Log($"[Probe] 起動から {Time.realtimeSinceStartup:F1} 秒で最初の画面");
            Debug.Log($"[Probe] {SystemInfo.deviceModel} / {SystemInfo.graphicsDeviceName} / {SystemInfo.graphicsDeviceType} / 画面 {Screen.width}x{Screen.height} {Screen.currentResolution.refreshRateRatio.value:F0}Hz");
        }

        void Update()
        {
            var stage = GetComponent<RoadStage>();
            if (stage != null)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1)) Set(stage, 1920, stage.kmh);
                if (Input.GetKeyDown(KeyCode.Alpha2)) Set(stage, 1280, stage.kmh);
                if (Input.GetKeyDown(KeyCode.Alpha3)) Set(stage, 960, stage.kmh);
                if (Input.GetKeyDown(KeyCode.Alpha8)) Set(stage, stage.maxWidth, 80f);
                if (Input.GetKeyDown(KeyCode.Alpha9)) Set(stage, stage.maxWidth, 0f);
            }

            var catStage = GetComponent<CatStage>();
            if (catStage != null)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1)) SetCat(catStage, 1920, catStage.shutter);
                if (Input.GetKeyDown(KeyCode.Alpha2)) SetCat(catStage, 1280, catStage.shutter);
                if (Input.GetKeyDown(KeyCode.Alpha3)) SetCat(catStage, 960, catStage.shutter);
                if (Input.GetKeyDown(KeyCode.Alpha0)) StartCoroutine(Bench(catStage));
                if (Input.GetKeyDown(KeyCode.Alpha4)) SetScale(catStage, 1f);
                if (Input.GetKeyDown(KeyCode.Alpha5)) SetScale(catStage, 0.67f);
                if (Input.GetKeyDown(KeyCode.Alpha6)) SetScale(catStage, 0.5f);
                if (Input.GetKeyDown(KeyCode.Alpha8)) SetCat(catStage, catStage.maxWidth, 120f);
                if (Input.GetKeyDown(KeyCode.Alpha9)) SetCat(catStage, catStage.maxWidth, 100000f);     // 露光をほぼ 0 にして、ぶれをなくす
            }

            float dt = Time.unscaledDeltaTime;
            _frames.Add(dt * 1000f);
            _elapsed += dt;
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, _timing) > 0)
            {
                _cpuSum += _timing[0].cpuFrameTime;
                _gpuSum += _timing[0].gpuFrameTime;
                _timed++;
            }
            if (_elapsed < interval) return;

            _frames.Sort();
            float avg = _elapsed * 1000f / _frames.Count;
            float p95 = _frames[Mathf.Min(_frames.Count - 1, (int)(_frames.Count * 0.95f))];
            string gpu = _timed > 0 ? $" cpu {_cpuSum / _timed:F1}ms gpu {_gpuSum / _timed:F1}ms" : "";
            var cat = GetComponent<CatStage>();
            if (cat != null) gpu += $" 描いた粒 {cat.Drawn}";
            Debug.Log($"[Probe] {1000f / avg:F1} fps 平均 {avg:F1}ms 95% {p95:F1}ms 最大 {_frames[_frames.Count - 1]:F1}ms{gpu}");
            _frames.Clear();
            _elapsed = 0f;
            _cpuSum = _gpuSum = 0;
            _timed = 0;
        }
    }
}
