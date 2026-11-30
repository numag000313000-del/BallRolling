using System.Collections;
using System.Diagnostics;
using TMPro;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Image = UnityEngine.UI.Image;

public class WorldManager : MonoBehaviour
{
    [System.Serializable]
    public class WorldPreset
    {
        public string title;
        public string subtitle;
        public FractalTerrainType terrainType;
        public int iterations = 4;

        [Header("Spawn Search")]
        public Vector3 spawnHint = new Vector3(0f, 10f, 0f);
        public float searchMinY = -40f;
        public float searchMaxY = 45f;

        [Header("Sun & Atmosphere")]
        public Vector3 sunEulerAngles = new Vector3(42f, -35f, 0f);
        public Color sunLightColor = Color.white;
        public float sunIntensity = 1.0f;

        public Color paletteLow;
        public Color paletteMid;
        public Color paletteHigh;
        public Color skyZenith;
        public Color skyHorizon;
        public Color abyssFog;
        public float fogDensity = 0.0012f;
        public float volumetricIntensity = 0.45f;
    }

    [Header("シーン参照")]
    [SerializeField] private Rigidbody playerRb;
    [SerializeField] private PlayerController playerController;
    [SerializeField] private VoxelColliderManager colliderManager;
    [SerializeField] private CinemachineCamera freeLookCamera;
    [SerializeField] private Light directionalLight;
    [SerializeField] private LightShardManager shardManager;
    [SerializeField] private WorldBgmManager bgmManager;

    [Header("トランジション設定")]
    [SerializeField] private float fadeOutDuration = 0.35f;
    [SerializeField] private float holdBlackDuration = 0.08f;
    [SerializeField] private float fadeInDuration = 0.55f;
    [SerializeField] private float bannerHoldDuration = 2.4f;
    [SerializeField] private int startingWorldIndex = 0;
    [SerializeField] private float fallRecoveryY = -132f;

    [Header("ワールドプリセット")]
    [SerializeField] private WorldPreset[] presets;

    private int currentWorldIndex = -1;
    private bool isTransitioning = false;
    private bool isMenuOpen = false;

    private CinemachineInputAxisController cameraInputController;

    private CanvasGroup fadeGroup;
    private CanvasGroup menuGroup;
    private CanvasGroup bannerGroup;
    private TextMeshProUGUI bannerTitleText;
    private TextMeshProUGUI bannerSubText;
    private Image[] cardBorders;

    private Coroutine bannerCoroutine;

    private SfxManager sfxManager;

    private void Reset()
    {
        presets = CreateDefaultPresets();
    }

    private void Awake()
    {
        if (shardManager == null)
        {
            shardManager = FindFirstObjectByType<LightShardManager>();
        }
        if (presets == null || presets.Length == 0)
        {
            presets = CreateDefaultPresets();
        }
        if (bgmManager == null)
        {
            bgmManager = FindFirstObjectByType<WorldBgmManager>();
        }

        // Inspector未設定時の自動補完
        if (playerController == null)
        {
            playerController = FindFirstObjectByType<PlayerController>();
        }
        if (playerRb == null && playerController != null)
        {
            playerRb = playerController.GetComponent<Rigidbody>();
        }
        if (colliderManager == null)
        {
            colliderManager = FindFirstObjectByType<VoxelColliderManager>();
        }
        if (freeLookCamera == null)
        {
            freeLookCamera = FindFirstObjectByType<CinemachineCamera>();
        }
        if (directionalLight == null)
        {
            directionalLight = RenderSettings.sun;
        }
        if (freeLookCamera != null)
        {
            cameraInputController = freeLookCamera.GetComponent<CinemachineInputAxisController>();
        }

        sfxManager = FindFirstObjectByType<SfxManager>();
        BuildOverlayUI();
    }

    private void Start()
    {
        int index = Mathf.Clamp(startingWorldIndex, 0, presets.Length - 1);
        ApplyWorldImmediate(index);
        ShowBanner(presets[index]);
        if (bgmManager != null)
        {
            bgmManager.PlayInitialWorld(index);
        }
        SetMenuOpen(false);
    }

    private void Update()
    {
        // 万が一安全床の下へ抜けた場合は自動でリスポーン
        if (!isTransitioning && playerRb != null && currentWorldIndex >= 0 && playerRb.position.y < fallRecoveryY)
        {
            StartCoroutine(TransitionRoutine(currentWorldIndex));
            return;
        }

        Keyboard kb = Keyboard.current;
        if (kb == null) return;

        if (!isTransitioning)
        {
            if (kb.tabKey.wasPressedThisFrame || kb.mKey.wasPressedThisFrame)
            {
                SetMenuOpen(!isMenuOpen);
            }
            else if (kb.escapeKey.wasPressedThisFrame && isMenuOpen)
            {
                SetMenuOpen(false);
            }
            else if (kb.digit1Key.wasPressedThisFrame && presets.Length > 0)
            {
                SwitchWorld(0);
            }
            else if (kb.digit2Key.wasPressedThisFrame && presets.Length > 1)
            {
                SwitchWorld(1);
            }
            else if (kb.digit3Key.wasPressedThisFrame && presets.Length > 2)
            {
                SwitchWorld(2);
            }
            else if (kb.rKey.wasPressedThisFrame && currentWorldIndex >= 0)
            {
                StartCoroutine(TransitionRoutine(currentWorldIndex));
            }
        }
    }

    public void SwitchWorld(int index)
    {
        if (isTransitioning || index < 0 || index >= presets.Length) return;

        if (index == currentWorldIndex)
        {
            SetMenuOpen(false);
            return;
        }

        SetMenuOpen(false);
        sfxManager?.PlayUiConfirm();
        StartCoroutine(TransitionRoutine(index));
    }

    private IEnumerator TransitionRoutine(int targetIndex)
    {
        isTransitioning = true;
        SetGameplayInputEnabled(false);

        if (playerRb != null)
        {
            playerRb.linearVelocity = Vector3.zero;
            playerRb.angularVelocity = Vector3.zero;
            playerRb.isKinematic = true;
        }

        if (bgmManager != null)
        {
            bgmManager.BeginWorldFadeOut(targetIndex, fadeOutDuration);
            sfxManager?.PlayWorldShift();
        }

        yield return FadeCanvasGroup(fadeGroup, fadeGroup.alpha, 1f, fadeOutDuration);

        ApplyWorldImmediate(targetIndex);
        if (bgmManager != null)
        {
            bgmManager.ApplyWorldDuringBlackout(targetIndex);
        }

        yield return new WaitForSecondsRealtime(holdBlackDuration);

        if (playerRb != null)
        {
            playerRb.isKinematic = false;
            playerRb.linearVelocity = Vector3.zero;
            playerRb.angularVelocity = Vector3.zero;
            playerRb.WakeUp();
        }

        SetGameplayInputEnabled(true);
        ShowBanner(presets[targetIndex]);

        if (bgmManager != null)
        {
            bgmManager.BeginWorldFadeIn(targetWorldIndex: targetIndex, duration: fadeInDuration);
        }

        yield return FadeCanvasGroup(fadeGroup, 1f, 0f, fadeInDuration);
        isTransitioning = false;
    }

    private void ApplyWorldImmediate(int index)
    {
        currentWorldIndex = index;
        WorldPreset preset = presets[index];

        FractalField.CurrentTerrainType = preset.terrainType;
        FractalField.CurrentIterations = preset.iterations;

        if (directionalLight != null)
        {
            directionalLight.transform.rotation = Quaternion.Euler(preset.sunEulerAngles);
            directionalLight.color = preset.sunLightColor;
            directionalLight.intensity = preset.sunIntensity;
        }

        FractalVoxelRendererFeature.ApplyWorldTheme(new FractalVoxelRendererFeature.WorldVisualTheme
        {
            paletteLow = preset.paletteLow,
            paletteMid = preset.paletteMid,
            paletteHigh = preset.paletteHigh,
            skyZenith = preset.skyZenith,
            skyHorizon = preset.skyHorizon,
            abyssFog = preset.abyssFog,
            fogDensity = preset.fogDensity,
            volumetricIntensity = preset.volumetricIntensity
        });

        if (playerRb != null)
        {
            bool wasKinematic = playerRb.isKinematic;
            if (!wasKinematic)
            {
                playerRb.linearVelocity = Vector3.zero;
                playerRb.angularVelocity = Vector3.zero;
            }
            playerRb.isKinematic = true;

            float vSize = colliderManager != null ? colliderManager.VoxelSize : 0.25f;
            Vector3 oldPos = playerRb.transform.position;
            Vector3 spawnPos = FractalField.FindSafeSpawnPosition(
                preset.spawnHint,
                preset.searchMinY,
                preset.searchMaxY,
                vSize,
                preset.iterations,
                preset.terrainType
            );

            playerRb.transform.position = spawnPos;
            playerRb.position = spawnPos;
            Physics.SyncTransforms();

            if (freeLookCamera != null)
            {
                freeLookCamera.OnTargetObjectWarped(playerRb.transform, spawnPos - oldPos);
            }

            if (colliderManager != null)
            {
                colliderManager.ForceRebuildImmediate();
            }

            playerRb.isKinematic = wasKinematic;
            UnityEngine.Debug.Log($"[WorldManager] Warped to {preset.title} at {spawnPos}");
        }
        else if (colliderManager != null)
        {
            colliderManager.ForceRebuildImmediate();
        }

        FractalVoxelRendererFeature.RequestHistoryReset();

        if (shardManager != null)
        {
            Vector3 anchor = playerRb != null ? playerRb.position : preset.spawnHint;
            shardManager.SetupWorldShards(preset, anchor);
        }

        UpdateMenuCardHighlight();
    }

    private void SetMenuOpen(bool open)
    {
        bool changed = (isMenuOpen != open);
        isMenuOpen = open;
        if (changed)
        {
            sfxManager?.PlayUiMenuToggle();
        }
        if (menuGroup != null)
        {
            menuGroup.alpha = open ? 1f : 0f;
            menuGroup.interactable = open;
            menuGroup.blocksRaycasts = open;
        }

        SetGameplayInputEnabled(!open);
        Cursor.visible = open;
        Cursor.lockState = open ? CursorLockMode.None : CursorLockMode.Locked;
        UpdateMenuCardHighlight();
    }

    private void SetGameplayInputEnabled(bool enabled)
    {
        if (playerController != null)
        {
            playerController.enabled = enabled;
        }
        if (cameraInputController != null)
        {
            cameraInputController.enabled = enabled;
        }
    }

    private void UpdateMenuCardHighlight()
    {
        if (cardBorders == null) return;
        for (int i = 0; i < cardBorders.Length; i++)
        {
            if (cardBorders[i] != null)
            {
                cardBorders[i].color = (i == currentWorldIndex)
                    ? new Color(1f, 1f, 1f, 0.92f)
                    : new Color(1f, 1f, 1f, 0.22f);
            }
        }
    }

    private void ShowBanner(WorldPreset preset)
    {
        if (bannerGroup == null) return;
        if (bannerCoroutine != null) StopCoroutine(bannerCoroutine);

        bannerTitleText.text = preset.title.ToUpperInvariant();
        bannerSubText.text = preset.subtitle + "   |   [TAB] LOCATIONS   [1-3] FAST TRAVEL   [R] RESPAWN";
        bannerCoroutine = StartCoroutine(BannerRoutine());
    }

    private IEnumerator BannerRoutine()
    {
        yield return FadeCanvasGroup(bannerGroup, bannerGroup.alpha, 1f, 0.45f);
        yield return new WaitForSecondsRealtime(bannerHoldDuration);
        yield return FadeCanvasGroup(bannerGroup, bannerGroup.alpha, 0f, 0.85f);
    }

    private static IEnumerator FadeCanvasGroup(CanvasGroup group, float from, float to, float duration)
    {
        if (group == null) yield break;
        if (duration <= 0.001f)
        {
            group.alpha = to;
            yield break;
        }

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float eased = t * t * (3f - 2f * t);
            group.alpha = Mathf.Lerp(from, to, eased);
            yield return null;
        }
        group.alpha = to;
    }

    private static WorldPreset[] CreateDefaultPresets()
    {
        return new WorldPreset[]
        {
            new WorldPreset
            {
                title = "01  Menger Cathedral",
                subtitle = "Infinite Orthogonal Monolith",
                terrainType = FractalTerrainType.MengerCathedral,
                iterations = 4,
                spawnHint = new Vector3(0f, 4f, 0f),
                searchMinY = -20f,
                searchMaxY = 20f,
                sunEulerAngles = new Vector3(48f, -32f, 0f),
                sunLightColor = new Color(1.0f, 0.98f, 0.94f),
                sunIntensity = 1.0f,
                paletteLow = new Color(0.28f, 0.33f, 0.40f),
                paletteMid = new Color(0.56f, 0.60f, 0.65f),
                paletteHigh = new Color(0.84f, 0.85f, 0.87f),
                skyZenith = new Color(0.10f, 0.28f, 0.68f),
                skyHorizon = new Color(0.55f, 0.72f, 0.88f),
                abyssFog = new Color(0.10f, 0.16f, 0.26f),
                fogDensity = 0.0012f,
                volumetricIntensity = 0.45f
            },
            new WorldPreset
            {
                title = "02 Sandstone Arch Canyon",
                subtitle = "Terraced Mesas & Stone Bridges",
                terrainType = FractalTerrainType.MandelboxCitadel,
                iterations = 4,
                spawnHint = new Vector3(0f, 20f, 0f),
                searchMinY = -50f,
                searchMaxY = 55f,
                sunEulerAngles = new Vector3(22f, -125f, 0f),
                sunLightColor = new Color(1.0f, 0.84f, 0.64f),
                sunIntensity = 1.05f,
                paletteLow = new Color(0.26f, 0.20f, 0.18f),
                paletteMid = new Color(0.62f, 0.48f, 0.38f),
                paletteHigh = new Color(0.86f, 0.77f, 0.66f),
                skyZenith = new Color(0.09f, 0.17f, 0.38f),
                skyHorizon = new Color(0.86f, 0.56f, 0.38f),
                abyssFog = new Color(0.16f, 0.12f, 0.14f),
                fogDensity = 0.0014f,
                volumetricIntensity = 0.75f
            },
            new WorldPreset
            {
                title = "03  Gyroid Cavern",
                subtitle = "Organic Karst Abyss",
                terrainType = FractalTerrainType.GyroidCavern,
                iterations = 4,
                spawnHint = new Vector3(0f, 20f, 0f),
                searchMinY = -60f,
                searchMaxY = 44f,
                sunEulerAngles = new Vector3(62f, 40f, 0f),
                sunLightColor = new Color(0.92f, 0.98f, 1.0f),
                sunIntensity = 0.95f,
                paletteLow = new Color(0.16f, 0.22f, 0.24f),
                paletteMid = new Color(0.42f, 0.46f, 0.44f),
                paletteHigh = new Color(0.68f, 0.70f, 0.65f),
                skyZenith = new Color(0.12f, 0.34f, 0.52f),
                skyHorizon = new Color(0.62f, 0.78f, 0.80f),
                abyssFog = new Color(0.04f, 0.12f, 0.10f),
                fogDensity = 0.0006f,
                volumetricIntensity = 0.4f
            }
        };
    }

    private void BuildOverlayUI()
    {
        GameObject canvasObj = new GameObject("WorldTransitionCanvas");
        canvasObj.transform.SetParent(transform, false);

        Canvas canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;

        CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        canvasObj.AddComponent<GraphicRaycaster>();

        GameObject menuObj = CreatePanel("LocationMenu", canvasObj.transform, new Color(0.04f, 0.05f, 0.07f, 0.72f));
        menuGroup = menuObj.AddComponent<CanvasGroup>();
        menuGroup.alpha = 0f;
        menuGroup.interactable = false;
        menuGroup.blocksRaycasts = false;

        TextMeshProUGUI header = CreateText("Header", menuObj.transform, "SELECT LOCATION", 36f, TextAlignmentOptions.Center);
        RectTransform headerRt = header.rectTransform;
        headerRt.anchorMin = new Vector2(0.5f, 0.78f);
        headerRt.anchorMax = new Vector2(0.5f, 0.78f);
        headerRt.sizeDelta = new Vector2(900f, 60f);
        header.characterSpacing = 12f;

        GameObject rowObj = new GameObject("CardsRow");
        rowObj.transform.SetParent(menuObj.transform, false);
        RectTransform rowRt = rowObj.AddComponent<RectTransform>();
        rowRt.anchorMin = new Vector2(0.5f, 0.5f);
        rowRt.anchorMax = new Vector2(0.5f, 0.5f);
        rowRt.sizeDelta = new Vector2(1260f, 260f);

        HorizontalLayoutGroup layout = rowObj.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 36f;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = true;

        cardBorders = new Image[presets.Length];
        for (int i = 0; i < presets.Length; i++)
        {
            int capturedIndex = i;
            WorldPreset p = presets[i];

            GameObject borderObj = new GameObject($"Card_{i}");
            borderObj.transform.SetParent(rowObj.transform, false);
            Image borderImg = borderObj.AddComponent<Image>();
            borderImg.color = new Color(1f, 1f, 1f, 0.22f);
            cardBorders[i] = borderImg;

            Button btn = borderObj.AddComponent<Button>();
            btn.targetGraphic = borderImg;
            btn.onClick.AddListener(() => SwitchWorld(capturedIndex));

            GameObject innerObj = new GameObject("Inner");
            innerObj.transform.SetParent(borderObj.transform, false);
            RectTransform innerRt = innerObj.AddComponent<RectTransform>();
            innerRt.anchorMin = Vector2.zero;
            innerRt.anchorMax = Vector2.one;
            innerRt.offsetMin = new Vector2(2f, 2f);
            innerRt.offsetMax = new Vector2(-2f, -2f);
            Image innerImg = innerObj.AddComponent<Image>();
            innerImg.color = new Color(0.08f, 0.10f, 0.13f, 0.92f);

            GameObject swatchObj = new GameObject("Swatch");
            swatchObj.transform.SetParent(innerObj.transform, false);
            RectTransform swatchRt = swatchObj.AddComponent<RectTransform>();
            swatchRt.anchorMin = new Vector2(0f, 0.72f);
            swatchRt.anchorMax = new Vector2(1f, 1f);
            swatchRt.offsetMin = Vector2.zero;
            swatchRt.offsetMax = Vector2.zero;
            Image swatchImg = swatchObj.AddComponent<Image>();
            swatchImg.color = Color.Lerp(p.skyHorizon, p.paletteHigh, 0.35f);

            TextMeshProUGUI titleTxt = CreateText("Title", innerObj.transform, p.title, 26f, TextAlignmentOptions.Left);
            titleTxt.rectTransform.anchorMin = new Vector2(0f, 0.34f);
            titleTxt.rectTransform.anchorMax = new Vector2(1f, 0.66f);
            titleTxt.rectTransform.offsetMin = new Vector2(24f, 0f);
            titleTxt.rectTransform.offsetMax = new Vector2(-24f, 0f);

            TextMeshProUGUI subTxt = CreateText("Sub", innerObj.transform, p.subtitle, 17f, TextAlignmentOptions.Left);
            subTxt.color = new Color(0.85f, 0.90f, 0.96f, 0.9f);
            subTxt.rectTransform.anchorMin = new Vector2(0f, 0.08f);
            subTxt.rectTransform.anchorMax = new Vector2(1f, 0.36f);
            subTxt.rectTransform.offsetMin = new Vector2(24f, 0f);
            subTxt.rectTransform.offsetMax = new Vector2(-24f, 0f);
        }

        TextMeshProUGUI hint = CreateText("Hint", menuObj.transform, "[CLICK] TRAVEL    [1 / 2 / 3] QUICK SWITCH    [TAB / ESC] CLOSE", 18f, TextAlignmentOptions.Center);
        hint.color = new Color(0.85f, 0.9f, 0.95f, 0.85f);
        hint.rectTransform.anchorMin = new Vector2(0.5f, 0.22f);
        hint.rectTransform.anchorMax = new Vector2(0.5f, 0.22f);
        hint.rectTransform.sizeDelta = new Vector2(1000f, 40f);

        GameObject bannerObj = new GameObject("LocationBanner");
        bannerObj.transform.SetParent(canvasObj.transform, false);
        RectTransform bannerRt = bannerObj.AddComponent<RectTransform>();
        bannerRt.anchorMin = new Vector2(0.5f, 0.14f);
        bannerRt.anchorMax = new Vector2(0.5f, 0.14f);
        bannerRt.sizeDelta = new Vector2(1100f, 110f);
        bannerGroup = bannerObj.AddComponent<CanvasGroup>();
        bannerGroup.alpha = 0f;
        bannerGroup.blocksRaycasts = false;

        bannerTitleText = CreateText("BannerTitle", bannerObj.transform, "", 38f, TextAlignmentOptions.Center);
        bannerTitleText.characterSpacing = 10f;
        bannerTitleText.rectTransform.anchorMin = new Vector2(0f, 0.45f);
        bannerTitleText.rectTransform.anchorMax = new Vector2(1f, 1f);
        bannerTitleText.rectTransform.offsetMin = Vector2.zero;
        bannerTitleText.rectTransform.offsetMax = Vector2.zero;

        bannerSubText = CreateText("BannerSub", bannerObj.transform, "", 18f, TextAlignmentOptions.Center);
        bannerSubText.color = new Color(0.86f, 0.90f, 0.95f, 0.85f);
        bannerSubText.rectTransform.anchorMin = new Vector2(0f, 0f);
        bannerSubText.rectTransform.anchorMax = new Vector2(1f, 0.45f);
        bannerSubText.rectTransform.offsetMin = Vector2.zero;
        bannerSubText.rectTransform.offsetMax = Vector2.zero;

        GameObject fadeObj = CreatePanel("FadeCurtain", canvasObj.transform, new Color(0.02f, 0.03f, 0.04f, 1f));
        fadeGroup = fadeObj.AddComponent<CanvasGroup>();
        fadeGroup.alpha = 0f;
        fadeGroup.blocksRaycasts = false;
    }

    private static GameObject CreatePanel(string name, Transform parent, Color color)
    {
        GameObject obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        RectTransform rt = obj.AddComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        Image img = obj.AddComponent<Image>();
        img.color = color;
        return obj;
    }

    private static TextMeshProUGUI CreateText(string name, Transform parent, string content, float fontSize, TextAlignmentOptions align)
    {
        GameObject obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        TextMeshProUGUI tmp = obj.AddComponent<TextMeshProUGUI>();
        tmp.text = content;
        tmp.fontSize = fontSize;
        tmp.alignment = align;
        tmp.color = Color.white;
        tmp.raycastTarget = false;
        return tmp;
    }
}