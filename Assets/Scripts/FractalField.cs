using UnityEngine;

public static class FractalField
{
    public const float CellSize = 128f;
    public const float HalfCell = 64f;

    // 浮動小数点のfrac誤差を排除するため、[-CellSize/2, CellSize/2) へ安全に折り返す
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

    // FractalVoxelRaymarch.compute の FractalSDF と完全一致させること
    public static float EvaluateSDF(Vector3 worldPos, int iterations)
    {
        float floorDist = worldPos.y + CellSize;

        // +32m オフセットで (0,0) 付近を平らなテラスにする
        float px = RepeatCentered(worldPos.x + 32f, CellSize);
        float pz = RepeatCentered(worldPos.z + 32f, CellSize);
        float py = worldPos.y + HalfCell;

        float invHalf = 1f / HalfCell;
        float qx = px * invHalf;
        float qy = py * invHalf;
        float qz = pz * invHalf;

        float d = SdBox(qx, qy, qz, 1f, 1f, 1f);

        float s = 1f;
        for (int m = 0; m < iterations; m++)
        {
            // fracを使わない折り返し（Folding）によるメンガーのスポンジ
            float ax = Mathf.Abs(qx * s);
            float ay = Mathf.Abs(qy * s);
            float az = Mathf.Abs(qz * s);

            // [0, 2] の三角波へ折り返す（境界不連続なし）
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

        float mengerDist = d * HalfCell;
        return Mathf.Min(mengerDist, floorDist);
    }

    public static bool IsVoxelSolid(int cx, int cy, int cz, float voxelSize, int iterations)
    {
        Vector3 center = new Vector3(
            (cx + 0.5f) * voxelSize,
            (cy + 0.5f) * voxelSize,
            (cz + 0.5f) * voxelSize
        );
        return EvaluateSDF(center, iterations) <= 0f;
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