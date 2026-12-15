using Unity.Cinemachine;
using Unity.Cinemachine.TargetTracking;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Cámara en tercera persona del escalador con Cinemachine (S1 · B2, issue #28). Solo existe para el dueño:
    /// al aparecer instancia en local (sin red) el rig de cámara y lo apunta a su propio personaje. Las copias de los
    /// demás jugadores no crean cámara. El giro sale de la acción Look con la sensibilidad de MovementTuning.
    /// </summary>
    [DefaultExecutionOrder(100)] // Después del Update del motor y antes del LateUpdate del Brain.
    [RequireComponent(typeof(ClimberInput))]
    public class ClimberCamera : NetworkBehaviour
    {
        [SerializeField, Tooltip("Prefab ClimberCameraRig: CinemachineCamera con Orbital Follow y Rotation Composer.")]
        CinemachineCamera rigPrefab;

        [SerializeField, Tooltip("Hijo vacío del personaje al que sigue la cámara.")]
        Transform cameraTarget;

        [SerializeField, Tooltip("Asset MovementTuning con distancia, FOV y sensibilidad de cámara.")]
        MovementTuning tuning;

        ClimberInput input;
        CinemachineCamera rig;
        CinemachineOrbitalFollow orbit;
        CinemachineRotationComposer composer;
        CameraFraming framing;
        byte teleportCount;
        ClimberMotor motor;

        void Awake() => input = GetComponent<ClimberInput>();

        public override void OnNetworkSpawn()
        {
            if (!IsOwner) return;

            if (rigPrefab == null || cameraTarget == null || tuning == null)
            {
                Debug.LogError($"[{nameof(ClimberCamera)}] Faltan referencias en el prefab: rig, objetivo o tuning.", this);
                return;
            }

            Camera mainCamera = Camera.main;
            if (mainCamera == null)
            {
                Debug.LogError($"[{nameof(ClimberCamera)}] La escena no tiene una cámara con la etiqueta MainCamera.", this);
                return;
            }
            if (!mainCamera.TryGetComponent<CinemachineBrain>(out _))
                mainCamera.gameObject.AddComponent<CinemachineBrain>();

            cameraTarget.localPosition = Vector3.up * tuning.cameraTargetHeight;

            rig = Instantiate(rigPrefab);
            rig.name = $"{rigPrefab.name} (local)";
            rig.Target.TrackingTarget = cameraTarget;
            rig.Lens.FieldOfView = tuning.fieldOfView;

            // El giro lo aplica este script con la sensibilidad del ScriptableObject; un controlador de ejes de
            // Cinemachine en el rig lo duplicaría.
            if (rig.TryGetComponent(out CinemachineInputAxisController axisController))
                axisController.enabled = false;

            if (!rig.TryGetComponent(out orbit) || !rig.TryGetComponent(out composer))
            {
                Debug.LogError($"[{nameof(ClimberCamera)}] El rig necesita Orbital Follow y Rotation Composer.", rig);
                Destroy(rig.gameObject);
                orbit = null;
                return;
            }

            // Espacio de mundo: la cámara no gira cuando el personaje se orienta hacia donde camina.
            orbit.TrackerSettings.BindingMode = BindingMode.WorldSpace;
            orbit.TrackerSettings.PositionDamping = tuning.cameraPositionDamping;
            orbit.Radius = tuning.cameraDistance;
            orbit.VerticalAxis.Range = tuning.pitchRange;
            orbit.VerticalAxis.Value = orbit.VerticalAxis.ClampValue(orbit.VerticalAxis.Value);
            orbit.HorizontalAxis.Value = orbit.HorizontalAxis.ClampValue(transform.eulerAngles.y); // empieza detrás

            motor = GetComponent<ClimberMotor>();
            teleportCount = motor != null ? motor.TeleportCount : (byte)0;
            framing = new CameraFraming(orbit.HorizontalAxis.Value, orbit.VerticalAxis.Value);
            ConfigureObstacles();

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        void ConfigureObstacles()
        {
            if (!rig.TryGetComponent(out CinemachineDeoccluder obstacles))
                obstacles = rig.gameObject.AddComponent<CinemachineDeoccluder>();
            obstacles.CollideAgainst = tuning.cameraObstacles;
            obstacles.IgnoreTag = "Player";
            obstacles.MinimumDistanceFromTarget = tuning.cameraRadius;
            obstacles.AvoidObstacles.Enabled = true;
            // Proteger la línea de visión al personaje, aunque la mirada se adelante al correr.
            obstacles.AvoidObstacles.UseFollowTarget.Enabled = true;
            obstacles.AvoidObstacles.MinimumOcclusionTime = tuning.cameraOcclusionDelay;
            obstacles.AvoidObstacles.CameraRadius = tuning.cameraRadius;
            obstacles.AvoidObstacles.Damping = tuning.cameraRecovery;
            obstacles.AvoidObstacles.DampingWhenOccluded = tuning.cameraPullIn;
        }

        public override void OnNetworkDespawn()
        {
            if (rig != null) Destroy(rig.gameObject);
            rig = null;
            orbit = null;

            if (IsOwner)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        void Update()
        {
            if (orbit == null) return; // solo el dueño tiene rig

            if (motor != null && teleportCount != motor.TeleportCount)
            {
                teleportCount = motor.TeleportCount;
                framing = new CameraFraming(transform.eulerAngles.y, tuning.cameraPitch.x);
                rig.PreviousStateIsValid = false;
            }

            // El ratón da píxeles por frame; el stick, una inclinación que se integra en el tiempo.
            float scale = input.LookIsPointer ? tuning.mouseSensitivity : tuning.stickSensitivity * Time.deltaTime;
            float pitchSign = tuning.invertY ? 1f : -1f;

            Vector2 look = input.Look * scale;
            look.y *= pitchSign;
            framing.Advance(tuning, motor != null ? motor.State : ClimberState.Rest,
                motor != null ? motor.Velocity : Vector3.zero, transform.forward, look, Time.deltaTime);
            orbit.HorizontalAxis.Value = orbit.HorizontalAxis.ClampValue(framing.Yaw);
            orbit.VerticalAxis.Value = orbit.VerticalAxis.ClampValue(framing.Pitch);
            orbit.Radius = tuning.cameraDistance + framing.ExtraDistance;

            // Orbital Follow usa ejes de mundo y Rotation Composer los del objetivo. Desplazar ambos
            // por igual permite mirar por delante sin cambiar el rumbo de los controles.
            orbit.TargetOffset = framing.Lead;
            composer.TargetOffset = cameraTarget.InverseTransformDirection(framing.Lead);
        }
    }
}
