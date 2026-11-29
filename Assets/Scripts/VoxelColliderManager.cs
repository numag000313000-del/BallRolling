using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Cinemachine;

public class VoxelColliderManager : MonoBehaviour
{
    [Header("対象オブジェクト")]
    [SerializeField] private Rigidbody playerRb;
    [SerializeField] private CinemachineCamera freeLookCamera;

    [Header("フラクタル設定（RendererFeatureと値を揃える）")]
    [SerializeField] private float voxelSize = 0.25f;
    [SerializeField] private int fractalIterations = 4;

    [Header("コライダー生成設定")]
    [SerializeField] private LayerMask groundLayer = 1 << 3;
    private int resolvedGroundLayer;
    [SerializeField] private PhysicsMaterial voxelPhysicsMaterial;
    [SerializeField] private float aroundPadding = 2.5f;         // 広めに確保して更新頻度を下げる
    [SerializeField] private float rebuildMoveThreshold = 0.75f; // この距離動くまで再生成しない
    [SerializeField] private float lookaheadSeconds = 0.08f;
    [SerializeField] private float maxLookaheadDistance = 4.0f;
    [SerializeField] private int initialPoolSize = 128;

    [Header("Floating Origin（無限空間の精度維持）")]
    [SerializeField] private bool enableFloatingOrigin = true;
    [SerializeField] private float floatingOriginThreshold = 512f;

    public float VoxelSize => voxelSize;
    public int FractalIterations => fractalIterations;

    private readonly struct RectKey : IEquatable<RectKey>
    {
        public readonly int x0;
        public readonly int x1;
        public readonly int y;
        public readonly int z0;
        public readonly int z1;

        public RectKey(int x0, int x1, int y, int z0, int z1)
        {
            this.x0 = x0;
            this.x1 = x1;
            this.y = y;
            this.z0 = z0;
            this.z1 = z1;
        }

        public bool Equals(RectKey other) =>
            x0 == other.x0 && x1 == other.x1 && y == other.y && z0 == other.z0 && z1 == other.z1;

        public override bool Equals(object obj) => obj is RectKey other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(x0, x1, y, z0, z1);
    }

    private Transform poolRoot;
    private readonly Stack<BoxCollider> pool = new Stack<BoxCollider>();
    private readonly Dictionary<RectKey, BoxCollider> activeColliders = new Dictionary<RectKey, BoxCollider>();
    private readonly HashSet<RectKey> nextKeys = new HashSet<RectKey>();
    private readonly List<RectKey> removeBuffer = new List<RectKey>();

    private Vector3 lastBuildPos = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
    private Bounds currentBuiltBounds;

    private void Awake()
    {
        resolvedGroundLayer = MaskToLayer(groundLayer);

        GameObject rootObj = new GameObject("VoxelColliderPool");
        rootObj.transform.SetParent(transform, false);
        poolRoot = rootObj.transform;

        for (int i = 0; i < initialPoolSize; i++)
        {
            pool.Push(CreatePooledCollider());
        }
    }

    private void Start()
    {
        if (playerRb != null)
        {
            RefreshColliders(force: true);
        }
    }

    private void FixedUpdate()
    {
        if (playerRb == null) return;

        bool shifted = CheckFloatingOrigin();
        RefreshColliders(force: shifted);
    }

    private bool CheckFloatingOrigin()
    {
        if (!enableFloatingOrigin) return false;

        Vector3 pos = playerRb.position;
        float shiftX = Mathf.Abs(pos.x) > floatingOriginThreshold
            ? Mathf.Round(pos.x / FractalField.CellSize) * FractalField.CellSize
            : 0f;
        float shiftZ = Mathf.Abs(pos.z) > floatingOriginThreshold
            ? Mathf.Round(pos.z / FractalField.CellSize) * FractalField.CellSize
            : 0f;

        if (shiftX == 0f && shiftZ == 0f) return false;

        Vector3 delta = new Vector3(-shiftX, 0f, -shiftZ);
        playerRb.position += delta;
        playerRb.transform.position += delta;

        if (freeLookCamera != null)
        {
            freeLookCamera.OnTargetObjectWarped(playerRb.transform, delta);
        }

        return true;
    }

    private void RefreshColliders(bool force)
    {
        Vector3 pos = playerRb.position;
        Vector3 lookahead = playerRb.linearVelocity * lookaheadSeconds;
        if (lookahead.magnitude > maxLookaheadDistance)
        {
            lookahead = lookahead.normalized * maxLookaheadDistance;
        }
        Vector3 predicted = pos + lookahead;

        // ヒステリシス判定：移動量が少なく、先読み位置も現在の生成範囲内なら更新をスキップ
        if (!force)
        {
            float movedSq = (pos - lastBuildPos).sqrMagnitude;
            float safetyMargin = 1.0f;
            bool predictedInside =
                predicted.x > currentBuiltBounds.min.x + safetyMargin &&
                predicted.x < currentBuiltBounds.max.x - safetyMargin &&
                predicted.y > currentBuiltBounds.min.y + safetyMargin &&
                predicted.y < currentBuiltBounds.max.y - safetyMargin &&
                predicted.z > currentBuiltBounds.min.z + safetyMargin &&
                predicted.z < currentBuiltBounds.max.z - safetyMargin;

            if (movedSq < rebuildMoveThreshold * rebuildMoveThreshold && predictedInside)
            {
                return;
            }
        }

        lastBuildPos = pos;

        Vector3 minW = Vector3.Min(pos, predicted) - Vector3.one * aroundPadding;
        Vector3 maxW = Vector3.Max(pos, predicted) + Vector3.one * aroundPadding;

        Vector3Int minC = new Vector3Int(
            Mathf.FloorToInt(minW.x / voxelSize),
            Mathf.FloorToInt(minW.y / voxelSize),
            Mathf.FloorToInt(minW.z / voxelSize)
        );
        Vector3Int maxC = new Vector3Int(
            Mathf.FloorToInt(maxW.x / voxelSize),
            Mathf.FloorToInt(maxW.y / voxelSize),
            Mathf.FloorToInt(maxW.z / voxelSize)
        );

        currentBuiltBounds = new Bounds();
        currentBuiltBounds.SetMinMax(
            new Vector3(minC.x * voxelSize, minC.y * voxelSize, minC.z * voxelSize),
            new Vector3((maxC.x + 1) * voxelSize, (maxC.y + 1) * voxelSize, (maxC.z + 1) * voxelSize)
        );

        nextKeys.Clear();

        int sx = maxC.x - minC.x + 1;
        int sy = maxC.y - minC.y + 1;
        int sz = maxC.z - minC.z + 1;

        int px = sx + 2;
        int py = sy + 2;
        int pz = sz + 2;
        bool[] solid = new bool[px * py * pz];

        for (int z = -1; z <= sz; z++)
        {
            int wz = minC.z + z;
            int zOff = (z + 1) * py * px;
            for (int y = -1; y <= sy; y++)
            {
                int wy = minC.y + y;
                int yOff = zOff + (y + 1) * px;
                for (int x = -1; x <= sx; x++)
                {
                    int wx = minC.x + x;
                    solid[yOff + (x + 1)] = FractalField.IsVoxelSolid(wx, wy, wz, voxelSize, fractalIterations);
                }
            }
        }

        // 各YスライスでXZ平面の2D Greedy Meshingを実行し、継ぎ目のない矩形コライダーを生成
        bool[] surfaceMask = new bool[sx * sz];

        for (int y = 0; y < sy; y++)
        {
            int wy = minC.y + y;

            for (int z = 0; z < sz; z++)
            {
                int zOff = (z + 1) * py * px;
                int yOff = zOff + (y + 1) * px;
                int rowOff = z * sx;

                for (int x = 0; x < sx; x++)
                {
                    int idx = yOff + (x + 1);
                    surfaceMask[rowOff + x] = solid[idx] && (
                        !solid[idx - 1] || !solid[idx + 1] ||
                        !solid[idx - px] || !solid[idx + px] ||
                        !solid[idx - py * px] || !solid[idx + py * px]
                    );
                }
            }

            for (int z = 0; z < sz; z++)
            {
                for (int x = 0; x < sx; x++)
                {
                    if (!surfaceMask[z * sx + x]) continue;

                    // X方向へ可能な限り伸ばす
                    int w = 1;
                    while (x + w < sx && surfaceMask[z * sx + (x + w)])
                    {
                        w++;
                    }

                    // Z方向へ同じ幅wで可能な限り伸ばす
                    int h = 1;
                    bool canExpandZ = true;
                    while (z + h < sz && canExpandZ)
                    {
                        int nextRow = (z + h) * sx;
                        for (int k = 0; k < w; k++)
                        {
                            if (!surfaceMask[nextRow + x + k])
                            {
                                canExpandZ = false;
                                break;
                            }
                        }
                        if (canExpandZ) h++;
                    }

                    // 結合済みセルをクリア
                    for (int dz = 0; dz < h; dz++)
                    {
                        int clearRow = (z + dz) * sx;
                        for (int dx = 0; dx < w; dx++)
                        {
                            surfaceMask[clearRow + x + dx] = false;
                        }
                    }

                    nextKeys.Add(new RectKey(
                        minC.x + x,
                        minC.x + x + w - 1,
                        wy,
                        minC.z + z,
                        minC.z + z + h - 1
                    ));
                }
            }
        }

        bool changed = false;

        removeBuffer.Clear();
        foreach (var kv in activeColliders)
        {
            if (!nextKeys.Contains(kv.Key))
            {
                removeBuffer.Add(kv.Key);
            }
        }

        for (int i = 0; i < removeBuffer.Count; i++)
        {
            RectKey key = removeBuffer[i];
            BoxCollider col = activeColliders[key];
            col.gameObject.SetActive(false);
            pool.Push(col);
            activeColliders.Remove(key);
            changed = true;
        }

        foreach (RectKey key in nextKeys)
        {
            if (activeColliders.ContainsKey(key)) continue;

            BoxCollider col = pool.Count > 0 ? pool.Pop() : CreatePooledCollider();
            int lenX = key.x1 - key.x0 + 1;
            int lenZ = key.z1 - key.z0 + 1;

            float centerX = (key.x0 + key.x1 + 1) * 0.5f * voxelSize;
            float centerY = (key.y + 0.5f) * voxelSize;
            float centerZ = (key.z0 + key.z1 + 1) * 0.5f * voxelSize;

            col.transform.position = new Vector3(centerX, centerY, centerZ);
            col.size = new Vector3(lenX * voxelSize, voxelSize, lenZ * voxelSize);
            col.gameObject.SetActive(true);
            activeColliders.Add(key, col);
            changed = true;
        }

        if (changed)
        {
            Physics.SyncTransforms();
        }
    }

    private BoxCollider CreatePooledCollider()
    {
        GameObject obj = new GameObject("VoxelCol");
        obj.layer = resolvedGroundLayer;
        obj.transform.SetParent(poolRoot, false);

        Rigidbody colRb = obj.AddComponent<Rigidbody>();
        colRb.isKinematic = true;
        colRb.useGravity = false;

        BoxCollider col = obj.AddComponent<BoxCollider>();
        col.sharedMaterial = voxelPhysicsMaterial;
        obj.SetActive(false);
        return col;
}

    private void OnDrawGizmos()
    {
        if (activeColliders == null || activeColliders.Count == 0) return;

        Gizmos.color = new Color(0f, 1f, 0.3f, 0.8f);
        foreach (var kv in activeColliders)
        {
            BoxCollider col = kv.Value;
            if (col != null && col.gameObject.activeInHierarchy)
            {
                Gizmos.DrawWireCube(col.transform.position, col.size);
            }
        }
    }

    private static int MaskToLayer(LayerMask mask)
    {
        int bits = mask.value;
        for (int i = 0; i < 32; i++)
        {
            if ((bits & (1 << i)) != 0) return i;
        }
        return 0;
    }
}