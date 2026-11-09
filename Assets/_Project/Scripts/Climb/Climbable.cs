using ANDES.Player;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Climb
{
    /// <summary>
    /// Marca un objeto con collider como superficie escalable (S1 · B4, issue #30; ADR-006, decisión 2): la pared del
    /// S1, la plataforma del S2 y los huesos del coloso del S3. El escalador solo se agarra a lo que lo tiene (en su
    /// collider o en un padre) y guarda el agarre en el espacio local de este transform, así que lo sigue cuando se
    /// mueve. Zonas continuas, no asideros sueltos: cualquier cara bastante empinada del collider se escala. Para
    /// descansar no hace falta marca: basta cualquier superficie pisable (ADR-008).
    /// <para>Debe estar dentro de un NetworkObject spawneado: C2 (issue #32) la identifica en red con
    /// <see cref="NetworkBehaviourReference"/>, y sin spawnear no se puede agarrar.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public class Climbable : NetworkBehaviour, IClimbSurface
    {
        public Transform Frame => transform;
        public bool IsGrippable => isActiveAndEnabled && IsSpawned;

#if UNITY_EDITOR
        void OnValidate()
        {
            if (GetComponentInParent<NetworkObject>(true) == null)
                Debug.LogWarning($"[{nameof(Climbable)}] {name} no está dentro de un NetworkObject: no se podrá " +
                                 "agarrar (ADR-006).", this);
        }
#endif
    }
}
