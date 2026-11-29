using UnityEngine;
using Unity.Cinemachine;

[AddComponentMenu("Cinemachine/Extensions/Fractal Camera Collision")]
[ExecuteAlways]
public class FractalCameraCollision : CinemachineExtension
{
    [SerializeField] private float voxelSize = 0.25f;
    [SerializeField] private int fractalIterations = 4;
    [SerializeField] private float cameraRadius = 0.35f;
    [SerializeField] private float minDistanceFromTarget = 0.05f;
    [SerializeField] private float recoverSmoothTime = 0.12f;

    private float currentDistance = -1f;
    private float distanceVelocity = 0f;

    protected override void PostPipelineStageCallback(
        CinemachineVirtualCameraBase vcam,
        CinemachineCore.Stage stage,
        ref CameraState state,
        float deltaTime)
    {
        if (stage != CinemachineCore.Stage.Body) return;

        Transform target = vcam.Follow;
        Vector3 targetPos = target != null ? target.position : state.ReferenceLookAt;
        Vector3 desiredPos = state.GetCorrectedPosition();
        Vector3 toCam = desiredPos - targetPos;
        float desiredDist = toCam.magnitude;

        if (desiredDist < 0.001f) return;

        Vector3 dir = toCam / desiredDist;
        float targetDist = desiredDist;

        // 1. プレイヤーからカメラ方向へのボクセルレイキャスト
        if (FractalField.RaycastVoxel(
                targetPos,
                dir,
                desiredDist + cameraRadius,
                voxelSize,
                fractalIterations,
                out float hitDist,
                out _))
        {
            targetDist = Mathf.Clamp(hitDist - cameraRadius, minDistanceFromTarget, desiredDist);
        }

        // 2. 最終位置が壁の中・角にめり込んでいないかSDFで保証（埋まり脱出）
        Vector3 testPos = targetPos + dir * targetDist;
        for (int i = 0; i < 6; i++)
        {
            float sdf = FractalField.EvaluateSDF(testPos, fractalIterations);
            if (sdf >= cameraRadius) break;

            float pullBack = Mathf.Max(cameraRadius - sdf, voxelSize * 0.5f);
            targetDist = Mathf.Max(minDistanceFromTarget, targetDist - pullBack);
            testPos = targetPos + dir * targetDist;
        }

        if (currentDistance < 0f || deltaTime <= 0f || targetDist < currentDistance)
        {
            currentDistance = targetDist;
            distanceVelocity = 0f;
        }
        else
        {
            currentDistance = Mathf.SmoothDamp(
                currentDistance,
                targetDist,
                ref distanceVelocity,
                recoverSmoothTime,
                Mathf.Infinity,
                deltaTime
            );
        }

        Vector3 correctedPos = targetPos + dir * currentDistance;
        state.PositionCorrection += correctedPos - desiredPos;
    }
}