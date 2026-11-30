using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using TMPro;

public class LightShardManager : MonoBehaviour
{
    private struct TimeOfDayState
    {
        public string phaseName;
        public Vector3 sunEuler;
        public Color sunColor;
        public float sunIntensity;
        public Color skyZenith;
        public Color skyHorizon;
        public Color abyssFog;
        public float fogDensityScale;
        public float volumetricIntensity;
    }

    private class ShardInstance
    {
        public GameObject root;
        public Transform crystal;
        public Transform beam;
        public Vector3 basePos;
        public float phaseOffset;
        public bool collected;
    }

    [Header("参照（未設定でも自動取得）")]
    [SerializeField] private Transform playerTransform;
    [SerializeField] private PlayerController playerController;
    [SerializeField] private VoxelColliderManager colliderManager;
    [SerializeField] private Light directionalLight;

    [Header("配置・取得設定")]
    [SerializeField] private int shardsPerWorld = 4;
    [SerializeField] private float minSpawnRadius = 28f;
    [SerializeField] private float maxSpawnRadius = 115f;
    [SerializeField] private float minSpacingBetweenShards = 32f;
    [SerializeField] private float pickupRadius = 12f;
    [SerializeField] private float beamHeight = 90f;
    [SerializeField] private float timeTransitionDuration = 3.2f;

    private readonly List<ShardInstance> shards = new List<ShardInstance>();
    private Transform shardRoot;
    private Material crystalMat;
    private Material beamMat;

    private FractalVoxelRendererFeature.WorldVisualTheme baseWorldTheme;
    private TimeOfDayState[] timePhases;
    private int collectedCount = 0;

    private Coroutine timeTransitionCoroutine;
    private Coroutine toastCoroutine;

    // 自動生成HUD
    private TextMeshProUGUI counterText;
    private TextMeshProUGUI toastText;
    private CanvasGroup toastGroup;

    private SfxManager sfxManager;

    private void Awake()
    {
        if (playerController == null) playerController = FindFirstObjectByType<PlayerController>();
        if (playerTransform == null && playerController != null) playerTransform = playerController.transform;
        if (colliderManager == null) colliderManager = FindFirstObjectByType<VoxelColliderManager>();
        if (directionalLight == null) directionalLight = RenderSettings.sun;

        GameObject rootObj = new GameObject("LightShardsRoot");
        rootObj.transform.SetParent(transform, false);
        shardRoot = rootObj.transform;

        CreateMaterials();
        BuildHUD();

        sfxManager = FindFirstObjectByType<SfxManager>();
    }

    private void OnEnable()
    {
        if (colliderManager != null)
        {
            colliderManager.OnOriginShifted += HandleOriginShifted;
        }
    }

    private void OnDisable()
    {
        if (colliderManager != null)
        {
            colliderManager.OnOriginShifted -= HandleOriginShifted;
        }
    }

    private void Update()
    {
        if (playerTransform == null || shards.Count == 0) return;

        float t = Time.time;
        Vector3 playerPos = playerTransform.position;

        for (int i = 0; i < shards.Count; i++)
        {
            ShardInstance s = shards[i];
            if (s.collected || s.root == null) continue;

            // 浮遊・回転アニメーション
            float bob = Mathf.Sin(t * 2.2f + s.phaseOffset) * 0.35f;
            s.crystal.localPosition = new Vector3(0f, 1.4f + bob, 0f);
            s.crystal.Rotate(Vector3.up, 55f * Time.deltaTime, Space.World);

            // 取得判定（水平距離 pickupRadius 以内、かつ地面から上空 +12m 以内なら取得）
            Vector3 toPlayer = playerPos - s.basePos;
            float horizDistSq = toPlayer.x * toPlayer.x + toPlayer.z * toPlayer.z;
            if (horizDistSq <= pickupRadius * pickupRadius && toPlayer.y >= -2.0f && toPlayer.y <= 12.0f)
            {
                CollectShard(s);
            }
        }
    }

    public void SetupWorldShards(WorldManager.WorldPreset preset, Vector3 playerSpawnPos)
    {
        ClearShards();
        if (timeTransitionCoroutine != null)
        {
            StopCoroutine(timeTransitionCoroutine);
            timeTransitionCoroutine = null;
        }

        collectedCount = 0;
        baseWorldTheme = FractalVoxelRendererFeature.ActiveTheme;
        timePhases = BuildTimePhases(preset);

        // 初期時間帯（Phase 0）を即時適用
        ApplyTimePhaseImmediate(0);

        float vSize = colliderManager != null ? colliderManager.VoxelSize : 0.25f;
        List<Vector3> placedPositions = new List<Vector3>();

        for (int i = 0; i < shardsPerWorld; i++)
        {
            Vector3 foundPos = FindShardPosition(preset, playerSpawnPos, placedPositions, i, vSize);
            placedPositions.Add(foundPos);
            SpawnShardVisual(foundPos, i);
        }

        UpdateCounterUI();
    }

    private Vector3 FindShardPosition(
        WorldManager.WorldPreset preset,
        Vector3 center,
        List<Vector3> existing,
        int index,
        float voxelSize)
    {
        float baseAngle = (Mathf.PI * 2f * index) / Mathf.Max(1, shardsPerWorld);

        for (int attempt = 0; attempt < 16; attempt++)
        {
            float angle = baseAngle + attempt * 0.42f;
            float dist = Mathf.Lerp(minSpawnRadius, maxSpawnRadius, ((index * 0.37f + attempt * 0.19f) % 1f));
            Vector3 hint = new Vector3(
                center.x + Mathf.Cos(angle) * dist,
                center.y,
                center.z + Mathf.Sin(angle) * dist
            );

            Vector3 candidate = FractalField.FindSafeSpawnPosition(
                hint,
                preset.searchMinY,
                preset.searchMaxY,
                voxelSize,
                preset.iterations,
                preset.terrainType
            );

            bool tooClose = (candidate - center).sqrMagnitude < (minSpawnRadius * 0.6f) * (minSpawnRadius * 0.6f);
            if (!tooClose)
            {
                for (int j = 0; j < existing.Count; j++)
                {
                    if ((candidate - existing[j]).sqrMagnitude < minSpacingBetweenShards * minSpacingBetweenShards)
                    {
                        tooClose = true;
                        break;
                    }
                }
            }

            if (!tooClose) return candidate;
        }

        // フォールバック
        return FractalField.FindSafeSpawnPosition(
            center + new Vector3(Mathf.Cos(baseAngle) * minSpawnRadius, 0f, Mathf.Sin(baseAngle) * minSpawnRadius),
            preset.searchMinY,
            preset.searchMaxY,
            voxelSize,
            preset.iterations,
            preset.terrainType
        );
    }

    private void SpawnShardVisual(Vector3 groundPos, int index)
    {
        GameObject root = new GameObject($"LightShard_{index}");
        root.transform.SetParent(shardRoot, false);
        root.transform.position = groundPos;

        // 発光クリスタル本体（斜め回転したキューブ）
        GameObject crystalObj = GameObject.CreatePrimitive(PrimitiveType.Cube);
        crystalObj.name = "Crystal";
        crystalObj.transform.SetParent(root.transform, false);
        crystalObj.transform.localPosition = new Vector3(0f, 1.4f, 0f);
        crystalObj.transform.localScale = new Vector3(0.85f, 1.25f, 0.85f);
        crystalObj.transform.localRotation = Quaternion.Euler(35f, 45f, 35f);
        Destroy(crystalObj.GetComponent<Collider>());
        crystalObj.GetComponent<Renderer>().sharedMaterial = crystalMat;

        // 上空へ伸びる光の柱（ランドマーク用ビーコン）
        GameObject beamObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        beamObj.name = "LightBeam";
        beamObj.transform.SetParent(root.transform, false);
        beamObj.transform.localPosition = new Vector3(0f, beamHeight * 0.5f, 0f);
        beamObj.transform.localScale = new Vector3(0.28f, beamHeight * 0.5f, 0.28f);
        Destroy(beamObj.GetComponent<Collider>());
        beamObj.GetComponent<Renderer>().sharedMaterial = beamMat;

        sfxManager?.AttachShardAmbience(root);

        shards.Add(new ShardInstance
        {
            root = root,
            crystal = crystalObj.transform,
            beam = beamObj.transform,
            basePos = groundPos,
            phaseOffset = index * 1.3f,
            collected = false
        });
    }

    private void CollectShard(ShardInstance shard)
    {
        shard.collected = true;
        collectedCount++;

        AudioSource amb = shard.root != null ? shard.root.GetComponent<AudioSource>() : null;
        if (amb != null) amb.Stop();
        sfxManager?.PlayShardPickup(collectedCount, shardsPerWorld);

        if (playerController != null)
        {
            playerController.RefillEnergy();
        }

        StartCoroutine(AnimateShardCollect(shard));

        int phaseIdx = Mathf.Clamp(collectedCount, 0, timePhases.Length - 1);
        if (timeTransitionCoroutine != null) StopCoroutine(timeTransitionCoroutine);
        timeTransitionCoroutine = StartCoroutine(TransitionToTimePhase(phaseIdx));

        UpdateCounterUI();

        string msg = collectedCount >= shardsPerWorld
            ? $"ALL SHARDS COLLECTED  —  {timePhases[phaseIdx].phaseName}"
            : $"LIGHT SHIFT  —  {timePhases[phaseIdx].phaseName}";
        ShowToast(msg);
    }

    private IEnumerator AnimateShardCollect(ShardInstance shard)
    {
        if (shard.root == null) yield break;
        float elapsed = 0f;
        const float duration = 0.45f;
        Vector3 startScale = shard.root.transform.localScale;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float ease = 1f - t * t;
            if (shard.root != null)
            {
                shard.root.transform.localScale = new Vector3(startScale.x * ease, startScale.y * (1f + t * 0.5f), startScale.z * ease);
            }
            yield return null;
        }

        if (shard.root != null) Destroy(shard.root);
    }

    private void ApplyTimePhaseImmediate(int index)
    {
        TimeOfDayState target = timePhases[Mathf.Clamp(index, 0, timePhases.Length - 1)];

        if (directionalLight != null)
        {
            directionalLight.transform.rotation = Quaternion.Euler(target.sunEuler);
            directionalLight.color = target.sunColor;
            directionalLight.intensity = target.sunIntensity;
        }

        var theme = baseWorldTheme;
        theme.skyZenith = target.skyZenith;
        theme.skyHorizon = target.skyHorizon;
        theme.abyssFog = target.abyssFog;
        theme.fogDensity = baseWorldTheme.fogDensity * target.fogDensityScale;
        theme.volumetricIntensity = target.volumetricIntensity;

        FractalVoxelRendererFeature.UpdateWorldThemeSmooth(theme);
    }

    private IEnumerator TransitionToTimePhase(int targetIndex)
    {
        TimeOfDayState target = timePhases[targetIndex];

        Quaternion startRot = directionalLight != null ? directionalLight.transform.rotation : Quaternion.Euler(target.sunEuler);
        Quaternion endRot = Quaternion.Euler(target.sunEuler);
        Color startLightCol = directionalLight != null ? directionalLight.color : target.sunColor;
        float startLightInt = directionalLight != null ? directionalLight.intensity : target.sunIntensity;

        var startTheme = FractalVoxelRendererFeature.ActiveTheme;
        float targetFogDensity = baseWorldTheme.fogDensity * target.fogDensityScale;

        float elapsed = 0f;
        while (elapsed < timeTransitionDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / timeTransitionDuration);
            float eased = t * t * (3f - 2f * t);

            if (directionalLight != null)
            {
                directionalLight.transform.rotation = Quaternion.Slerp(startRot, endRot, eased);
                directionalLight.color = Color.Lerp(startLightCol, target.sunColor, eased);
                directionalLight.intensity = Mathf.Lerp(startLightInt, target.sunIntensity, eased);
            }

            var blended = baseWorldTheme;
            blended.skyZenith = Color.Lerp(startTheme.skyZenith, target.skyZenith, eased);
            blended.skyHorizon = Color.Lerp(startTheme.skyHorizon, target.skyHorizon, eased);
            blended.abyssFog = Color.Lerp(startTheme.abyssFog, target.abyssFog, eased);
            blended.fogDensity = Mathf.Lerp(startTheme.fogDensity, targetFogDensity, eased);
            blended.volumetricIntensity = Mathf.Lerp(startTheme.volumetricIntensity, target.volumetricIntensity, eased);

            FractalVoxelRendererFeature.UpdateWorldThemeSmooth(blended);
            yield return null;
        }

        ApplyTimePhaseImmediate(targetIndex);
    }

    private void HandleOriginShifted(Vector3 delta)
    {
        for (int i = 0; i < shards.Count; i++)
        {
            ShardInstance s = shards[i];
            if (s.collected || s.root == null) continue;
            s.basePos += delta;
            s.root.transform.position = s.basePos;
        }
    }

    private void ClearShards()
    {
        for (int i = 0; i < shards.Count; i++)
        {
            if (shards[i].root != null) Destroy(shards[i].root);
        }
        shards.Clear();
    }

    private static TimeOfDayState[] BuildTimePhases(WorldManager.WorldPreset preset)
    {
        float yaw = preset.sunEulerAngles.y;
        return new TimeOfDayState[]
        {
            // Phase 0: 初期状態（爽やかな朝）
            new TimeOfDayState
            {
                phaseName = "MORNING LIGHT",
                sunEuler = new Vector3(36f, yaw, 0f),
                sunColor = new Color(1.0f, 0.96f, 0.90f),
                sunIntensity = 1.0f,
                skyZenith = preset.skyZenith,
                skyHorizon = preset.skyHorizon,
                abyssFog = preset.abyssFog,
                fogDensityScale = 1.0f,
                volumetricIntensity = preset.volumetricIntensity
            },
            // Phase 1: 澄んだ正午
            new TimeOfDayState
            {
                phaseName = "HIGH NOON",
                sunEuler = new Vector3(64f, yaw + 35f, 0f),
                sunColor = new Color(1.0f, 0.99f, 0.97f),
                sunIntensity = 1.08f,
                skyZenith = new Color(0.08f, 0.28f, 0.74f),
                skyHorizon = new Color(0.56f, 0.76f, 0.94f),
                abyssFog = new Color(0.09f, 0.16f, 0.26f),
                fogDensityScale = 0.85f,
                volumetricIntensity = 0.40f
            },
            // Phase 2: 傾き始める午後（長い影）
            new TimeOfDayState
            {
                phaseName = "LATE AFTERNOON",
                sunEuler = new Vector3(26f, yaw + 80f, 0f),
                sunColor = new Color(1.0f, 0.88f, 0.72f),
                sunIntensity = 1.02f,
                skyZenith = new Color(0.10f, 0.22f, 0.52f),
                skyHorizon = new Color(0.84f, 0.66f, 0.48f),
                abyssFog = new Color(0.14f, 0.14f, 0.20f),
                fogDensityScale = 1.05f,
                volumetricIntensity = 0.80f
            },
            // Phase 3: ゴールデンアワー（強い光の筋）
            new TimeOfDayState
            {
                phaseName = "GOLDEN HOUR",
                sunEuler = new Vector3(13f, yaw + 120f, 0f),
                sunColor = new Color(1.0f, 0.72f, 0.45f),
                sunIntensity = 0.98f,
                skyZenith = new Color(0.08f, 0.13f, 0.34f),
                skyHorizon = new Color(0.95f, 0.52f, 0.30f),
                abyssFog = new Color(0.18f, 0.10f, 0.14f),
                fogDensityScale = 1.25f,
                volumetricIntensity = 1.25f
            },
            // Phase 4: 薄明・ブルーアワー（全取得完了）
            new TimeOfDayState
            {
                phaseName = "BLUE HOUR TWILIGHT",
                sunEuler = new Vector3(6f, yaw + 150f, 0f),
                sunColor = new Color(0.92f, 0.62f, 0.55f),
                sunIntensity = 0.82f,
                skyZenith = new Color(0.03f, 0.06f, 0.20f),
                skyHorizon = new Color(0.54f, 0.36f, 0.52f),
                abyssFog = new Color(0.05f, 0.07f, 0.16f),
                fogDensityScale = 1.35f,
                volumetricIntensity = 1.15f
            }
        };
    }

    private void CreateMaterials()
    {
        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
        if (unlit == null) unlit = Shader.Find("Sprites/Default");

        crystalMat = new Material(unlit);
        crystalMat.color = new Color(2.4f, 2.0f, 1.1f, 1f); // HDR発光色

        beamMat = new Material(unlit);
        beamMat.color = new Color(1.6f, 1.8f, 2.4f, 0.32f);
        if (beamMat.HasProperty("_Surface"))
        {
            beamMat.SetFloat("_Surface", 1f); // Transparent
            beamMat.SetFloat("_Blend", 0f);
            beamMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            beamMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One); // 加算合成
            beamMat.SetInt("_ZWrite", 0);
            beamMat.renderQueue = 3000;
        }
    }

    private void BuildHUD()
    {
        GameObject canvasObj = new GameObject("LightShardHUD");
        canvasObj.transform.SetParent(transform, false);

        Canvas canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 90;

        var scaler = canvasObj.AddComponent<UnityEngine.UI.CanvasScaler>();
        scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        // 右上の欠片カウンター
        GameObject countObj = new GameObject("ShardCounter");
        countObj.transform.SetParent(canvasObj.transform, false);
        counterText = countObj.AddComponent<TextMeshProUGUI>();
        counterText.fontSize = 24f;
        counterText.alignment = TextAlignmentOptions.TopRight;
        counterText.color = Color.white;
        counterText.characterSpacing = 4f;
        counterText.raycastTarget = false;
        RectTransform cRt = counterText.rectTransform;
        cRt.anchorMin = new Vector2(1f, 1f);
        cRt.anchorMax = new Vector2(1f, 1f);
        cRt.pivot = new Vector2(1f, 1f);
        cRt.anchoredPosition = new Vector2(-36f, -28f);
        cRt.sizeDelta = new Vector2(520f, 50f);

        // 画面上部中央の時間帯変化トースト
        GameObject toastObj = new GameObject("PhaseToast");
        toastObj.transform.SetParent(canvasObj.transform, false);
        toastGroup = toastObj.AddComponent<CanvasGroup>();
        toastGroup.alpha = 0f;
        toastGroup.blocksRaycasts = false;
        toastText = toastObj.AddComponent<TextMeshProUGUI>();
        toastText.fontSize = 26f;
        toastText.alignment = TextAlignmentOptions.Center;
        toastText.color = new Color(1f, 0.97f, 0.88f, 1f);
        toastText.characterSpacing = 8f;
        toastText.raycastTarget = false;
        RectTransform tRt = toastText.rectTransform;
        tRt.anchorMin = new Vector2(0.5f, 0.86f);
        tRt.anchorMax = new Vector2(0.5f, 0.86f);
        tRt.sizeDelta = new Vector2(1100f, 50f);
    }

    private void UpdateCounterUI()
    {
        if (counterText == null || timePhases == null) return;
        int idx = Mathf.Clamp(collectedCount, 0, timePhases.Length - 1);
        counterText.text = $"SHARDS  {collectedCount} / {shardsPerWorld}   |   {timePhases[idx].phaseName}";
    }

    private void ShowToast(string message)
    {
        if (toastGroup == null) return;
        if (toastCoroutine != null) StopCoroutine(toastCoroutine);
        toastText.text = message;
        toastCoroutine = StartCoroutine(ToastRoutine());
    }

    private IEnumerator ToastRoutine()
    {
        yield return Fade(toastGroup, toastGroup.alpha, 1f, 0.35f);
        yield return new WaitForSecondsRealtime(2.2f);
        yield return Fade(toastGroup, 1f, 0f, 0.8f);
    }

    private static IEnumerator Fade(CanvasGroup g, float from, float to, float duration)
    {
        float e = 0f;
        while (e < duration)
        {
            e += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(e / duration);
            g.alpha = Mathf.Lerp(from, to, t * t * (3f - 2f * t));
            yield return null;
        }
        g.alpha = to;
    }
}