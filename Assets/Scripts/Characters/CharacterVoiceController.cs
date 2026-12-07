using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Viva.Characters.Interactions;

namespace Viva.Characters
{
    /// <summary>
    /// Voice categories adapted from OpenViva 0.2.1's Doll.VoiceLine.
    /// </summary>
    public enum VoiceLine
    {
        ANGRY_GRUMBLE_LONG,
        ANGRY_GRUMBLE_SHORT,
        ANGRY_HEADPAT_A,
        ANGRY_HEADPAT_B,
        ANGRY_LONG,
        ANGRY_SHORT,
        ANGRY_POUT,
        CONFIDENT,
        CONFUSED,
        DISAPPOINTED_SIGH,
        DISAPPOINTED_STARTLE,
        ECSTATIC,
        EFFORT,
        EFFORT_ANGRY,
        EMBARRASSED,
        GIGGLE,
        HEADPAT_HAPPY,
        HEADPAT_RETURN,
        HUMMING,
        HUMPH,
        IMPRESSED,
        IMPRESSED_VERY,
        LAUGH_LONG,
        LAUGH_SHORT,
        MISC_IDLE,
        PEACE,
        REFUSE,
        RELIEF,
        SCARED_SHORT,
        SCREAMING,
        STARTLE_SHORT,
        STOP,
        TROUBLED,
        WHINE_SOFT,
        WIN,
        YAWN_SHORT,
        YAWN_LONG,
        YUMMY
    }

    /// <summary>
    /// Manages character voice sets (shinobu, merida, migi, etc.), non-repeating random clip playback,
    /// and OpenViva 0.2.1-style normalized-time animation voice events.
    /// </summary>
    public class CharacterVoiceController : MonoBehaviour
    {
        private const string VoicesAssetFolder = "Assets/Materials/Dolls/Voices";
        private const string VoicesResourceFolder = "Voices";

        private readonly struct AnimVoiceEvent
        {
            public readonly float normalizedTime;
            public readonly VoiceLine voiceLine;
            public readonly bool bindToCurrentAnim;
            public readonly bool isHeadpatProperSound;

            public AnimVoiceEvent(float normalizedTime, VoiceLine voiceLine, bool bindToCurrentAnim = false, bool isHeadpatProperSound = false)
            {
                this.normalizedTime = normalizedTime;
                this.voiceLine = voiceLine;
                this.bindToCurrentAnim = bindToCurrentAnim;
                this.isHeadpatProperSound = isHeadpatProperSound;
            }
        }

        private sealed class StableSoundRandomizer
        {
            private readonly AudioClip[] _clips;
            private readonly bool[] _used;
            private int _playedCount;

            public int Count => _clips.Length;

            public StableSoundRandomizer(AudioClip[] clips)
            {
                _clips = clips ?? Array.Empty<AudioClip>();
                _used = new bool[_clips.Length];
                _playedCount = 0;
            }

            public AudioClip GetNext()
            {
                if (_clips.Length == 0) return null;
                if (_clips.Length == 1) return _clips[0];

                if (_playedCount >= _used.Length)
                {
                    _playedCount = 0;
                    Array.Clear(_used, 0, _used.Length);
                }

                _playedCount++;
                int index = UnityEngine.Random.Range(0, _used.Length);
                while (_used[index])
                {
                    index++;
                    if (index >= _used.Length) index = 0;
                }

                _used[index] = true;
                return _clips[index];
            }
        }

        // Ordered prefix candidates per VoiceLine so sets with different naming or fewer samples
        // (e.g. shinobu vs merida vs migi) resolve cleanly without silent gaps.
        private static readonly Dictionary<VoiceLine, string[]> VoiceLinePrefixes = new()
        {
            { VoiceLine.ANGRY_GRUMBLE_LONG,   new[] { "angryGrumbleLong", "angryLong" } },
            { VoiceLine.ANGRY_GRUMBLE_SHORT,  new[] { "angryGrumbleShort", "angryShort" } },
            { VoiceLine.ANGRY_HEADPAT_A,      new[] { "angryHeadpatA", "angryPout" } },
            { VoiceLine.ANGRY_HEADPAT_B,      new[] { "angryHeadpatB", "angryHeadpatA", "angryPout" } },
            { VoiceLine.ANGRY_LONG,           new[] { "angryLong", "angryMedium", "angryGrumbleLong" } },
            { VoiceLine.ANGRY_SHORT,          new[] { "angryShort", "angrySnap", "angryGrumbleShort" } },
            { VoiceLine.ANGRY_POUT,           new[] { "angryPout", "angryShort", "humph" } },
            { VoiceLine.CONFIDENT,            new[] { "confident", "impressed" } },
            { VoiceLine.CONFUSED,             new[] { "confused", "thinkingShort", "thinkingshort" } },
            { VoiceLine.DISAPPOINTED_SIGH,    new[] { "disappointedSigh", "troubled", "worry" } },
            { VoiceLine.DISAPPOINTED_STARTLE, new[] { "disappointedStartle", "disappointerStartle", "startleShort" } },
            { VoiceLine.ECSTATIC,             new[] { "ecstatic", "impressedVery", "giggle", "giggleShort" } },
            { VoiceLine.EFFORT,               new[] { "effort", "miscIdle" } },
            { VoiceLine.EFFORT_ANGRY,         new[] { "effortAngry", "angryShort" } },
            { VoiceLine.EMBARRASSED,          new[] { "embarrassed", "embarrassed1_shortened", "embarrassedHandhold", "handholdEmbarrassed" } },
            { VoiceLine.GIGGLE,               new[] { "giggle", "giggleShort", "laughShort" } },
            { VoiceLine.HEADPAT_HAPPY,        new[] { "headpatHappy", "giggle", "giggleShort" } },
            { VoiceLine.HEADPAT_RETURN,       new[] { "headpatReturn", "headpatHappy" } },
            { VoiceLine.HUMMING,              new[] { "humming", "hummingLong", "hummingShort" } },
            { VoiceLine.HUMPH,                new[] { "humph", "angryShort" } },
            { VoiceLine.IMPRESSED,            new[] { "impressed", "impressedVery" } },
            { VoiceLine.IMPRESSED_VERY,       new[] { "impressedVery", "impressed" } },
            { VoiceLine.LAUGH_LONG,           new[] { "laughLong", "laughShort" } },
            { VoiceLine.LAUGH_SHORT,          new[] { "laughShort", "giggle", "giggleShort" } },
            { VoiceLine.MISC_IDLE,            new[] { "miscIdle", "humming", "hummingShort", "yawnShort" } },
            { VoiceLine.PEACE,                new[] { "peace", "giggle", "giggleShort" } },
            { VoiceLine.REFUSE,               new[] { "refuse", "stop", "humph" } },
            { VoiceLine.RELIEF,               new[] { "relief", "miscIdle" } },
            { VoiceLine.SCARED_SHORT,         new[] { "scaredShort", "startleShort" } },
            { VoiceLine.SCREAMING,            new[] { "scream", "screaming" } },
            { VoiceLine.STARTLE_SHORT,        new[] { "startleShort", "scaredShort" } },
            { VoiceLine.STOP,                 new[] { "stop", "refuse", "humph" } },
            { VoiceLine.TROUBLED,             new[] { "troubled", "worry", "disappointedSigh" } },
            { VoiceLine.WHINE_SOFT,           new[] { "whine_soft", "whine", "whineShort", "whine_short" } },
            { VoiceLine.WIN,                  new[] { "win", "ecstatic", "confident" } },
            { VoiceLine.YAWN_SHORT,           new[] { "yawnShort", "yawnLong" } },
            { VoiceLine.YAWN_LONG,            new[] { "yawnLong", "yawnShort" } },
            { VoiceLine.YUMMY,                new[] { "yummy", "eat" } }
        };

        private static readonly Dictionary<int, AnimVoiceEvent[]> RegisteredAnimEvents = new();
        private static readonly HashSet<int> LoopingAnimHashes = new();
        private static bool s_animEventsInitialized;

        // Cache raw clips per voice set folder so switching sets or spawning multiple characters is fast.
        private static readonly Dictionary<string, List<AudioClip>> s_rawSetCache = new(StringComparer.OrdinalIgnoreCase);

        [SerializeField] private string activeVoiceSet = "shinobu";
        [SerializeField] private AudioSource voiceSource;
        [SerializeField] private Animator animator;
        [Tooltip("Minimum seconds a voice clip must play before another animation can interrupt it.")]
        [SerializeField] private float minInterruptSeconds = 0.2f;
        public bool isPreviewMode = false;

        private HeadpatInteraction _headpatInteraction;
        private readonly Dictionary<VoiceLine, StableSoundRandomizer> _randomizers = new();
        private VoiceLine _lastVoiceLine = VoiceLine.HUMPH;
        private bool _bindVoiceToCurrentAnim;
        private Coroutine _stopVoiceCoroutine;
        private float _lastSpeakStartTime = -Mathf.Infinity;

        private int _trackedStateHash;
        private bool _trackedStateIsLoop;
        private AnimVoiceEvent[] _trackedEvents;
        private bool[] _firedEvents;
        private float _prevNormalizedTime;
        private int _prevLoopIndex;
        private float _lastProperHeadpatVoiceTime = -Mathf.Infinity;

        public string ActiveVoiceSet => activeVoiceSet;

        private static void EnsureAnimEventsInitialized()
        {
            if (s_animEventsInitialized) return;
            s_animEventsInitialized = true;

            // Wave / Greet
            Register("stand_wave_happy_right", false,
                new AnimVoiceEvent(0.1f, VoiceLine.GIGGLE, false));

            // Headpatting (matching openviva021 Doll.AnimationManifest.cs)
            Register("stand_headpat_angry_start", false,
                new AnimVoiceEvent(0.1f, VoiceLine.ANGRY_POUT, false));

            Register("stand_headpat_happy_start", false,
                new AnimVoiceEvent(0.05f, VoiceLine.DISAPPOINTED_STARTLE, false));

            Register("stand_headpat_happy_loop", true,
                new AnimVoiceEvent(0.05f, VoiceLine.HEADPAT_HAPPY, false, isHeadpatProperSound: true),
                new AnimVoiceEvent(0.45f, VoiceLine.HEADPAT_HAPPY, false, isHeadpatProperSound: true));

            Register("stand_headpat_angry_brush_away", false,
                new AnimVoiceEvent(0.1f, VoiceLine.ANGRY_LONG, true));

            Register("stand_headpat_climax_to_cancel_left", false,
                new AnimVoiceEvent(0.0f, VoiceLine.ANGRY_LONG, false));

            Register("stand_headpat_climax_to_cancel_right", false,
                new AnimVoiceEvent(0.0f, VoiceLine.ANGRY_LONG, false));

            Register("stand_headpat_climax_to_happy", false,
                new AnimVoiceEvent(0.1f, VoiceLine.ANGRY_HEADPAT_B, false));

            Register("stand_headpat_angry_interrupt", false,
                new AnimVoiceEvent(0.1f, VoiceLine.HUMPH, false));

            Register("stand_headpat_angry_end", false,
                new AnimVoiceEvent(0.0f, VoiceLine.ANGRY_GRUMBLE_LONG, false));

            Register("stand_headpat_satisfaction", false,
                new AnimVoiceEvent(0.0f, VoiceLine.ECSTATIC, false));

            Register("stand_headpat_happy_idle_sad_left", false,
                new AnimVoiceEvent(0.0f, VoiceLine.WHINE_SOFT, false));

            Register("stand_headpat_happy_idle_sad_right", false,
                new AnimVoiceEvent(0.0f, VoiceLine.WHINE_SOFT, false));

            Register("stand_headpat_happy_wanted_more", false,
                new AnimVoiceEvent(0.0f, VoiceLine.DISAPPOINTED_STARTLE, false),
                new AnimVoiceEvent(0.3f, VoiceLine.DISAPPOINTED_SIGH, false));

            // Face Proximity (matching openviva021 Doll.AnimationManifest.cs)
            Register("stand_face_prox_happy_surprise", false,
                new AnimVoiceEvent(0.0f, VoiceLine.SCARED_SHORT, false));

            Register("stand_face_prox_happy_loop", true,
                new AnimVoiceEvent(0.075f, VoiceLine.EMBARRASSED, true),
                new AnimVoiceEvent(0.5f, VoiceLine.MISC_IDLE, false));

            Register("stand_face_prox_angry_surprise", false,
                new AnimVoiceEvent(0.0f, VoiceLine.SCARED_SHORT, false));

            Register("stand_face_prox_angry_loop", true,
                new AnimVoiceEvent(0.112f, VoiceLine.ANGRY_GRUMBLE_SHORT, false),
                new AnimVoiceEvent(0.412f, VoiceLine.ANGRY_GRUMBLE_LONG, false),
                new AnimVoiceEvent(0.837f, VoiceLine.ANGRY_GRUMBLE_LONG, false));

            // Floor recovery (matching openviva021 Doll.AnimationManifest.cs)
            Register("floor_face_down_to_stand", false,
                new AnimVoiceEvent(0.2f, VoiceLine.MISC_IDLE, false));

            Register("floor_face_up_to_stand", false,
                new AnimVoiceEvent(0.2f, VoiceLine.MISC_IDLE, false));
        }

        private static void Register(string stateName, bool isLoop, params AnimVoiceEvent[] events)
        {
            int hash = Animator.StringToHash(stateName);
            RegisteredAnimEvents[hash] = events;
            if (isLoop)
            {
                LoopingAnimHashes.Add(hash);
            }
        }

        public void Initialize(AudioSource source, Animator anim, string defaultVoiceSet = null)
        {
            EnsureAnimEventsInitialized();
            if (source != null) voiceSource = source;
            if (anim != null) animator = anim;
            if (animator == null) animator = GetComponentInChildren<Animator>(true);
            if (voiceSource == null)
            {
                voiceSource = GetComponent<AudioSource>() ?? GetComponentInChildren<AudioSource>(true);
                if (voiceSource == null)
                {
                    voiceSource = gameObject.AddComponent<AudioSource>();
                    voiceSource.spatialBlend = 1.0f;
                    voiceSource.minDistance = 1.0f;
                    voiceSource.maxDistance = 25.0f;
                    voiceSource.rolloffMode = AudioRolloffMode.Linear;
                    voiceSource.playOnAwake = false;
                }
            }
            _headpatInteraction = GetComponent<HeadpatInteraction>();

            string targetSet = !string.IsNullOrEmpty(defaultVoiceSet) ? defaultVoiceSet : activeVoiceSet;
            if (string.IsNullOrEmpty(targetSet)) targetSet = "shinobu";
            SetVoiceSet(targetSet);
        }

        private void Awake()
        {
            EnsureAnimEventsInitialized();
        }

        private void Update()
        {
            if (isPreviewMode) return;
            if (animator == null) animator = GetComponentInChildren<Animator>(true);
            UpdateAnimationVoiceEvents();
        }

        public void SetVoiceSet(string setName)
        {
            if (string.IsNullOrEmpty(setName)) return;

            List<AudioClip> allClips = LoadClipsForSet(setName);
            if (allClips.Count == 0)
            {
                Debug.LogWarning($"[CharacterVoiceController] No clips found for voice set '{setName}'.");
                return;
            }

            activeVoiceSet = setName;
            _randomizers.Clear();

            // Index clips by normalized prefix (letters/underscores before trailing digits)
            var byPrefix = new Dictionary<string, List<AudioClip>>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < allClips.Count; i++)
            {
                AudioClip clip = allClips[i];
                if (clip == null) continue;
                string prefix = StripTrailingDigits(clip.name);
                if (!byPrefix.TryGetValue(prefix, out var list))
                {
                    list = new List<AudioClip>();
                    byPrefix[prefix] = list;
                }
                list.Add(clip);
            }

            foreach (VoiceLine line in Enum.GetValues(typeof(VoiceLine)))
            {
                if (!VoiceLinePrefixes.TryGetValue(line, out string[] candidates)) continue;

                AudioClip[] resolved = null;
                for (int c = 0; c < candidates.Length; c++)
                {
                    if (byPrefix.TryGetValue(candidates[c], out var matched) && matched.Count > 0)
                    {
                        resolved = matched.ToArray();
                        break;
                    }
                }

                _randomizers[line] = new StableSoundRandomizer(resolved);
            }
        }

        public bool IsSpeakingAtAll()
        {
            return voiceSource != null && voiceSource.isPlaying;
        }

        public bool IsSpeaking(VoiceLine line)
        {
            return IsSpeakingAtAll() && _lastVoiceLine == line;
        }

        public AudioClip GetNextVoiceLine(VoiceLine line)
        {
            if (_randomizers.Count == 0 && !string.IsNullOrEmpty(activeVoiceSet))
            {
                SetVoiceSet(activeVoiceSet);
            }

            if (_randomizers.TryGetValue(line, out var randomizer) && randomizer.Count > 0)
            {
                _lastVoiceLine = line;
                return randomizer.GetNext();
            }

            return null;
        }

        public void Speak(VoiceLine line, bool bindToCurrentAnim = false, bool forceInterrupt = false)
        {
            if (voiceSource == null) return;

            if (IsSpeakingAtAll())
            {
                // If the next animation/event requests the exact same voice category, let it finish naturally.
                if (_lastVoiceLine == line)
                {
                    _bindVoiceToCurrentAnim = bindToCurrentAnim;
                    return;
                }

                // Enforce minimum playback duration (e.g. 200ms) before allowing another animation to cut it off.
                if (!forceInterrupt && (Time.time - _lastSpeakStartTime) < minInterruptSeconds)
                {
                    return;
                }
            }

            AudioClip clip = GetNextVoiceLine(line);
            if (clip == null) return;

            if (IsSpeakingAtAll() && voiceSource.clip == clip)
            {
                _bindVoiceToCurrentAnim = bindToCurrentAnim;
                return;
            }

            if (_stopVoiceCoroutine != null)
            {
                StopCoroutine(_stopVoiceCoroutine);
                _stopVoiceCoroutine = null;
                voiceSource.Stop();
            }

            voiceSource.volume = 1.0f;
            _bindVoiceToCurrentAnim = bindToCurrentAnim;
            voiceSource.clip = clip;
            voiceSource.Play();
            _lastSpeakStartTime = Time.time;
        }

        public void StopSpeaking()
        {
            if (voiceSource == null || !voiceSource.isPlaying) return;

            if (_stopVoiceCoroutine != null)
            {
                StopCoroutine(_stopVoiceCoroutine);
                _stopVoiceCoroutine = null;
            }

            _stopVoiceCoroutine = StartCoroutine(StopSpeakingFadeOff());
        }

        private IEnumerator StopSpeakingFadeOff()
        {
            // Ensure at least minInterruptSeconds have played before fading out.
            float elapsed = Time.time - _lastSpeakStartTime;
            if (elapsed < minInterruptSeconds)
            {
                yield return new WaitForSeconds(minInterruptSeconds - elapsed);
            }

            float fadeTime = 0.1f;
            while (fadeTime > 0f && voiceSource != null && voiceSource.isPlaying)
            {
                fadeTime -= Time.deltaTime;
                voiceSource.volume = Mathf.Clamp01(fadeTime / 0.1f);
                yield return null;
            }

            if (voiceSource != null)
            {
                voiceSource.Stop();
                voiceSource.volume = 1.0f;
            }
            _stopVoiceCoroutine = null;
        }

        public void UpdateAnimationVoiceEvents()
        {
            if (animator == null || !animator.isActiveAndEnabled) return;
            EnsureAnimEventsInitialized();

            if (!TryGetActiveRegisteredState(out int stateHash, out float normalizedTime))
            {
                if (_trackedStateHash != 0)
                {
                    OnAnimationStateChanged(0, 0f);
                }
                return;
            }

            if (stateHash != _trackedStateHash)
            {
                OnAnimationStateChanged(stateHash, normalizedTime);
            }

            if (_trackedEvents == null || _trackedEvents.Length == 0) return;

            if (_trackedStateIsLoop)
            {
                int loopIndex = Mathf.FloorToInt(normalizedTime);
                float fracTime = normalizedTime - loopIndex;
                if (loopIndex != _prevLoopIndex)
                {
                    Array.Clear(_firedEvents, 0, _firedEvents.Length);
                    _prevLoopIndex = loopIndex;
                    _prevNormalizedTime = 0f;
                }

                FireEventsInRange(_prevNormalizedTime, fracTime);
                _prevNormalizedTime = fracTime;
            }
            else
            {
                float clamped = Mathf.Clamp01(normalizedTime);
                FireEventsInRange(_prevNormalizedTime, clamped);
                _prevNormalizedTime = clamped;
            }
        }

        private void OnAnimationStateChanged(int newHash, float normalizedTime)
        {
            if (_bindVoiceToCurrentAnim)
            {
                StopSpeaking();
                _bindVoiceToCurrentAnim = false;
            }

            _trackedStateHash = newHash;
            _trackedStateIsLoop = newHash != 0 && LoopingAnimHashes.Contains(newHash);
            _prevNormalizedTime = -0.001f;
            _prevLoopIndex = Mathf.FloorToInt(normalizedTime);

            if (newHash != 0 && RegisteredAnimEvents.TryGetValue(newHash, out var events))
            {
                _trackedEvents = events;
                _firedEvents = new bool[events.Length];
            }
            else
            {
                _trackedEvents = null;
                _firedEvents = null;
            }
        }

        private void FireEventsInRange(float prevTime, float currTime)
        {
            for (int i = 0; i < _trackedEvents.Length; i++)
            {
                if (_firedEvents[i]) continue;

                AnimVoiceEvent ev = _trackedEvents[i];
                if (currTime >= ev.normalizedTime && prevTime < ev.normalizedTime)
                {
                    _firedEvents[i] = true;
                    ExecuteAnimVoiceEvent(ev);
                }
            }
        }

        private void ExecuteAnimVoiceEvent(AnimVoiceEvent ev)
        {
            if (ev.isHeadpatProperSound)
            {
                if (_headpatInteraction == null)
                {
                    _headpatInteraction = GetComponent<HeadpatInteraction>();
                }
                if (_headpatInteraction != null && _headpatInteraction.HeadpatProperValue >= 1.0f &&
                    !IsSpeakingAtAll() && Time.time - _lastProperHeadpatVoiceTime >= 2.5f)
                {
                    _lastProperHeadpatVoiceTime = Time.time;
                    Speak(ev.voiceLine, ev.bindToCurrentAnim);
                }
                return;
            }

            // Inside a looping animation, don't cut off an already-playing clip on subsequent loop events.
            if (_trackedStateIsLoop && IsSpeakingAtAll())
            {
                return;
            }

            Speak(ev.voiceLine, ev.bindToCurrentAnim);
        }

        private bool TryGetActiveRegisteredState(out int stateHash, out float normalizedTime)
        {
            // Check Face (layer 2), then Torso (layer 1), then Legs (layer 0)
            // so layer-0-only animations (e.g. stand_wave_happy_right) and face-layer overrides
            // (e.g. stand_face_prox_*) are both detected accurately.
            int layerCount = animator.layerCount;
            int[] checkOrder = layerCount > 2 ? new[] { 2, 1, 0 }
                             : layerCount > 1 ? new[] { 1, 0 }
                             : new[] { 0 };

            for (int i = 0; i < checkOrder.Length; i++)
            {
                int layer = checkOrder[i];
                AnimatorStateInfo info = animator.IsInTransition(layer)
                    ? animator.GetNextAnimatorStateInfo(layer)
                    : animator.GetCurrentAnimatorStateInfo(layer);

                if (RegisteredAnimEvents.ContainsKey(info.shortNameHash))
                {
                    stateHash = info.shortNameHash;
                    normalizedTime = info.normalizedTime;
                    return true;
                }
            }

            stateHash = 0;
            normalizedTime = 0f;
            return false;
        }

        private static string StripTrailingDigits(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            int end = name.Length;
            while (end > 0 && char.IsDigit(name[end - 1]))
            {
                end--;
            }
            return name.Substring(0, end);
        }

        private static List<AudioClip> LoadClipsForSet(string setName)
        {
            if (s_rawSetCache.TryGetValue(setName, out var cached) && cached.Count > 0)
            {
                return cached;
            }

            var clips = new List<AudioClip>();

#if UNITY_EDITOR
            if (UnityEditor.AssetDatabase.IsValidFolder(VoicesAssetFolder))
            {
                string[] subfolders = UnityEditor.AssetDatabase.GetSubFolders(VoicesAssetFolder);
                for (int i = 0; i < subfolders.Length; i++)
                {
                    if (string.Equals(Path.GetFileName(subfolders[i]), setName, StringComparison.OrdinalIgnoreCase))
                    {
                        string[] guids = UnityEditor.AssetDatabase.FindAssets("t:AudioClip", new[] { subfolders[i] });
                        for (int g = 0; g < guids.Length; g++)
                        {
                            string assetPath = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[g]);
                            AudioClip clip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
                            if (clip != null) clips.Add(clip);
                        }
                        break;
                    }
                }
            }
#endif

            if (clips.Count == 0)
            {
                AudioClip[] resClips = Resources.LoadAll<AudioClip>($"{VoicesResourceFolder}/{setName}");
                if (resClips != null)
                {
                    for (int i = 0; i < resClips.Length; i++)
                    {
                        if (resClips[i] != null) clips.Add(resClips[i]);
                    }
                }
            }

            if (clips.Count > 0)
            {
                s_rawSetCache[setName] = clips;
            }
            return clips;
        }
    }
}
