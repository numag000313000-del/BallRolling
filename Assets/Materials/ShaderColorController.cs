using UnityEngine;

public class ShaderColorController : MonoBehaviour
{
    private Material targetMaterial;

    [Header("ターゲット（プレイヤーなど）")]
    public Transform playerTransform;

    void Start()
    {
        Renderer renderer = GetComponent<Renderer>();
        if (renderer != null)
        {
            // インスタンス化されたマテリアルを取得
            targetMaterial = renderer.material;
        }

        if (playerTransform == null)
        {
            GameObject player = GameObject.FindWithTag("Player");
            if (player != null)
            {
                playerTransform = player.transform;
            }
        }
    }

    void Update()
    {
        if (targetMaterial == null || playerTransform == null) return;

        // プレイヤーの「世界空間での3D座標（Vector3）」を取得してそのままシェーダーへ送る
        Vector3 playerPosition = playerTransform.position;
        targetMaterial.SetVector("_PlayerPos", playerPosition);
    }
}