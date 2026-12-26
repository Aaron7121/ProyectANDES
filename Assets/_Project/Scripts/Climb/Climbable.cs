using ANDES.Colossus;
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
    /// <para>En un hueso del coloso pasa al escalador la Sacudida de este frame (S3 · B4, issue #70; ADR-020), que
    /// calcula <see cref="ColossusBody"/> en cada máquina a partir del estado replicado.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public class Climbable : NetworkBehaviour, IClimbSurface
    {
        ColossusBody colossus;
        MovingBody platform;
        IBalanceSource balanceSource;
        bool searched;

        //Correccion de bug
        bool founded;

        public Transform Frame => transform;
        public bool IsGrippable => isActiveAndEnabled && IsSpawned;

        ColossusBody Body
        {
            get
            {
                // Se busca la primera vez que hace falta (en Awake no basta: las pruebas en el Editor no lo llaman).
                if (!searched)
                {
                    colossus = GetComponentInParent<ColossusBody>(true);
                    if (colossus == null)
                    {
                        balanceSource = GetComponentInParent<IBalanceSource>(true);
                        platform = GetComponentInParent<MovingBody>(true);
                    }
                    searched = true;
                }
                return colossus;
            }
        }

        public SurfaceShake Shake =>
            Body == null ? SurfaceShake.None
            : Body.CurrentShake.Lull ? SurfaceShake.Lull
            : ToSurface(Body.CurrentShake.Stage);
        public double BalanceStart
        {
            get
            {
                // También en los respiros: es la misma Sacudida y quien está de pie solo resbala una vez.
                if (Body != null)
                    return Body.CurrentShake.Stage == ColossusShakeStage.Shake ? Body.CurrentShake.Start : double.NaN;
                // El banco móvil prueba el equilibrio de pie sin alterar el agarre ni consumir aliento.
                if (balanceSource is Behaviour { isActiveAndEnabled: true }) return balanceSource.BalanceStart;
                if (platform == null || !platform.IsMoving || platform.Tuning == null ||
                    platform.Tuning.balanceTestSeconds <= 0f) return double.NaN;
                double period = platform.Tuning.balanceTestSeconds;
                double start = platform.State.ChangeTime;
                return start + System.Math.Floor((platform.SampleTime - start) / period) * period;
            }
        }

        /// <summary>Lo que ve el escalador de cada etapa: el aviso y la Sacudida; al enderezarse ya no hay regla.</summary>
        public static SurfaceShake ToSurface(ColossusShakeStage stage) => stage switch
        {
            ColossusShakeStage.Telegraph => SurfaceShake.Warning,
            ColossusShakeStage.Shake => SurfaceShake.Shaking,
            _ => SurfaceShake.None,
        };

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
