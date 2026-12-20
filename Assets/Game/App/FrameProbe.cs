using System.Collections.Generic;
using UnityEngine;

namespace Window.App
{
    /// <summary>
    /// 開発用。数秒ごとに、1コマにかかった時間をログに出す（画面には何も出さない）。
    /// 実機では `adb logcat -s Unity` で読む。
    /// 重さの切り分け用に、数字キーで条件を変えられる（実機へは `adb shell input keyevent KEYCODE_1`）:
    /// 1/2/3 = 描く幅 1920/1280/960、8 = 時速80km、9 = 止まる（ぶれなし）。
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

        void Start()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = targetFrameRate;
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
