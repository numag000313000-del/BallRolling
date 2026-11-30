using System.Collections;
using UnityEngine;

[RequireComponent(typeof(AudioSource))]
public class WorldBgmManager : MonoBehaviour
{
    [System.Serializable]
    public class WorldTrack
    {
        public string label;
        public AudioClip clip;
        [Range(0f, 1f)] public float volume = 0.5f;
        [Range(0.5f, 1.5f)] public float pitch = 1.0f;
    }

    [Header("ワールド別BGM（Element 0: World1 / 1: World2 / 2: World3）")]
    [SerializeField]
    private WorldTrack[] worldTracks = new WorldTrack[]
    {
        new WorldTrack { label = "01 Menger Cathedral", volume = 0.5f, pitch = 1.0f },
        new WorldTrack { label = "02 Sandstone Arch Canyon", volume = 0.5f, pitch = 1.0f },
        new WorldTrack { label = "03 Gyroid Cavern", volume = 0.5f, pitch = 1.0f }
    };

    [Header("フェード設定")]
    [SerializeField] private float initialFadeInDuration = 1.0f;
    [SerializeField] private bool restartIfSameTrackOnRespawn = false;

    private AudioSource audioSource;
    private DepthReverb depthReverb;
    private Coroutine fadeCoroutine;
    private int currentWorldIndex = -1;

    private void Awake()
    {
        audioSource = GetComponent<AudioSource>();
        depthReverb = GetComponent<DepthReverb>();

        // BGM用の2D・ループ設定を強制（距離減衰による無音化を防止）
        audioSource.playOnAwake = false;
        audioSource.loop = true;
        audioSource.spatialBlend = 0f;
        audioSource.volume = 0f;
    }

    // 起動時の初回再生
    public void PlayInitialWorld(int worldIndex)
    {
        ApplyTrackClip(worldIndex, forceRestart: true);
        if (depthReverb != null)
        {
            depthReverb.SetWorldProfile(worldIndex, immediate: true);
        }

        WorldTrack track = GetTrack(worldIndex);
        if (track != null && track.clip != null)
        {
            StartVolumeFade(0f, track.volume, initialFadeInDuration, stopAtZero: false);
        }
    }

    // ワールド切替の暗転開始時に呼ばれる（フェードアウト）
    public void BeginWorldFadeOut(int targetWorldIndex, float duration)
    {
        if (!ShouldSwitchClip(targetWorldIndex))
        {
            return;
        }

        StartVolumeFade(audioSource.volume, 0f, duration, stopAtZero: true);
    }

    // 暗転中のワールド切替完了時に呼ばれる（曲とリバーブ設定を切り替え）
    public void ApplyWorldDuringBlackout(int targetWorldIndex)
    {
        if (depthReverb != null)
        {
            depthReverb.SetWorldProfile(targetWorldIndex, immediate: true);
        }

        if (!ShouldSwitchClip(targetWorldIndex))
        {
            currentWorldIndex = targetWorldIndex;
            return;
        }

        ApplyTrackClip(targetWorldIndex, forceRestart: true);
        audioSource.volume = 0f;
    }

    // 暗転明けのフェードイン開始時に呼ばれる（フェードイン）
    public void BeginWorldFadeIn(int targetWorldIndex, float duration)
    {
        WorldTrack track = GetTrack(targetWorldIndex);
        if (track == null || track.clip == null) return;

        if (!audioSource.isPlaying)
        {
            audioSource.Play();
        }

        StartVolumeFade(audioSource.volume, track.volume, duration, stopAtZero: false);
    }

    private bool ShouldSwitchClip(int targetWorldIndex)
    {
        WorldTrack nextTrack = GetTrack(targetWorldIndex);
        if (nextTrack == null) return false;

        if (targetWorldIndex == currentWorldIndex && !restartIfSameTrackOnRespawn)
        {
            return false;
        }

        if (audioSource.clip == nextTrack.clip && !restartIfSameTrackOnRespawn)
        {
            return false;
        }

        return true;
    }

    private void ApplyTrackClip(int worldIndex, bool forceRestart)
    {
        currentWorldIndex = worldIndex;
        WorldTrack track = GetTrack(worldIndex);

        if (track == null || track.clip == null)
        {
            audioSource.Stop();
            audioSource.clip = null;
            return;
        }

        audioSource.pitch = track.pitch;

        if (audioSource.clip != track.clip || forceRestart)
        {
            audioSource.Stop();
            audioSource.clip = track.clip;
            audioSource.time = 0f;
            audioSource.Play();
        }
        else if (!audioSource.isPlaying)
        {
            audioSource.Play();
        }
    }

    private WorldTrack GetTrack(int worldIndex)
    {
        if (worldTracks == null || worldIndex < 0 || worldIndex >= worldTracks.Length)
        {
            return null;
        }
        return worldTracks[worldIndex];
    }

    private void StartVolumeFade(float from, float to, float duration, bool stopAtZero)
    {
        if (fadeCoroutine != null)
        {
            StopCoroutine(fadeCoroutine);
        }
        fadeCoroutine = StartCoroutine(FadeRoutine(from, to, duration, stopAtZero));
    }

    private IEnumerator FadeRoutine(float from, float to, float duration, bool stopAtZero)
    {
        if (duration <= 0.001f)
        {
            audioSource.volume = to;
            if (stopAtZero && to <= 0.0001f) audioSource.Stop();
            fadeCoroutine = null;
            yield break;
        }

        float elapsed = 0f;
        audioSource.volume = from;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float eased = t * t * (3f - 2f * t);
            audioSource.volume = Mathf.Lerp(from, to, eased);
            yield return null;
        }

        audioSource.volume = to;
        if (stopAtZero && to <= 0.0001f)
        {
            audioSource.Stop();
        }
        fadeCoroutine = null;
    }
}