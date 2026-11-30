using System;
using UnityEngine;
using UnityEngine.Audio;
using Random = UnityEngine.Random;


public class SfxManager : MonoBehaviour
{
    [Header("Audio Mixer Groups")]
    [SerializeField] private AudioMixerGroup sfxMixerGroup;
    [SerializeField] private AudioMixerGroup uiMixerGroup;

    [Header("01_Shard（取得・コンプリート・3D環境音）")]
    [Tooltip("Cルートの単音ベル等。取得数に応じてペンタトニック音階でピッチが上昇します")]
    [SerializeField] private AudioClip shardPickupMelodic;
    [SerializeField] private AudioClip shardPickupLayer;
    [SerializeField] private AudioClip shardCompleteClip;
    [SerializeField] private AudioClip shardIdleAmbienceLoop;
    [Range(0f, 1f)][SerializeField] private float shardPickupVolume = 0.75f;
    [Range(0f, 1f)][SerializeField] private float shardCompleteVolume = 0.85f;
    [Range(0f, 1f)][SerializeField] private float shardAmbienceVolume = 0.35f;
    [SerializeField] private float shardAmbienceMaxDistance = 32f;

    [Header("02_Movement（風切り・転がり・ジャンプ）")]
    [SerializeField] private AudioClip windLoopClip;
    [SerializeField] private AudioClip rollLoopClip;
    [SerializeField] private AudioClip[] jumpClips;
    [Range(0f, 1f)][SerializeField] private float windMaxVolume = 0.55f;
    [SerializeField] private float windStartSpeed = 14f;
    [SerializeField] private float windMaxSpeed = 65f;
    [Range(0f, 1f)][SerializeField] private float rollMaxVolume = 0.45f;
    [SerializeField] private float rollMaxSpeed = 30f;
    [Range(0f, 1f)][SerializeField] private float jumpVolume = 0.6f;

    [Header("03_Impact（着地・衝突：弱/中/強）")]
    [SerializeField] private AudioClip[] landLightClips;
    [SerializeField] private AudioClip[] landMediumClips;
    [SerializeField] private AudioClip[] landHeavyClips;
    [SerializeField] private float minLandSpeed = 2.5f;
    [SerializeField] private float mediumLandSpeed = 12f;
    [SerializeField] private float heavyLandSpeed = 26f;
    [Range(0f, 1f)][SerializeField] private float landMaxVolume = 0.75f;

    [Header("04_ChargeBoost（チャージ・ブレーキ・解放）")]
    [SerializeField] private AudioClip chargeLoopClip;
    [SerializeField] private AudioClip brakeFrictionLoopClip;
    [SerializeField] private AudioClip chargeFullClip;
    [SerializeField] private AudioClip boostReleaseSmallClip;
    [SerializeField] private AudioClip boostReleaseBigClip;
    [Range(0f, 1f)][SerializeField] private float chargeLoopVolume = 0.4f;
    [Range(0f, 1f)][SerializeField] private float brakeLoopVolume = 0.45f;
    [Range(0f, 1f)][SerializeField] private float chargeFullVolume = 0.65f;
    [Range(0f, 1f)][SerializeField] private float boostReleaseVolume = 0.8f;

    [Header("05_Energy（枯渇・全回復）")]
    [SerializeField] private AudioClip energyDepletedClip;
    [SerializeField] private AudioClip energyRecoveredClip;
    [Range(0f, 1f)][SerializeField] private float energyVolume = 0.6f;

    [Header("06_World（ワールド切替）")]
    [SerializeField] private AudioClip worldShiftClip;
    [Range(0f, 1f)][SerializeField] private float worldShiftVolume = 0.65f;

    [Header("07_UI（メニュー・選択・決定）")]
    [SerializeField] private AudioClip uiMenuOpenClip;
    [SerializeField] private AudioClip uiSelectClip;
    [SerializeField] private AudioClip uiConfirmClip;
    [Range(0f, 1f)][SerializeField] private float uiVolume = 0.55f;

    private const int OneShotVoiceCount = 6;
    private AudioSource[] sfxVoices;
    private int nextVoiceIndex = 0;

    private AudioSource uiSource;
    private AudioSource windSource;
    private AudioSource rollSource;
    private AudioSource chargeSource;
    private AudioSource brakeSource;

    private float lastLandSoundTime = -10f;

    // 1/4〜4/4 で上がるメジャーペンタトニック半音オフセット（C, D, E, G, A, C+1oct）
    private static readonly float[] ShardSemitones = { 0f, 2f, 4f, 7f, 9f, 12f };

    private void Awake()
    {
        sfxVoices = new AudioSource[OneShotVoiceCount];
        for (int i = 0; i < OneShotVoiceCount; i++)
        {
            sfxVoices[i] = Create2DSource($"SfxVoice_{i}", sfxMixerGroup, loop: false);
        }

        AudioMixerGroup targetUiGroup = uiMixerGroup != null ? uiMixerGroup : sfxMixerGroup;
        uiSource = Create2DSource("UiVoice", targetUiGroup, loop: false);

        windSource = CreateLoopSource("Loop_Wind", windLoopClip, sfxMixerGroup);
        rollSource = CreateLoopSource("Loop_Roll", rollLoopClip, sfxMixerGroup);
        chargeSource = CreateLoopSource("Loop_Charge", chargeLoopClip, sfxMixerGroup);
        brakeSource = CreateLoopSource("Loop_Brake", brakeFrictionLoopClip, sfxMixerGroup);
    }

    private AudioSource Create2DSource(string childName, AudioMixerGroup group, bool loop)
    {
        GameObject obj = new GameObject(childName);
        obj.transform.SetParent(transform, false);
        AudioSource src = obj.AddComponent<AudioSource>();
        src.playOnAwake = false;
        src.loop = loop;
        src.spatialBlend = 0f;
        src.outputAudioMixerGroup = group;
        return src;
    }

    private AudioSource CreateLoopSource(string childName, AudioClip clip, AudioMixerGroup group)
    {
        AudioSource src = Create2DSource(childName, group, loop: true);
        src.clip = clip;
        src.volume = 0f;
        if (clip != null)
        {
            src.Play();
        }
        return src;
    }

    private void PlayOneShotWithPitch(AudioClip clip, float volume, float pitch)
    {
        if (clip == null || volume <= 0.001f) return;

        AudioSource src = sfxVoices[nextVoiceIndex];
        nextVoiceIndex = (nextVoiceIndex + 1) % OneShotVoiceCount;

        src.pitch = Mathf.Clamp(pitch, 0.25f, 3.0f);
        src.PlayOneShot(clip, volume);
    }

    private static AudioClip PickRandom(AudioClip[] clips)
    {
        if (clips == null || clips.Length == 0) return null;
        return clips[Random.Range(0, clips.Length)];
    }

    // -------------------------------------------------------------------------
    // 01_Shard
    // -------------------------------------------------------------------------
    public void AttachShardAmbience(GameObject shardRoot)
    {
        if (shardRoot == null || shardIdleAmbienceLoop == null) return;

        AudioSource src = shardRoot.AddComponent<AudioSource>();
        src.clip = shardIdleAmbienceLoop;
        src.loop = true;
        src.playOnAwake = false;
        src.spatialBlend = 1.0f; // 3D空間音響
        src.rolloffMode = AudioRolloffMode.Logarithmic;
        src.minDistance = 2.5f;
        src.maxDistance = shardAmbienceMaxDistance;
        src.volume = shardAmbienceVolume;
        src.outputAudioMixerGroup = sfxMixerGroup;
        src.time = Random.Range(0f, Mathf.Max(0.01f, shardIdleAmbienceLoop.length - 0.1f));
        src.Play();
    }

    public void PlayShardPickup(int collectedCount, int totalShards)
    {
        int step = Mathf.Clamp(collectedCount - 1, 0, ShardSemitones.Length - 1);
        float pitch = Mathf.Pow(2f, ShardSemitones[step] / 12f);

        PlayOneShotWithPitch(shardPickupMelodic, shardPickupVolume, pitch);
        PlayOneShotWithPitch(shardPickupLayer, shardPickupVolume * 0.7f, pitch);

        if (collectedCount >= totalShards && shardCompleteClip != null)
        {
            PlayOneShotWithPitch(shardCompleteClip, shardCompleteVolume, 1.0f);
        }
    }

    // -------------------------------------------------------------------------
    // 02_Movement & 04_ChargeBoost（毎フレーム更新する連続ループ音）
    // -------------------------------------------------------------------------
    public void UpdateContinuousAudio(
        float totalSpeed,
        float horizontalSpeed,
        bool isGrounded,
        bool isCharging,
        float chargeNormalized,
        bool isBrakingOnGround)
    {
        float smooth = 1f - Mathf.Exp(-10f * Time.deltaTime);

        // 風切り音
        if (windSource != null && windSource.clip != null)
        {
            float windT = Mathf.InverseLerp(windStartSpeed, windMaxSpeed, totalSpeed);
            float targetVol = windT * windT * windMaxVolume;
            float targetPitch = Mathf.Lerp(0.85f, 1.55f, windT);
            windSource.volume = Mathf.Lerp(windSource.volume, targetVol, smooth);
            windSource.pitch = Mathf.Lerp(windSource.pitch, targetPitch, smooth);
        }

        // 転がり音（接地中のみ）
        if (rollSource != null && rollSource.clip != null)
        {
            float rollT = isGrounded ? Mathf.InverseLerp(0.8f, rollMaxSpeed, horizontalSpeed) : 0f;
            float targetVol = rollT * rollMaxVolume;
            float targetPitch = Mathf.Lerp(0.75f, 1.6f, rollT);
            rollSource.volume = Mathf.Lerp(rollSource.volume, targetVol, smooth);
            rollSource.pitch = Mathf.Lerp(rollSource.pitch, targetPitch, smooth);
        }

        // チャージ音
        if (chargeSource != null && chargeSource.clip != null)
        {
            float targetVol = isCharging ? Mathf.Lerp(0.25f, 1.0f, chargeNormalized) * chargeLoopVolume : 0f;
            float targetPitch = Mathf.Lerp(0.8f, 1.85f, chargeNormalized);
            chargeSource.volume = Mathf.Lerp(chargeSource.volume, targetVol, smooth);
            chargeSource.pitch = Mathf.Lerp(chargeSource.pitch, targetPitch, smooth);
        }

        // 地上ブレーキ摩擦音
        if (brakeSource != null && brakeSource.clip != null)
        {
            float brakeT = isBrakingOnGround ? Mathf.InverseLerp(2.0f, 22.0f, horizontalSpeed) : 0f;
            float targetVol = brakeT * brakeLoopVolume;
            float targetPitch = Mathf.Lerp(0.85f, 1.25f, brakeT);
            brakeSource.volume = Mathf.Lerp(brakeSource.volume, targetVol, smooth);
            brakeSource.pitch = Mathf.Lerp(brakeSource.pitch, targetPitch, smooth);
        }
    }

    public void StopContinuousAudioImmediate()
    {
        if (windSource != null) windSource.volume = 0f;
        if (rollSource != null) rollSource.volume = 0f;
        if (chargeSource != null) chargeSource.volume = 0f;
        if (brakeSource != null) brakeSource.volume = 0f;
    }

    public void PlayJump()
    {
        AudioClip clip = PickRandom(jumpClips);
        PlayOneShotWithPitch(clip, jumpVolume, Random.Range(0.94f, 1.08f));
    }

    // -------------------------------------------------------------------------
    // 03_Impact
    // -------------------------------------------------------------------------
    public void PlayLand(float impactSpeed)
    {
        if (impactSpeed < minLandSpeed) return;
        if (Time.time - lastLandSoundTime < 0.12f) return;
        lastLandSoundTime = Time.time;

        AudioClip clip;
        if (impactSpeed >= heavyLandSpeed && landHeavyClips != null && landHeavyClips.Length > 0)
        {
            clip = PickRandom(landHeavyClips);
        }
        else if (impactSpeed >= mediumLandSpeed && landMediumClips != null && landMediumClips.Length > 0)
        {
            clip = PickRandom(landMediumClips);
        }
        else
        {
            clip = PickRandom(landLightClips);
        }

        float intensity = Mathf.InverseLerp(minLandSpeed, heavyLandSpeed, impactSpeed);
        float vol = Mathf.Lerp(0.25f, 1.0f, intensity) * landMaxVolume;
        float pitch = Mathf.Lerp(1.12f, 0.88f, intensity) + Random.Range(-0.04f, 0.04f);

        PlayOneShotWithPitch(clip, vol, pitch);
    }

    // -------------------------------------------------------------------------
    // 04_ChargeBoost（ワンショット）
    // -------------------------------------------------------------------------
    public void PlayChargeFull()
    {
        PlayOneShotWithPitch(chargeFullClip, chargeFullVolume, 1.0f);
    }

    public void PlayBoostRelease(float chargeNormalized)
    {
        float t = Mathf.Clamp01(chargeNormalized);
        AudioClip clip = (t >= 0.55f && boostReleaseBigClip != null)
            ? boostReleaseBigClip
            : (boostReleaseSmallClip != null ? boostReleaseSmallClip : boostReleaseBigClip);

        float vol = Mathf.Lerp(0.45f, 1.0f, t) * boostReleaseVolume;
        float pitch = Mathf.Lerp(1.15f, 0.92f, t);
        PlayOneShotWithPitch(clip, vol, pitch);
    }

    // -------------------------------------------------------------------------
    // 05_Energy
    // -------------------------------------------------------------------------
    public void PlayEnergyDepleted()
    {
        PlayOneShotWithPitch(energyDepletedClip, energyVolume, 1.0f);
    }

    public void PlayEnergyRecovered()
    {
        PlayOneShotWithPitch(energyRecoveredClip, energyVolume * 0.85f, 1.0f);
    }

    // -------------------------------------------------------------------------
    // 06_World
    // -------------------------------------------------------------------------
    public void PlayWorldShift()
    {
        PlayOneShotWithPitch(worldShiftClip, worldShiftVolume, 1.0f);
    }

    // -------------------------------------------------------------------------
    // 07_UI
    // -------------------------------------------------------------------------
    public void PlayUiMenuToggle()
    {
        if (uiMenuOpenClip != null) uiSource.PlayOneShot(uiMenuOpenClip, uiVolume);
    }

    public void PlayUiSelect()
    {
        if (uiSelectClip != null) uiSource.PlayOneShot(uiSelectClip, uiVolume);
    }

    public void PlayUiConfirm()
    {
        if (uiConfirmClip != null) uiSource.PlayOneShot(uiConfirmClip, uiVolume);
    }
}