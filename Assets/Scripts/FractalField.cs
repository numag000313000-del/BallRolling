using UnityEngine;

public enum FractalTerrainType
{
    MengerCathedral = 0,
    MandelboxCitadel = 1,
    GyroidCavern = 2
}

public static class FractalField
{
    public const float MengerCellSize = 128f;
    public const float MengerHalfCell = 64f;
    public const float WorldRepeatPeriod = 256f; // 全地形で共通のFloating Origin周期
    public const float HalfRepeatPeriod = 128f;

    // WorldManager から更新され、コライダー・カメラ・描画が共通参照する
    public static FractalTerrainType CurrentTerrainType = FractalTerrainType.MengerCathedral;
    public static int CurrentIterations = 4;

    private const float TwoPi = 6.28318530718f;
    private const float GyroidK1 = TwoPi * 2f / WorldRepeatPeriod;
    private const float GyroidK2 = TwoPi * 5f / WorldRepeatPeriod;
    private const float GyroidK3 = TwoPi * 11f / WorldRepeatPeriod;

    private static float RepeatCentered(float v, float period)
    {
        float half = period * 0.5f;
        float t = v + half;
        return t - period * Mathf.Floor(t / period) - half;
    }

    private static float SdBox(float x, float y, float z, float bx, float by, float bz)
    {
        float qx = Mathf.Abs(x) - bx;
        float qy = Mathf.Abs(y) - by;
        float qz = Mathf.Abs(z) - bz;

        float ox = Mathf.Max(qx, 0f);
        float oy = Mathf.Max(qy, 0f);
        float oz = Mathf.Max(qz, 0f);

        float outside = Mathf.Sqrt(ox * ox + oy * oy + oz * oz);
        float inside = Mathf.Min(Mathf.Max(qx, Mathf.Max(qy, qz)), 0f);
        return outside + inside;
    }

    private static float Gyroid(float x, float y, float z)
    {
        return Mathf.Sin(x) * Mathf.Cos(y)
             + Mathf.Sin(y) * Mathf.Cos(z)
             + Mathf.Sin(z) * Mathf.Cos(x);
    }

    private static float EvaluateMenger(Vector3 worldPos, int iterations)
    {
        float floorDist = worldPos.y + MengerCellSize;

        float px = RepeatCentered(worldPos.x + 32f, MengerCellSize);
        float pz = RepeatCentered(worldPos.z + 32f, MengerCellSize);
        float py = worldPos.y + MengerHalfCell;

        float invHalf = 1f / MengerHalfCell;
        float qx = px * invHalf;
        float qy = py * invHalf;
        float qz = pz * invHalf;

        float d = SdBox(qx, qy, qz, 1f, 1f, 1f);

        float s = 1f;
        for (int m = 0; m < iterations; m++)
        {
            float ax = Mathf.Abs(qx * s);
            float ay = Mathf.Abs(qy * s);
            float az = Mathf.Abs(qz * s);

            ax = 1f - Mathf.Abs(ax - 2f * Mathf.Floor(ax * 0.5f) - 1f);
            ay = 1f - Mathf.Abs(ay - 2f * Mathf.Floor(ay * 0.5f) - 1f);
            az = 1f - Mathf.Abs(az - 2f * Mathf.Floor(az * 0.5f) - 1f);

            s *= 3f;
            float rx = Mathf.Abs(1f - 3f * ax);
            float ry = Mathf.Abs(1f - 3f * ay);
            float rz = Mathf.Abs(1f - 3f * az);

            float da = Mathf.Max(rx, ry);
            float db = Mathf.Max(ry, rz);
            float dc = Mathf.Max(rz, rx);
            float c = (Mathf.Min(da, Mathf.Min(db, dc)) - 1f) / s;
            if (c > d) d = c;
        }

        float mengerDist = d * MengerHalfCell;
        return Mathf.Min(mengerDist, floorDist);
    }

    private static float SmoothStepRange(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    private static float SmoothMin(float a, float b, float k)
    {
        float h = Mathf.Clamp01(0.5f + 0.5f * (b - a) / k);
        return Mathf.Lerp(b, a, h) - k * h * (1f - h);
    }

    // World 2: Terraced Sandstone Canyon + Sweeping Natural Arch Bridges (256m periodic)
    private static float EvaluateMandelbox(Vector3 worldPos, int iterations)
    {
        float floorDist = worldPos.y + 128f;

        const float k1 = TwoPi * 1f / WorldRepeatPeriod;
        const float k2 = TwoPi * 3f / WorldRepeatPeriod;
        const float k3 = TwoPi * 7f / WorldRepeatPeriod;
        const float kBridge = TwoPi / 128f;

        float x = worldPos.x;
        float z = worldPos.z;

        float h1 = Mathf.Sin(x * k1) * Mathf.Cos(z * k1) * 24f;
        float h2 = (1f - Mathf.Abs(Mathf.Sin(x * k2 + z * k1 + 1.1f) + Mathf.Cos(z * k2 - x * k1 + 0.7f)) * 0.5f) * 20f;
        float h3 = Mathf.Sin(x * k3 - z * k2) * Mathf.Cos(z * k3 + x * k2) * 4.5f;
        float baseH = h1 + h2 + h3 - 10f;

        float tStep = baseH / 8f;
        float fStep = tStep - Mathf.Floor(tStep);
        float terracedH = (Mathf.Floor(tStep) + SmoothStepRange(0.18f, 0.82f, fStep)) * 8f;
        float finalH = Mathf.Lerp(baseH, terracedH, 0.55f);

        float terrainDist = (worldPos.y - finalH) * 0.26f;

        float bx = RepeatCentered(x, 128f);
        float bz = RepeatCentered(z + 32f, 128f);
        float bridgeZ = bz - 14f * Mathf.Sin(bx * kBridge);
        float bridgeY = worldPos.y - (14f * Mathf.Cos(bx * kBridge) + 12f);

        float qx = Mathf.Abs(bridgeZ) - 6.5f;
        float qy = Mathf.Abs(bridgeY) - 2.6f;
        float ox = Mathf.Max(qx, 0f);
        float oy = Mathf.Max(qy, 0f);
        float bridgeDist = (Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0f)) * 0.55f;

        float combined = SmoothMin(terrainDist, bridgeDist, 5.5f);
        return Mathf.Min(combined, floorDist);
    }

    private static float EvaluateGyroidCavern(Vector3 worldPos)
    {
        float floorDist = worldPos.y + 128f;

        // 3層3D Gyroidによる有機的な巨大鍾乳洞とアーチ（256m完全周期）
        float g1 = Gyroid(worldPos.x * GyroidK1, worldPos.y * GyroidK1, worldPos.z * GyroidK1);
        float g2 = Gyroid(worldPos.x * GyroidK2 + 1.7f, worldPos.y * GyroidK2 + 3.1f, worldPos.z * GyroidK2 + 2.3f) * 0.32f;
        float g3 = Gyroid(worldPos.x * GyroidK3 + 4.2f, worldPos.y * GyroidK3 - 1.9f, worldPos.z * GyroidK3 + 0.8f) * 0.10f;

        float g = g1 + g2 + g3;
        float caveDist = (g + 0.28f) / 0.24f;

        // 上空36m付近でカルスト状の天窓・地表として開く
        float topClip = worldPos.y - 36f;
        float terrainDist = Mathf.Max(caveDist, topClip);

        return Mathf.Min(terrainDist, floorDist);
    }

    // FractalVoxelRaymarch.compute の FractalSDF と完全一致させること
    public static float EvaluateSDF(Vector3 worldPos, int iterations, FractalTerrainType type)
    {
        switch (type)
        {
            case FractalTerrainType.MandelboxCitadel:
                return EvaluateMandelbox(worldPos, iterations);
            case FractalTerrainType.GyroidCavern:
                return EvaluateGyroidCavern(worldPos);
            default:
                return EvaluateMenger(worldPos, iterations);
        }
    }

    public static float EvaluateSDF(Vector3 worldPos, int iterations)
    {
        return EvaluateSDF(worldPos, iterations, CurrentTerrainType);
    }

    public static bool IsVoxelSolid(int cx, int cy, int cz, float voxelSize, int iterations)
    {
        Vector3 center = new Vector3(
            (cx + 0.5f) * voxelSize,
            (cy + 0.5f) * voxelSize,
            (cz + 0.5f) * voxelSize
        );
        return EvaluateSDF(center, iterations, CurrentTerrainType) <= 0f;
    }

    // 指定エリア周辺で「下に床があり、上が空いている」安全なスポーン座標を自動探索
    // 上空から真下へ走査し、「真上が空に開けていて密閉されておらず、y > 0 の安全な床」を探索
    public static Vector3 FindSafeSpawnPosition(
        Vector3 hintCenter,
        float searchMinY,
        float searchMaxY,
        float voxelSize,
        int iterations,
        FractalTerrainType type)
    {
        // 各ワールドの天井より確実に高い上空から走査を開始する
        float topStartY = Mathf.Max(searchMaxY, type == FractalTerrainType.MengerCathedral ? 12f : 48f);
        // 表面が -0.5m 以上なら spawn.y (= surfaceY + 1.35f) は必ず 0 より大きくなる
        float minSurfaceY = Mathf.Max(searchMinY, -0.5f);
        const float spawnHeightOffset = 1.35f;

        float[] ringRadii = { 0f, 4f, 9f, 15f, 22f, 32f, 44f, 58f };
        int[] ringAngles = { 1, 8, 12, 16, 20, 24, 28, 32 };

        // Pass 0: 足場が広く周囲の余白も十分な開放テラス / Pass 1: 条件を少し緩めて再探索
        for (int pass = 0; pass < 2; pass++)
        {
            float minClearance = (pass == 0) ? 1.1f : 0.7f;
            float sideCheckDist = (pass == 0) ? 1.5f : 0.85f;
            bool requireWideFloor = (pass == 0);

            for (int rIdx = 0; rIdx < ringRadii.Length; rIdx++)
            {
                float radius = ringRadii[rIdx];
                int count = ringAngles[rIdx];

                for (int a = 0; a < count; a++)
                {
                    float angle = (TwoPi * a) / count;
                    float x = hintCenter.x + Mathf.Cos(angle) * radius;
                    float z = hintCenter.z + Mathf.Sin(angle) * radius;

                    // 走査開始点が空（開放空間）でなければスキップ
                    if (EvaluateSDF(new Vector3(x, topStartY, z), iterations, type) <= 0.5f)
                    {
                        continue;
                    }

                    // 上空から真下へ走査し、最初に当たった固体表面だけを評価（屋根の下・密閉空間には潜らない）
                    for (float y = topStartY - 0.5f; y >= minSurfaceY; y -= 0.5f)
                    {
                        float d = EvaluateSDF(new Vector3(x, y, z), iterations, type);
                        if (d <= 0f)
                        {
                            // 二分探索で正確な表面Y座標を求める
                            float lowY = y;
                            float highY = y + 0.5f;
                            for (int b = 0; b < 5; b++)
                            {
                                float midY = 0.5f * (lowY + highY);
                                if (EvaluateSDF(new Vector3(x, midY, z), iterations, type) <= 0f)
                                    lowY = midY;
                                else
                                    highY = midY;
                            }

                            float surfaceY = highY;
                            Vector3 spawn = new Vector3(x, surfaceY + spawnHeightOffset, z);

                            // Y座標 > 0 を厳守
                            if (spawn.y <= 0.25f) break;

                            bool clearCenter = EvaluateSDF(spawn, iterations, type) >= minClearance;
                            bool clearHead = EvaluateSDF(spawn + Vector3.up * 2.5f, iterations, type) >= minClearance;
                            bool clearSides =
                                EvaluateSDF(spawn + Vector3.right * sideCheckDist, iterations, type) >= 0.6f &&
                                EvaluateSDF(spawn - Vector3.right * sideCheckDist, iterations, type) >= 0.6f &&
                                EvaluateSDF(spawn + Vector3.forward * sideCheckDist, iterations, type) >= 0.6f &&
                                EvaluateSDF(spawn - Vector3.forward * sideCheckDist, iterations, type) >= 0.6f;

                            bool solidFloor = true;
                            if (requireWideFloor)
                            {
                                float floorSampleY = surfaceY - 0.45f;
                                solidFloor =
                                    EvaluateSDF(new Vector3(x + 0.5f, floorSampleY, z), iterations, type) <= 0.05f &&
                                    EvaluateSDF(new Vector3(x - 0.5f, floorSampleY, z), iterations, type) <= 0.05f &&
                                    EvaluateSDF(new Vector3(x, floorSampleY, z + 0.5f), iterations, type) <= 0.05f &&
                                    EvaluateSDF(new Vector3(x, floorSampleY, z - 0.5f), iterations, type) <= 0.05f;
                            }

                            if (clearCenter && clearHead && clearSides && solidFloor)
                            {
                                return spawn;
                            }

                            // 最初の表面が不適なら、下の密閉空間へ潜らず次のXZ候補へ移る
                            break;
                        }
                    }
                }
            }
        }

        // フォールバックでも必ず y > 0 の上空に出す
        return new Vector3(hintCenter.x, Mathf.Max(topStartY, 10f), hintCenter.z);
    }

    public static bool RaycastVoxel(
        Vector3 origin,
        Vector3 direction,
        float maxDistance,
        float voxelSize,
        int iterations,
        out float hitDistance,
        out Vector3 hitNormal)
    {
        hitDistance = maxDistance;
        hitNormal = -direction;

        float t = 0f;
        float enterBand = voxelSize * 2.2f;
        float exitBand = voxelSize * 3.8f;

        float rdx = Mathf.Abs(direction.x) < 1e-6f ? (direction.x >= 0f ? 1e-6f : -1e-6f) : direction.x;
        float rdy = Mathf.Abs(direction.y) < 1e-6f ? (direction.y >= 0f ? 1e-6f : -1e-6f) : direction.y;
        float rdz = Mathf.Abs(direction.z) < 1e-6f ? (direction.z >= 0f ? 1e-6f : -1e-6f) : direction.z;

        float invX = 1f / rdx;
        float invY = 1f / rdy;
        float invZ = 1f / rdz;

        int stepX = direction.x >= 0f ? 1 : -1;
        int stepY = direction.y >= 0f ? 1 : -1;
        int stepZ = direction.z >= 0f ? 1 : -1;

        float offX = stepX > 0 ? 1f : 0f;
        float offY = stepY > 0 ? 1f : 0f;
        float offZ = stepZ > 0 ? 1f : 0f;

        float tDeltaX = Mathf.Abs(voxelSize * invX);
        float tDeltaY = Mathf.Abs(voxelSize * invY);
        float tDeltaZ = Mathf.Abs(voxelSize * invZ);

        for (int iter = 0; iter < 64; iter++)
        {
            if (t >= maxDistance) return false;

            Vector3 pos = origin + direction * t;
            float dist = EvaluateSDF(pos, iterations);

            if (dist > enterBand)
            {
                t += Mathf.Max(dist - voxelSize * 0.9f, voxelSize * 0.5f);
                continue;
            }

            int cx = Mathf.FloorToInt(pos.x / voxelSize);
            int cy = Mathf.FloorToInt(pos.y / voxelSize);
            int cz = Mathf.FloorToInt(pos.z / voxelSize);

            if (IsVoxelSolid(cx, cy, cz, voxelSize, iterations))
            {
                hitDistance = t;
                hitNormal = -direction;
                return true;
            }

            float tMaxX = ((cx + offX) * voxelSize - pos.x) * invX;
            float tMaxY = ((cy + offY) * voxelSize - pos.y) * invY;
            float tMaxZ = ((cz + offZ) * voxelSize - pos.z) * invZ;

            float localT = 0f;
            for (int dda = 0; dda < 64; dda++)
            {
                Vector3 n = Vector3.zero;
                if (tMaxX < tMaxY)
                {
                    if (tMaxX < tMaxZ)
                    {
                        localT = tMaxX;
                        tMaxX += tDeltaX;
                        cx += stepX;
                        n.x = -stepX;
                    }
                    else
                    {
                        localT = tMaxZ;
                        tMaxZ += tDeltaZ;
                        cz += stepZ;
                        n.z = -stepZ;
                    }
                }
                else
                {
                    if (tMaxY < tMaxZ)
                    {
                        localT = tMaxY;
                        tMaxY += tDeltaY;
                        cy += stepY;
                        n.y = -stepY;
                    }
                    else
                    {
                        localT = tMaxZ;
                        tMaxZ += tDeltaZ;
                        cz += stepZ;
                        n.z = -stepZ;
                    }
                }

                if (t + localT >= maxDistance) return false;

                Vector3 center = new Vector3((cx + 0.5f) * voxelSize, (cy + 0.5f) * voxelSize, (cz + 0.5f) * voxelSize);
                float cellDist = EvaluateSDF(center, iterations);
                if (cellDist <= 0f)
                {
                    hitDistance = t + localT;
                    hitNormal = n;
                    return true;
                }

                if (cellDist > exitBand)
                {
                    t += localT + voxelSize * 0.1f;
                    break;
                }

                if (dda == 63)
                {
                    t += localT + voxelSize * 0.1f;
                }
            }
        }

        return false;
    }
}