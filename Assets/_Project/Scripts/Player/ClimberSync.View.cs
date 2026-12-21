using ANDES.Core;
using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// El escalador visto desde otros módulos (S4 · B1, issue #82; ADR-021): <see cref="IClimberView"/> sobre la
    /// replicación, sin componente nuevo en el prefab. En el dueño el agarre sale del motor; en las demás copias, de la
    /// última pose que envió el dueño (base + pose local), que es lo más reciente que sabe esta máquina. Encounter
    /// la usa en el anfitrión para validar quién activa un punto débil.
    /// </summary>
    public partial class ClimberSync : IImpactTarget
    {
        ClimberInput input;
        ClimberLife life;
        readonly PressIntent activate = new();
        int activateTickFrame = -1;

        /// <summary>Centro del cuerpo (el del CharacterController) en mundo, tal como se ve en esta máquina.</summary>
        public Vector3 BodyCenter => transform.TransformPoint(body.center);

        // Las ondas usan la misma muestra para la base, los pies y el salto. La interpolación visual de
        // los compañeros aún puede mostrarlos dentro de una huella de la que ya salieron.
        public bool OnGround
        {
            get
            {
                if (IsOwner) return motor.OnWalkableGround && motor.StandingSurface == null;
                ClimbSnapshot latest = pose.Value;
                return latest.IsSet && latest.Base.Equals(ClimbSnapshot.WorldBase) &&
                       latest.State is ClimberState.Walk or ClimberState.Rest;
            }
        }

        public Vector3 ImpactCenter
        {
            get
            {
                if (IsOwner) return BodyCenter;
                ClimbSnapshot latest = pose.Value;
                if (!latest.IsSet || !TryResolveFrame(latest.Base, out Transform frame, out _)) return BodyCenter;
                ClimbSpace.ToWorld(frame, latest.Position, latest.Rotation, out Vector3 position, out Quaternion rotation);
                return position + rotation * Vector3.Scale(transform.lossyScale, body.center);
            }
        }

        public bool Riding(Transform root)
        {
            if (root == null) return false;
            if (IsOwner) return BaseFrame != null && BaseFrame.IsChildOf(root);
            ClimbSnapshot latest = pose.Value;
            return latest.IsSet && TryResolveFrame(latest.Base, out Transform frame, out bool onWorld) &&
                   !onWorld && frame.IsChildOf(root);
        }

        /// <summary>
        /// Agarrado y escalando: superficie agarrada y centro del cuerpo en su espacio local. Las partes del coloso no
        /// tienen escala (ADR-017), así que una distancia en ese espacio es la misma en mundo.
        /// </summary>
        public bool TryGetGrip(out Transform frame, out Vector3 localBodyCenter)
        {
            frame = null;
            localBodyCenter = default;
            Vector3 position;
            Quaternion rotation;

            if (IsOwner)
            {
                if (motor.State != ClimberState.Climb) return false;
                ClimbAnchor anchor = motor.Anchor;
                if (!anchor.IsValid) return false;
                frame = anchor.Surface.Frame;
                position = anchor.LocalPosition;
                rotation = anchor.LocalRotation;
            }
            else
            {
                ClimbSnapshot latest = pose.Value;
                if (!latest.IsSet || latest.State != ClimberState.Climb) return false;
                if (!TryResolveFrame(latest.Base, out frame, out bool onWorld) || onWorld)
                {
                    frame = null;
                    return false;
                }
                position = latest.Position;
                rotation = latest.Rotation;
            }

            // La pose replicada es la de los pies; el centro del cuerpo va del CharacterController, girado con el cuerpo.
            localBodyCenter = position + rotation * Vector3.Scale(transform.lossyScale, body.center);
            return true;
        }

        /// <summary>Vida a cero. El desplomado con rescate llega en el B6 (issue #87).</summary>
        public bool IsIncapacitated => life != null && life.Normalized <= 0f;

        /// <summary>Solo el dueño: quiere activar este frame (mantener o alternar, <see cref="ControlPreferences"/>).</summary>
        public bool ActivateWanted
        {
            get
            {
                if (!IsOwner) return false;
                TickActivate();
                return activate.Wanted;
            }
        }

        public void CancelActivate() => activate.Cancel();

        void AwakeView()
        {
            input = GetComponent<ClimberInput>();
            life = GetComponent<ClimberLife>();
        }

        // Una vez por frame, la lea quien la lea antes: en alternar no se pierde ningún toque.
        void TickActivate()
        {
            if (activateTickFrame == Time.frameCount) return;
            activateTickFrame = Time.frameCount;
            if (input == null) return;
            activate.Tick(input.ActivateMode, input.ActivateHeld, input.ActivatePressedThisFrame);
        }
    }
}
