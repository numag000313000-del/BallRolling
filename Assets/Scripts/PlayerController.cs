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
    [SerializeField] private float airControlAcceleration = 12f;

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
    [SerializeField] private float baseMaxSpeed = 25.0f;         // 初期の最大速度
    [SerializeField] private float absoluteMaxSpeed = 80.0f;     // 転がり続けたときの最終上限
    [SerializeField] private float maxSpeedGrowthRate = 4.0f;    // 転がり継続時の1秒あたり上限上昇量
    [SerializeField] private float maxSpeedDecayRate = 12.0f;    // 減速・停止時の上限戻り速度
    [SerializeField] private float growthSpeedRatio = 0.75f;     // 現在上限のこの割合以上で転がると上限が伸びる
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

    void Start()
    {
        rb = GetComponent<Rigidbody>();
        sphereCollider = GetComponent<SphereCollider>();

        currentMaxSpeed = baseMaxSpeed;

        // 絶対最高速度に到達できるよう、球体半径から必要な角速度上限を余裕を持って設定
        float worldRadius = Mathf.Max(0.1f, sphereCollider.radius * Mathf.Max(transform.lossyScale.x, transform.lossyScale.y, transform.lossyScale.z));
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

        // 1. 通常移動
        if (moveInputHeld && cameraTransform != null)
        {
            Vector3 camForward = cameraTransform.forward;
            camForward.y = 0f;
            if (camForward.sqrMagnitude > 0.0001f)
            {
                camForward.Normalize();
                if (effectivelyGrounded)
                {
                    Vector3 torqueDirection = Vector3.Cross(Vector3.up, camForward);
                    rb.AddTorque(torqueDirection * moveSpeed, ForceMode.Acceleration);
                }
                else
                {
                    rb.AddForce(camForward * airControlAcceleration, ForceMode.Acceleration);
                }
            }
        }

        // 2. 動的最高速度の更新（転がり継続で上昇、減速・ブレーキで緩やかに戻る）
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

        // 3. 地上エネルギー回復
        statusLabel = effectivelyGrounded ? "GROUND" : "AIR";
        if (effectivelyGrounded && currentEnergy < maxEnergy)
        {
            float speedRatio = Mathf.Clamp01(currentHorizontalSpeed / baseMaxSpeed);
            float gain = idleEnergyGainRate + groundEnergyGainRate * speedRatio;
            currentEnergy = Mathf.Min(maxEnergy, currentEnergy + gain * Time.fixedDeltaTime);
            statusLabel = speedRatio > 0.1f ? "ROLL REGEN" : "IDLE REGEN";
        }

        // 4. チャージ・ブレーキ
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
        else
        {
            rb.linearDamping = defaultLinearDamping;
            rb.angularDamping = defaultAngularDamping;
        }

        // 5. ブースト解放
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
                storedPower = 0f;
                boostGraceTimer = boostGraceDuration;
                coyoteTimer = 0f;
                effectivelyGrounded = false;
            }
        }

        // 6. ジャンプ
        if (jumpRequested)
        {
            jumpRequested = false;
            if (effectivelyGrounded)
            {
                rb.AddForce(Vector3.up * jumpPower, ForceMode.Impulse);
                coyoteTimer = 0f;
                effectivelyGrounded = false;
            }
        }

        // 7. 速度抑制（動的上限 currentMaxSpeed を基準にする）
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

    private void OnCollisionEnter(Collision collision) => AccumulateGroundContacts(collision);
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
            float radius = sphereCollider.radius * Mathf.Max(transform.lossyScale.x, transform.lossyScale.y, transform.lossyScale.z);
            float castRadius = radius * 0.85f;
            float castDistance = (radius - castRadius) + groundCheckMargin;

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
}