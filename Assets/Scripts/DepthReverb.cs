using UnityEngine;
using UnityEngine.Audio;

public class DepthReverb : MonoBehaviour
{
    [System.Serializable]
    public class WorldReverbProfile
    {
        public string label;
        public float minDecay = 0.8f;
        public float maxDecay = 4.5f;
        [Range(-80f, -10f)] public float minSendDb = -38.0f;    // 地表でのリバーブSend下限(dB)
        [Range(-20f, 0f)] public float maxSendDb = -2.0f;       // 最深部でのリバーブSend上限(dB)
        public float roomHF = -1500f;
        public float decayHFRatio = 0.65f;
        [Range(0f, 6f)] public float maxDryReductionDb = 2.0f;  // 最深部で原音を下げる量(dB)
        [Range(0f, 1f)] public float enclosureWeight = 0.45f;   // 天井・壁の囲まれ度合いによる追加残響
    }

    [Header("Audio Mixer")]
    [SerializeField] private AudioMixer audioMixer;
    [SerializeField] private string sendParamName = "BGM_ReverbSend";
    [SerializeField] private string dryVolumeParamName = "BGM_DryVolume";
    [SerializeField] private string decayTimeParamName = "Reverb_DecayTime";
    [SerializeField] private string roomHFParamName = "Reverb_RoomHF";
    [SerializeField] private string decayHFRatioParamName = "Reverb_DecayHFRatio";

    [Header("Player（未設定でも自動取得）")]
    public Transform player;

    [Header("Depth Settings")]
    public float surfaceY = 0f;
    public float deepestY = -125f;
    public float depthExponent = 2f;

    [Header("Spatial Enclosure Settings（SDFによる屋内・洞窟判定）")]
    public bool useSpatialEnclosure = true;
    public float roofProbeHeight = 18f;
    public float wallProbeDistance = 12f;

    [Header("Transition")]
    public float transitionSpeed = 2.5f;

    [Header("ワールド別リバーブプロファイル")]
    [SerializeField]
    private WorldReverbProfile[] worldProfiles = new WorldReverbProfile[]
    {
        // World 1: Menger Cathedral
        new WorldReverbProfile
        {
            label = "01 Menger Cathedral",
            minDecay = 0.9f,
            maxDecay = 4.8f,
            minSendDb = -38.0f,
            maxSendDb = -2.0f,
            roomHF = -1300f,
            decayHFRatio = 0.72f,
            maxDryReductionDb = 2.0f,
            enclosureWeight = 0.48f
        },
        // World 2: Sandstone Arch Canyon
        new WorldReverbProfile
        {
            label = "02 Sandstone Arch Canyon",
            minDecay = 0.6f,
            maxDecay = 3.2f,
            minSendDb = -42.0f,
            maxSendDb = -5.0f,
            roomHF = -1800f,
            decayHFRatio = 0.58f,
            maxDryReductionDb = 1.4f,
            enclosureWeight = 0.35f
        },
        // World 3: Gyroid Cavern
        new WorldReverbProfile
        {
            label = "03 Gyroid Cavern",
            minDecay = 1.2f,
            maxDecay = 5.8f,
            minSendDb = -36.0f,
            maxSendDb = -0.5f,
            roomHF = -2000f,
            decayHFRatio = 0.55f,
            maxDryReductionDb = 2.6f,
            enclosureWeight = 0.60f
        }
    };

    private WorldReverbProfile activeProfile;
    private float currentStrength;

    private void Awake()
    {
        if (player == null)
        {
            PlayerController pc = FindFirstObjectByType<PlayerController>();
            if (pc != null) player = pc.transform;
        }

        if (worldProfiles != null && worldProfiles.Length > 0)
        {
            activeProfile = worldProfiles[0];
        }
    }

    private void Start()
    {
        currentStrength = EvaluateLocationStrength();
        ApplyProfileStaticParams();
        ApplyReverb();
    }

    private void Update()
    {
        if (player == null || activeProfile == null || audioMixer == null) return;

        float targetStrength = EvaluateLocationStrength();
        float t = 1f - Mathf.Exp(-transitionSpeed * Time.deltaTime);
        currentStrength = Mathf.Lerp(currentStrength, targetStrength, t);

        ApplyReverb();
    }

    public void SetWorldProfile(int worldIndex, bool immediate)
    {
        if (worldProfiles == null || worldProfiles.Length == 0) return;
        int clamped = Mathf.Clamp(worldIndex, 0, worldProfiles.Length - 1);
        activeProfile = worldProfiles[clamped];

        ApplyProfileStaticParams();

        if (immediate)
        {
            currentStrength = EvaluateLocationStrength();
            ApplyReverb();
        }
    }

    private void ApplyProfileStaticParams()
    {
        if (audioMixer == null || activeProfile == null) return;

        audioMixer.SetFloat(roomHFParamName, activeProfile.roomHF);
        audioMixer.SetFloat(decayHFRatioParamName, activeProfile.decayHFRatio);
    }

    private float EvaluateLocationStrength()
    {
        if (player == null || activeProfile == null) return 0f;

        float depth = Mathf.InverseLerp(surfaceY, deepestY, player.position.y);
        float depthStrength = Mathf.Pow(depth, depthExponent);

        float enclosureStrength = 0f;
        if (useSpatialEnclosure && activeProfile.enclosureWeight > 0.001f)
        {
            enclosureStrength = EvaluateSpatialEnclosure(player.position) * activeProfile.enclosureWeight;
        }

        return Mathf.Clamp01(Mathf.Max(depthStrength, enclosureStrength) + depthStrength * enclosureStrength * 0.35f);
    }

    private float EvaluateSpatialEnclosure(Vector3 pos)
    {
        int iters = FractalField.CurrentIterations > 0 ? FractalField.CurrentIterations : 4;

        float roofScore = 0f;
        if (FractalField.EvaluateSDF(pos + Vector3.up * (roofProbeHeight * 0.28f), iters) <= 0.25f) roofScore = 1.0f;
        else if (FractalField.EvaluateSDF(pos + Vector3.up * (roofProbeHeight * 0.60f), iters) <= 0.25f) roofScore = 0.7f;
        else if (FractalField.EvaluateSDF(pos + Vector3.up * roofProbeHeight, iters) <= 0.25f) roofScore = 0.4f;

        // 頭上が空に開けている地表では、横の壁だけでリバーブが上がらないよう無効化する
        if (roofScore <= 0f) return 0f;

        int wallHits = 0;
        Vector3[] dirs = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
        float halfDist = wallProbeDistance * 0.5f;

        for (int i = 0; i < dirs.Length; i++)
        {
            if (FractalField.EvaluateSDF(pos + dirs[i] * halfDist, iters) <= 0.25f ||
                FractalField.EvaluateSDF(pos + dirs[i] * wallProbeDistance, iters) <= 0.25f)
            {
                wallHits++;
            }
        }

        float wallScore = wallHits * 0.25f;
        return Mathf.Clamp01(roofScore * 0.65f + wallScore * 0.35f);
    }

    private void ApplyReverb()
    {
        if (audioMixer == null || activeProfile == null) return;

        // 地表(minSendDb)〜最深部(maxSendDb)を直接補間して狙いのdBレンジに収める
        float finalSendDb = Mathf.Lerp(activeProfile.minSendDb, activeProfile.maxSendDb, currentStrength);
        audioMixer.SetFloat(sendParamName, Mathf.Clamp(finalSendDb, -80f, 0f));

        float decay = Mathf.Clamp(Mathf.Lerp(activeProfile.minDecay, activeProfile.maxDecay, currentStrength), 0.1f, 20f);
        audioMixer.SetFloat(decayTimeParamName, decay);

        float dryDb = Mathf.Clamp(-activeProfile.maxDryReductionDb * currentStrength, -80f, 0f);
        audioMixer.SetFloat(dryVolumeParamName, dryDb);
    }
}