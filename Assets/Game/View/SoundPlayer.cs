using System.Collections.Generic;
using UnityEngine;

namespace Window.View
{
    /// <summary>SoundPlan の決めた音を、実際に鳴らす。場面を頭からやり直しても、周りの音は途切れない。</summary>
    public sealed class SoundPlayer
    {
        const int Voices = 12;          // 同時に鳴らせる数。足りなければ、いちばん古い音を止めて使う

        sealed class Voice
        {
            public AudioSource Source;
            public SoundShot Shot;
            public float Age, Length;
        }

        readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>();
        readonly Voice[] _voices = new Voice[Voices];
        readonly GameObject _go;
        readonly AudioSource _town;

        public SoundPlayer(Transform parent, IEnumerable<AudioClip> clips)
        {
            foreach (var clip in clips) if (clip != null) _clips[clip.name] = clip;
            _go = new GameObject("Sound") { hideFlags = HideFlags.HideAndDontSave };
            _go.transform.SetParent(parent, false);
            for (int i = 0; i < Voices; i++) _voices[i] = new Voice { Source = Source() };
            _town = Source();
            _town.loop = true;
            _town.volume = SoundPlan.TownVolume;
            if (_clips.TryGetValue(SoundPlan.Town, out var town))
            {
                _town.clip = town;
                _town.Play();
            }
        }

        AudioSource Source()
        {
            var source = _go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            return source;
        }

        public void Play(SoundShot shot)
        {
            if (!_clips.TryGetValue(shot.Name, out var clip)) return;
            var voice = _voices[0];
            foreach (var v in _voices)
            {
                if (v.Age >= v.Length)
                {
                    voice = v;
                    break;
                }
                if (v.Age > voice.Age) voice = v;
            }
            voice.Shot = shot;
            voice.Age = 0f;
            voice.Length = shot.Delay + clip.length / shot.Pitch;
            voice.Source.Stop();
            voice.Source.clip = clip;
            voice.Source.volume = shot.Volume;
            voice.Source.pitch = shot.Pitch;
            voice.Source.panStereo = shot.Pan;
            if (shot.Delay > 0f) voice.Source.PlayDelayed(shot.Delay);
            else voice.Source.Play();
        }

        public void Advance(float dt)
        {
            foreach (var v in _voices)
            {
                if (v.Age >= v.Length) continue;
                v.Age += dt;
                if (v.Shot.PanTo != v.Shot.Pan) v.Source.panStereo = Mathf.Lerp(v.Shot.Pan, v.Shot.PanTo, v.Age / v.Length);
            }
        }

        public void Dispose() => Object.DestroyImmediate(_go);
    }
}
