using System.Collections.Generic;
using UnityEngine;

namespace Window.View
{
    /// <summary>MusicPlan の決めた曲を、実際に鳴らす。</summary>
    public sealed class MusicPlayer
    {
        readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>();
        readonly GameObject _go;
        readonly MusicPlan _plan;
        readonly AudioSource[] _sources;
        readonly int[] _starts;
        readonly bool[] _held;

        public MusicPlayer(Transform parent, IEnumerable<AudioClip> clips, MusicPlan plan)
        {
            foreach (var clip in clips) if (clip != null) _clips[clip.name] = clip;
            _plan = plan;
            _go = new GameObject("Music") { hideFlags = HideFlags.HideAndDontSave };
            _go.transform.SetParent(parent, false);
            _starts = new int[plan.Tracks.Length];
            _held = new bool[plan.Tracks.Length];
            _sources = System.Array.ConvertAll(plan.Tracks, t =>
            {
                var s = _go.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.spatialBlend = 0f;
                s.loop = t.Loop;
                s.priority = 0;
                return s;
            });
        }

        /// <summary>MusicPlan を進めた後に呼ぶ。</summary>
        public void Apply()
        {
            for (int i = 0; i < _sources.Length; i++)
            {
                var track = _plan.Tracks[i];
                var source = _sources[i];
                source.volume = track.Volume;
                if (track.Starts != _starts[i])
                {
                    _starts[i] = track.Starts;
                    _held[i] = false;
                    source.Stop();
                    source.clip = track.Name != null && _clips.TryGetValue(track.Name, out var clip) ? clip : null;
                    if (source.clip != null) source.Play();
                }
                // 音が消えている間は、その場で止めておく。戻ったら、続きから鳴る
                else if (!track.Sounding && !_held[i])
                {
                    source.Pause();
                    _held[i] = true;
                }
                else if (track.Sounding && _held[i])
                {
                    source.UnPause();
                    _held[i] = false;
                }
            }
        }

        public void Dispose() => Object.DestroyImmediate(_go);
    }
}
