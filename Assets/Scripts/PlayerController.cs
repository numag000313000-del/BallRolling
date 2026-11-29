using UnityEngine;
using UnityEngine.InputSystem;
using TMPro;
using System;
using Unity.Cinemachine;

public class PlayerController : MonoBehaviour
{
    private Rigidbody rb;
    private Transform cameraTransform;
    private Collider playerCollider;

    [Header("通常移動設定")]
    [SerializeField]
    private float moveSpeed = 200f; // 回転する力の強さ

    [Header("チャージ・ブレーキ設定")]
    [SerializeField]
    private float chargeRate = 150f;       // 右クリック長押しでパワーが溜まる速度
    [SerializeField]
    private float maxStoredPower = 400f;  // 溜められるパワーの最大値
    [SerializeField]
    private float brakeLinearDamping = 6.0f;   // ブレーキ中の直進抵抗（大きいほど急停止）
    [SerializeField]
    private float brakeAngularDamping = 6.0f;  // ブレーキ中の回転抵抗

    private float defaultLinearDamping;        // 通常時の直進抵抗（Startで自動取得）
    private float defaultAngularDamping;       // 通常時の回転抵抗（Startで自動取得）
    private float storedPower = 0f;            // 現在溜まっているパワー

    [Header("高速時の速度抑制設定（時間非依存）")]
    [SerializeField]
    private float maxNormalSpeed = 25.0f;       // 抑制がかかる基準速度
    [SerializeField]
    private float speedDeceleration = 15.0f;

    [Header("速度抑制設定")]
    [SerializeField]
    private float dampFactor = 0.99f;

    [Header("ジャンプ設定")]
    [SerializeField]
    private float jumpPower = 500f;        // ジャンプの勢い（高さ）

    [Header("UI設定")]
    [SerializeField]
    private TextMeshProUGUI powerText;

    [Header("接地判定設定")]
    [SerializeField]
    private LayerMask groundLayer;
    [SerializeField]
    private float groundCheckRadius = 0.55f;

    [Header("FOV（視野角）動的制御")]
    [SerializeField]
    private CinemachineCamera freeLookCamera;
    [SerializeField]
    private float defaultFOV = 60f;
    [SerializeField]
    private float maxFOV = 120f;
    [SerializeField]
    private float speedThreshold = 25f;
    [SerializeField]
    private float fovSensitivity = 1.6f;
    [SerializeField]
    private float fovSmoothSpeed = 5f;

    void Start()
    {
        rb = GetComponent<Rigidbody>();
        playerCollider = GetComponent<Collider>();

        // Rigidbodyに初期設定されているDamping値を退避保持
        defaultLinearDamping = rb.linearDamping;
        defaultAngularDamping = rb.angularDamping;

        // メインカメラのTransformを取得
        if (Camera.main != null)
        {
            cameraTransform = Camera.main.transform;
        }

        // 初期FOVを設定
        if (freeLookCamera != null)
        {
            LensSettings lens = freeLookCamera.Lens;
            lens.FieldOfView = defaultFOV;
            freeLookCamera.Lens = lens;
        }
    }

    void FixedUpdate()
    {
        // 1. 通常移動
        if (Mouse.current != null && Mouse.current.leftButton.isPressed)
        {
            if (cameraTransform != null)
            {
                Vector3 camForward = cameraTransform.forward;
                camForward.y = 0f;
                camForward.Normalize();

                Vector3 torqueDirection = Vector3.Cross(Vector3.up, camForward);
                rb.AddTorque(torqueDirection * moveSpeed, ForceMode.Acceleration);
            }
        }

        // 水平方向の速度を計算
        Vector3 horizontalVel = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);
        float currentHorizontalSpeed = horizontalVel.magnitude;

        // 2. チャージ・ブレーキ
        if (Mouse.current != null && Mouse.current.rightButton.isPressed)
        {
            rb.linearDamping = brakeLinearDamping;
            rb.angularDamping = brakeAngularDamping;

            if (currentHorizontalSpeed > 3.5f)
            {
                storedPower += chargeRate * Time.fixedDeltaTime;
                storedPower = Mathf.Min(storedPower, maxStoredPower);
            }
        }
        else
        {
            rb.linearDamping = defaultLinearDamping;
            rb.angularDamping = defaultAngularDamping;
        }

        // --- 今回の追加部分：下り坂判定 ---
        // Y軸の速度がマイナス（-0.1f以下）かつ接地している場合は「下り坂を転がっている」とみなす
        bool isRollingDownhill = IsGrounded() && rb.linearVelocity.y < -0.1f;

        // 3. 高速時の速度抑制（フレームレート非依存）
        // 下り坂のとき（isRollingDownhillがTrue）は、この抑制処理を無視（スキップ）して加速させる
        if (currentHorizontalSpeed > maxNormalSpeed && !isRollingDownhill)
        {
            // Time.fixedDeltaTime を掛けて毎秒 speedDeceleration ずつ目標速度へ戻す
            float controlledSpeed = Mathf.MoveTowards(
                currentHorizontalSpeed,
                maxNormalSpeed,
                speedDeceleration * Time.fixedDeltaTime
            );

            horizontalVel = horizontalVel.normalized * controlledSpeed;

            // Y軸（ジャンプや落下）の物理速度を殺さずに水平速度だけ上書き
            rb.linearVelocity = new Vector3(horizontalVel.x, rb.linearVelocity.y, horizontalVel.z);
        }
    }

    void Update()
    {
        // 3. 右クリックを「離した瞬間」に、溜まったパワーで一気にダッシュ
        if (Mouse.current != null && Mouse.current.rightButton.wasReleasedThisFrame)
        {
            if (storedPower > 0f && cameraTransform != null)
            {
                Vector3 camForward = cameraTransform.forward;
                camForward.y *= 0.5f;
                camForward.Normalize();

                rb.AddForce(camForward * storedPower * 25, ForceMode.Impulse);
                storedPower = 0f;
            }
        }

        // 4. ジャンプ処理
        if (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame && IsGrounded())
        {
            rb.AddForce(Vector3.up * jumpPower, ForceMode.Impulse);
        }

        float currentSpeed = rb.linearVelocity.magnitude;
        float currentSpeed2 = rb.angularVelocity.magnitude;
        UpdateDynamicFOV(currentSpeed);

        if (powerText != null)
        {
            powerText.text = "Power: " + Mathf.FloorToInt(storedPower * 25).ToString() + " linearSpeed: " + currentSpeed.ToString("F1") + " angularSpeed: " + currentSpeed2.ToString("F1");
        }
    }

    private void UpdateDynamicFOV(float currentSpeed)
    {
        if (freeLookCamera == null) return;

        float targetFOV = defaultFOV;

        if (currentSpeed > speedThreshold)
        {
            float speedExcess = currentSpeed - speedThreshold;
            targetFOV = defaultFOV + (speedExcess * fovSensitivity);
            targetFOV = Mathf.Min(targetFOV, maxFOV);
        }

        LensSettings lens = freeLookCamera.Lens;
        lens.FieldOfView = Mathf.Lerp(
          lens.FieldOfView,
          targetFOV,
          Time.deltaTime * fovSmoothSpeed
        );
        freeLookCamera.Lens = lens;
    }

    private bool IsGrounded()
    {
        Vector3 checkPosition = transform.position - new Vector3(0, playerCollider.bounds.extents.y, 0);
        return Physics.CheckSphere(checkPosition, groundCheckRadius, groundLayer);
    }
}