using ANDES.Player;
using UnityEngine;

namespace ANDES.Climb
{
    /// <summary>
    /// Zona lisa del coloso (GDD 5.2, ADR-029): el collider de este GameObject no se agarra, aunque su hueso lleve
    /// <see cref="Climbable"/>. Se pisa y arrastra con el coloso como el resto. La pone el montaje de la capa de agarre en
    /// las caras pintadas con AG_Liso en Blender. Como manda el primer obstáculo (<see cref="ClimbProbe"/>), un parche
    /// liso delante de una zona escalable la tapa.
    /// </summary>
    [DisallowMultipleComponent]
    public class SmoothSurface : MonoBehaviour, ISmoothSurface
    {
#if UNITY_EDITOR
        void OnDrawGizmosSelected()
        {
            if (!TryGetComponent(out MeshCollider c) || c.sharedMesh == null) return;
            Gizmos.color = new Color(0.9f, 0.2f, 0.2f, 0.6f);
            Gizmos.DrawWireMesh(c.sharedMesh, transform.position, transform.rotation, transform.lossyScale);
        }
#endif
    }
}
