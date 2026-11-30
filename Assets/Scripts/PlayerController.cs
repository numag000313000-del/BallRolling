using UnityEngine;
using UnityEngine.InputSystem;
using TMPro;
using Unity.Cinemachine;

[RequireComponent(typeof(Rigidbody), typeof(SphereCollider))]
public class PlayerController : MonoBehaviour
{
    private Rigidbody rb;
    private SphereCollider sphereCollider;
    private Transform cameraTransform;

    [Header("通常移動設定")]
    [SerializeField] private float moveSpeed = 200f;
    [SerializeField] private float groundAssistForce = 18f;      // 階段坂で空転を防ぐ補助推進力
    [SerializeField] private float airControlAcceleration = 12f;

    [Header("段差踏破アシスト（ボクセル階段対策）")]
    [SerializeField] private bool enableStepUp = true;
    [SerializeField] private float maxStepHeight = 0.55f;        // 自動で登れる最大段差（0.25m×2段強）
    [SerializeField] private float stepProbeDistance = 0.38f;    // 球の前端から前方への先読み距離
    [SerializeField] private float stepClimbSpeed = 9.0f;        // 段差を持ち上げる速度(m/s)
    [SerializeField] private float stepForwardBoost = 6.0f;      // 段差接触時の水平速度維持アシスト

    [Header("チャージ・ブレーキ設定")]
    [SerializeField] private float chargeRate = 180f;
    [SerializeField] private float maxStoredPower = 200f;
    [SerializeField] private float boostForceMultiplier = 25f;
    [SerializeField] private float brakeLinearDamping = 3.2f;
    [SerializeField] private float brakeAngularDamping = 3.2f;
    [SerializeField] private float airBrakeLinearDamping = 2.0f;
    [SerializeField] private float minGroundBoostUpY = 0.15f;

    [Header("エネルギー設定（空中ブースト用燃料）")]
    [SerializeField] private float maxEnergy = 200f;
    [SerializeField] private float idleEnergyGainRate = 30f;
    [SerializeField] private float groundEnergyGainRate = 80f;
    [SerializeField] private float brakeEnergyGainRate = 120f;
    [SerializeField] private float minBrakeRegenSpeed = 1.5f;

    [Header("動的最高速度・速度抑制設定")]
    [SerializeField] private float baseMaxSpeed = 25.0f;
    [SerializeField] private float absoluteMaxSpeed = 80.0f;
    [SerializeField] private float maxSpeedGrowthRate = 4.0f;
    [SerializeField] private float maxSpeedDecayRate = 12.0f;
    [SerializeField] private float growthSpeedRatio = 0.75f;
    [SerializeField] private float speedDeceleration = 20.0f;
    [SerializeField] private float boostGraceDuration = 1.0f;

    [Header("ジャンプ設定")]
    [SerializeField] private float jumpPower = 500f;

    [Header("UI設定")]
    [SerializeField] private TextMeshProUGUI powerText;

    [Header("接地判定設定")]
    [SerializeField] private LayerMask groundLayer;
    [SerializeField] private float minGroundNormalY = 0.35f;
    [SerializeField] private float groundCheckMargin = 0.15f;
    [SerializeField] private float coyoteTime = 0.15f;

    [Header("FOV（視野角）動的制御")]
    [SerializeField] private CinemachineCamera freeLookCamera;
    [SerializeField] private float defaultFOV = 60f;
    [SerializeField] private float maxFOV = 100f;
    [SerializeField] private float speedThreshold = 25f;
    [SerializeField] private float fovSensitivity = 1.6f;
    [SerializeField] private float fovSmoothSpeed = 5f;

    private float defaultLinearDamping;
    private float defaultAngularDamping;
    private float worldRadius = 0.5f;
    private float storedPower = 0f;
    private float currentEnergy = 0f;
    private float currentMaxSpeed = 25.0f;
    private float boostGraceTimer = 0f;
    private float coyoteTimer = 0f;

    private bool moveInputHeld;
    private bool chargeInputHeld;
    private bool releaseBoostRequested;
    private bool jumpRequested;

    private bool isGrounded;
    private bool effectivelyGrounded;
    private Vector3 groundNormal = Vector3.up;
    private bool groundContactBuffer;
    private Vector3 groundNormalSum;
    private int groundContactCount;
    private string statusLabel = "READY";

    private SfxManager sfxManager;
    private bool wasChargeFull;
    private bool wasEnergyDepleted;
    private bool wasEnergyFull = true;

    void Start()
    {
        rb = GetComponent<Rigidbody>();
        sphereCollider = GetComponent<SphereCollider>();

        currentMaxSpeed = baseMaxSpeed;
        worldRadius = Mathf.Max(0.1f, sphereCollider.radius * Mathf.Max(transform.lossyScale.x, transform.lossyScale.y, transform.lossyScale.z));
        rb.maxAngularVelocity = Mathf.Max(50f, (absoluteMaxSpeed / worldRadius) * 1.25f);

        defaultLinearDamping = rb.linearDamping;
        defaultAngularDamping = rb.angularDamping;
        currentEnergy = maxEnergy;

        if (Camera.main != null)
        {
            cameraTransform = Camera.main.transform;
        }

        if (freeLookCamera != null)
        {
            LensSettings lens = freeLookCamera.Lens;
            lens.FieldOfView = defaultFOV;
            freeLookCamera.Lens = lens;
        }

        sfxManager = FindFirstObjectByType<SfxManager>();
    }

    void Update()
    {
        if (Mouse.current != null)
        {
            moveInputHeld = Mouse.current.leftButton.isPressed;
            chargeInputHeld = Mouse.current.rightButton.isPressed;

            if (Mouse.current.rightButton.wasReleasedThisFrame)
            {
                releaseBoostRequested = true;
            }
        }

        if (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame)
        {
            jumpRequested = true;
        }

        float currentSpeed = rb.linearVelocity.magnitude;
        UpdateDynamicFOV(currentSpeed);

        if (sfxManager != null)
        {
            Vector3 horizVel = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);
            float chargeNorm = maxStoredPower > 0f ? storedPower / maxStoredPower : 0f;
            bool isBraking = chargeInputHeld && effectivelyGrounded && horizVel.magnitude > minBrakeRegenSpeed;
            bool isActuallyCharging = chargeInputHeld && (effectivelyGrounded || currentEnergy > 0f) && storedPower < maxStoredPower;

            sfxManager.UpdateContinuousAudio(
                currentSpeed,
                horizVel.magnitude,
                isGrounded,
                isActuallyCharging,
                chargeNorm,
                isBraking
            );
        }

        if (powerText != null)
        {
            powerText.text = string.Format(
                "[{0}] {1}\nEnergy: {2:0}/{3:0}  Charge: {4:0}/{5:0}  Speed: {6:F1} (Max: {7:F1})",
                effectivelyGrounded ? "GND" : "AIR",
                statusLabel,
                currentEnergy,
                maxEnergy,
                storedPower,
                maxStoredPower,
                currentSpeed,
                currentMaxSpeed
            );
        }
    }

    void FixedUpdate()
    {
        UpdateGroundState();

        if (boostGraceTimer > 0f)
        {
            boostGraceTimer -= Time.fixedDeltaTime;
        }

        Vector3 horizontalVel = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);
        float currentHorizontalSpeed = horizontalVel.magnitude;

        Vector3 moveDir = Vector3.zero;
        if (cameraTransform != null)
        {
            Vector3 camForward = cameraTransform.forward;
            camForward.y = 0f;
            if (camForward.sqrMagnitude > 0.0001f)
            {
                moveDir = camForward.normalized;
            }
        }

        // 1. 通常移動（トルク + 階段坂での空転を防ぐ補助推進力）
        if (moveInputHeld && moveDir.sqrMagnitude > 0.0001f)
        {
            if (effectivelyGrounded)
            {
                Vector3 torqueDirection = Vector3.Cross(Vector3.up, moveDir);
                rb.AddTorque(torqueDirection * moveSpeed, ForceMode.Acceleration);
                rb.AddForce(moveDir * groundAssistForce, ForceMode.Acceleration);
            }
            else
            {
                rb.AddForce(moveDir * airControlAcceleration, ForceMode.Acceleration);
            }
        }

        // 2. SDF連動オートステップアップ（0.25m〜0.5mのボクセル段差を滑らかに踏破）
        if (enableStepUp && effectivelyGrounded && !chargeInputHeld)
        {
            Vector3 probeDir = Vector3.zero;
            if (moveInputHeld && moveDir.sqrMagnitude > 0.0001f)
            {
                probeDir = moveDir;
            }
            else if (currentHorizontalSpeed > 1.5f)
            {
                probeDir = horizontalVel / currentHorizontalSpeed;
            }

            if (probeDir.sqrMagnitude > 0.0001f)
            {
                ApplyVoxelStepUp(probeDir, currentHorizontalSpeed);
                horizontalVel = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);
                currentHorizontalSpeed = horizontalVel.magnitude;
            }
        }

        // 3. 動的最高速度の更新
        bool isRollingFast = effectivelyGrounded
            && moveInputHeld
            && !chargeInputHeld
            && currentHorizontalSpeed >= currentMaxSpeed * growthSpeedRatio;

        if (isRollingFast)
        {
            currentMaxSpeed = Mathf.Min(
                absoluteMaxSpeed,
                currentMaxSpeed + maxSpeedGrowthRate * Time.fixedDeltaTime
            );
        }
        else if (effectivelyGrounded)
        {
            float targetCap = Mathf.Clamp(currentHorizontalSpeed, baseMaxSpeed, absoluteMaxSpeed);
            if (currentMaxSpeed > targetCap)
            {
                currentMaxSpeed = Mathf.MoveTowards(
                    currentMaxSpeed,
                    targetCap,
                    maxSpeedDecayRate * Time.fixedDeltaTime
                );
            }
        }

        // 4. 地上エネルギー回復
        statusLabel = effectivelyGrounded ? "GROUND" : "AIR";
        if (effectivelyGrounded && currentEnergy < maxEnergy)
        {
            float speedRatio = Mathf.Clamp01(currentHorizontalSpeed / baseMaxSpeed);
            float gain = idleEnergyGainRate + groundEnergyGainRate * speedRatio;
            currentEnergy = Mathf.Min(maxEnergy, currentEnergy + gain * Time.fixedDeltaTime);
            statusLabel = speedRatio > 0.1f ? "ROLL REGEN" : "IDLE REGEN";
            if (currentEnergy >= maxEnergy - 0.01f)
            {
                if (!wasEnergyFull)
                {
                    sfxManager?.PlayEnergyRecovered();
                    wasEnergyFull = true;
                }
                wasEnergyDepleted = false;
            }
            else if (currentEnergy < maxEnergy * 0.9f)
            {
                wasEnergyFull = false;
            }
        }

        // 5. チャージ・ブレーキ
        if (chargeInputHeld)
        {
            if (effectivelyGrounded)
            {
                rb.linearDamping = brakeLinearDamping;
                rb.angularDamping = brakeAngularDamping;

                storedPower = Mathf.Min(storedPower + chargeRate * Time.fixedDeltaTime, maxStoredPower);

                if (currentHorizontalSpeed > minBrakeRegenSpeed)
                {
                    currentEnergy = Mathf.Min(currentEnergy + brakeEnergyGainRate * Time.fixedDeltaTime, maxEnergy);
                    statusLabel = "BRAKE CHARGE + REGEN";
                }
                else
                {
                    statusLabel = "BRAKE CHARGE";
                }
            }
            else
            {
                rb.linearDamping = airBrakeLinearDamping;
                rb.angularDamping = defaultAngularDamping;

                if (storedPower >= maxStoredPower)
                {
                    statusLabel = "CHARGE MAX";
                }
                else if (currentEnergy > 0f)
                {
                    float needed = maxStoredPower - storedPower;
                    float transfer = Mathf.Min(chargeRate * Time.fixedDeltaTime, currentEnergy, needed);
                    storedPower += transfer;
                    currentEnergy -= transfer;
                    statusLabel = "AIR CHARGE (-ENERGY)";
                }
                else
                {
                    statusLabel = "NO ENERGY (LAND TO REGEN)";
                }
            }
        }
        if (storedPower >= maxStoredPower - 0.01f && !wasChargeFull)
        {
            wasChargeFull = true;
            sfxManager?.PlayChargeFull();
        }

        if (!effectivelyGrounded && currentEnergy <= 0.01f && storedPower < maxStoredPower && !wasEnergyDepleted)
        {
            wasEnergyDepleted = true;
            sfxManager?.PlayEnergyDepleted();
        }
        else
        {
            wasChargeFull = false;
            rb.linearDamping = defaultLinearDamping;
            rb.angularDamping = defaultAngularDamping;
        }

        // 6. ブースト解放
        if (releaseBoostRequested)
        {
            releaseBoostRequested = false;

            if (storedPower > 0f && cameraTransform != null)
            {
                Vector3 boostDir = cameraTransform.forward;
                if (effectivelyGrounded)
                {
                    boostDir.y = Mathf.Max(boostDir.y, minGroundBoostUpY);
                }
                boostDir.Normalize();

                if (boostDir.y > 0.05f && rb.linearVelocity.y < 0f)
                {
                    rb.linearVelocity = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);
                }

                rb.AddForce(boostDir * (storedPower * boostForceMultiplier), ForceMode.Impulse);
                sfxManager?.PlayBoostRelease(maxStoredPower > 0f ? storedPower / maxStoredPower : 1f);
                wasChargeFull = false;
                storedPower = 0f;
                boostGraceTimer = boostGraceDuration;
                coyoteTimer = 0f;
                effectivelyGrounded = false;
            }
        }

        // 7. ジャンプ
        if (jumpRequested)
        {
            jumpRequested = false;
            if (effectivelyGrounded)
            {
                rb.AddForce(Vector3.up * jumpPower, ForceMode.Impulse);
                sfxManager?.PlayJump();
                coyoteTimer = 0f;
                effectivelyGrounded = false;
            }
        }

        // 8. 速度抑制
        bool isRollingDownhill = isGrounded && rb.linearVelocity.y < -0.1f && groundNormal.y < 0.99f;
        if (isGrounded && !isRollingDownhill && boostGraceTimer <= 0f && currentHorizontalSpeed > currentMaxSpeed)
        {
            float controlledSpeed = Mathf.MoveTowards(
                currentHorizontalSpeed,
                currentMaxSpeed,
                speedDeceleration * Time.fixedDeltaTime
            );

            horizontalVel = horizontalVel.normalized * controlledSpeed;
            rb.linearVelocity = new Vector3(horizontalVel.x, rb.linearVelocity.y, horizontalVel.z);
        }
    }

    private void ApplyVoxelStepUp(Vector3 probeDir, float currentHorizontalSpeed)
    {
        int iters = FractalField.CurrentIterations > 0 ? FractalField.CurrentIterations : 4;
        Vector3 pos = rb.position;
        float footY = pos.y - worldRadius;

        // 速度が速いほど少し手前から先読みして引っかかりを防ぐ
        float dynamicReach = worldRadius + stepProbeDistance + Mathf.Clamp(currentHorizontalSpeed * Time.fixedDeltaTime * 1.2f, 0f, 0.55f);
        Vector3 probeBase = new Vector3(pos.x + probeDir.x * dynamicReach, footY, pos.z + probeDir.z * dynamicReach);

        // 足元付近に段差（固体）がなければ不要
        float lowSdf = FractalField.EvaluateSDF(probeBase + Vector3.up * 0.14f, iters);
        if (lowSdf > 0.06f) return;

        // maxStepHeight の範囲で上面（空間へ抜ける高さ）を探す
        float stepTopOffset = -1f;
        const float sampleInterval = 0.125f;
        for (float h = 0.25f; h <= maxStepHeight + 0.05f; h += sampleInterval)
        {
            float d = FractalField.EvaluateSDF(probeBase + Vector3.up * h, iters);
            if (d > 0.06f)
            {
                stepTopOffset = h;
                break;
            }
        }

        // 見つからない場合は高い壁なので登らない
        if (stepTopOffset < 0f) return;

        // 登った先の球体中心・頭上に十分な空間があるか検証（天井へのめり込み防止）
        Vector3 landingCenter = probeBase + Vector3.up * (stepTopOffset + worldRadius);
        if (FractalField.EvaluateSDF(landingCenter, iters) < worldRadius * 0.72f) return;
        if (FractalField.EvaluateSDF(pos + Vector3.up * (stepTopOffset + worldRadius * 0.5f), iters) < worldRadius * 0.7f) return;

        // 跳ね上がらないようフレームあたり一定量だけ滑らかに持ち上げる
        float lift = Mathf.Min(stepTopOffset + 0.03f, stepClimbSpeed * Time.fixedDeltaTime);
        rb.position = new Vector3(pos.x, pos.y + lift, pos.z);

        // 落下成分を打ち消し、段差衝突で殺された水平速度を補助
        Vector3 vel = rb.linearVelocity;
        if (vel.y < 0.25f)
        {
            vel.y = 0.25f;
        }

        float forwardSpeed = Vector3.Dot(new Vector3(vel.x, 0f, vel.z), probeDir);
        if (moveInputHeld && forwardSpeed < stepForwardBoost)
        {
            vel += probeDir * ((stepForwardBoost - forwardSpeed) * 0.5f);
        }

        rb.linearVelocity = vel;
    }

    private void OnCollisionEnter(Collision collision)
    {
        AccumulateGroundContacts(collision);
        if (((1 << collision.gameObject.layer) & groundLayer.value) != 0)
        {
            sfxManager?.PlayLand(collision.relativeVelocity.magnitude);
        }
    }
    private void OnCollisionStay(Collision collision) => AccumulateGroundContacts(collision);

    private void AccumulateGroundContacts(Collision collision)
    {
        if (((1 << collision.gameObject.layer) & groundLayer.value) == 0) return;

        int count = collision.contactCount;
        for (int i = 0; i < count; i++)
        {
            Vector3 normal = collision.GetContact(i).normal;
            if (normal.y >= minGroundNormalY)
            {
                groundContactBuffer = true;
                groundNormalSum += normal;
                groundContactCount++;
            }
        }
    }

    private void UpdateGroundState()
    {
        if (groundContactBuffer)
        {
            isGrounded = true;
            groundNormal = (groundNormalSum / groundContactCount).normalized;
        }
        else
        {
            float castRadius = worldRadius * 0.85f;
            float castDistance = (worldRadius - castRadius) + groundCheckMargin;

            if (Physics.SphereCast(transform.position, castRadius, Vector3.down, out RaycastHit hit, castDistance, groundLayer, QueryTriggerInteraction.Ignore)
                && hit.normal.y >= minGroundNormalY)
            {
                isGrounded = true;
                groundNormal = hit.normal;
            }
            else
            {
                isGrounded = false;
                groundNormal = Vector3.up;
            }
        }

        if (isGrounded)
        {
            coyoteTimer = coyoteTime;
        }
        else if (coyoteTimer > 0f)
        {
            coyoteTimer -= Time.fixedDeltaTime;
        }

        effectivelyGrounded = isGrounded || coyoteTimer > 0f;

        groundContactBuffer = false;
        groundNormalSum = Vector3.zero;
        groundContactCount = 0;
    }

    private void UpdateDynamicFOV(float currentSpeed)
    {
        if (freeLookCamera == null) return;

        float targetFOV = defaultFOV;
        if (currentSpeed > speedThreshold)
        {
            float speedExcess = currentSpeed - speedThreshold;
            targetFOV = Mathf.Min(defaultFOV + (speedExcess * fovSensitivity), maxFOV);
        }

        LensSettings lens = freeLookCamera.Lens;
        lens.FieldOfView = Mathf.Lerp(lens.FieldOfView, targetFOV, Time.deltaTime * fovSmoothSpeed);
        freeLookCamera.Lens = lens;
    }

    public void RefillEnergy()
    {
        currentEnergy = maxEnergy;
    }

    private void OnDisable()
    {
        if (sfxManager != null)
        {
            sfxManager.StopContinuousAudioImmediate();
        }
    }
}