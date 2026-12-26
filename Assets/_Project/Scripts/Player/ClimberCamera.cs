using ANDES.Core;
using Unity.Cinemachine;
using Unity.Cinemachine.TargetTracking;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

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
        CinemachineDeoccluder obstacles;
        CameraFraming framing;
        CameraFollow follow;
        Transform pivot; // lo que sigue la cámara con el seguimiento suave
        SpeedLimits limits;
        ClimberState previousState;
        byte teleportCount;
        ClimberMotor motor;
        CinemachineImpulseListener listener;
        CinemachineImpulseDefinition impulse;
        Gamepad vibrating;
        float vibrationStart, vibrationStrength;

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
            if (motor != null && motor.ClimbTuning != null) limits = SpeedLimits.From(tuning, motor.ClimbTuning);
            previousState = motor != null ? motor.State : ClimberState.Rest;
            pivot = new GameObject("Punto de cámara (local)").transform;
            pivot.position = cameraTarget.position;
            follow = default;
            ConfigureObstacles();
            // La distancia al jugador ya atenúa las dos salidas. No atenuar de nuevo por la posición de la cámara.
            impulse = new CinemachineImpulseDefinition
            {
                ImpulseChannel = 1 << 1,
                ImpulseType = CinemachineImpulseDefinition.ImpulseTypes.Uniform,
                ImpulseShape = CinemachineImpulseDefinition.ImpulseShapes.Rumble,
                ImpulseDuration = tuning.impactSeconds,
            };
            listener = rig.gameObject.AddComponent<CinemachineImpulseListener>();
            listener.ChannelMask = impulse.ImpulseChannel;
            listener.ApplyAfter = CinemachineCore.Stage.Noise;
            listener.SignalCombinationMode = CinemachineImpulseListener.SignalCombinationModes.UseLargest;
            listener.Gain = input.CameraShake;
            EventBus.Subscribe<GroundImpact>(OnImpact);

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        void ConfigureObstacles()
        {
            if (!rig.TryGetComponent(out obstacles))
                obstacles = rig.gameObject.AddComponent<CinemachineDeoccluder>();
            obstacles.CollideAgainst = tuning.cameraObstacles;
            obstacles.IgnoreTag = "Player";
            obstacles.MinimumDistanceFromTarget = tuning.cameraRadius;
            obstacles.AvoidObstacles.Enabled = true;
            // Proteger la línea de visión al personaje, aunque la mirada se adelante al correr.
            obstacles.AvoidObstacles.UseFollowTarget.Enabled = true;
            obstacles.AvoidObstacles.MinimumOcclusionTime = tuning.cameraOcclusionDelay;
            obstacles.AvoidObstacles.CameraRadius = tuning.cameraRadius;
            ApplyObstacleDamping();
        }

        void ApplyObstacleDamping()
        {
            obstacles.AvoidObstacles.Damping = tuning.cameraRecovery;
            obstacles.AvoidObstacles.DampingWhenOccluded = tuning.cameraPullIn;
        }

        public override void OnNetworkDespawn()
        {
            EventBus.Unsubscribe<GroundImpact>(OnImpact);
            StopVibration();
            if (rig != null) Destroy(rig.gameObject);
            if (pivot != null) Destroy(pivot.gameObject);
            rig = null;
            orbit = null;
            pivot = null;

            if (IsOwner)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        void Update()
        {
            if (orbit == null) return; // solo el dueño tiene rig
            listener.Gain = input.CameraShake;
            UpdateVibration();

            if (motor != null && teleportCount != motor.TeleportCount)
            {
                teleportCount = motor.TeleportCount;
                framing = new CameraFraming(transform.eulerAngles.y, tuning.cameraPitch.x);
                follow = default; // corte: al reaparecer no se cruza el escenario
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
            Transform followed = FollowTarget(Time.deltaTime);
            ApplyObstacleDamping();
            orbit.TargetOffset = framing.Lead;
            composer.TargetOffset = followed.InverseTransformDirection(framing.Lead);
        }

        // Con el seguimiento suave la cámara va detrás de un punto propio y no del personaje. Se decide en cada frame para
        // poder comparar en Play. El retardo ya está en el punto: el de Cinemachine se sumaría.
        Transform FollowTarget(float dt)
        {
            bool smooth = tuning.SmoothFollow;
            ClimberState state = motor != null ? motor.State : ClimberState.Rest;
            // El doble de lo que puede moverse, como en ClimberVisual: más es un cambio de postura.
            follow = smooth ? follow : default;
            if (smooth)
            {
                follow.Advance(tuning, cameraTarget.position, 2f * limits.For(previousState, state) * dt, framing.Yaw, dt);
                pivot.position = follow.Point;
            }
            previousState = state;
            Transform followed = smooth ? pivot : cameraTarget;
            if (rig.Target.TrackingTarget != followed) rig.Target.TrackingTarget = followed;
            orbit.TrackerSettings.PositionDamping = smooth ? Vector3.zero : tuning.cameraPositionDamping;
            return followed;
        }

        void OnImpact(GroundImpact hit)
        {
            if (hit.Stage != ImpactStage.Hit || !isActiveAndEnabled || listener == null) return;
            float strength = tuning.ImpactIntensity(hit.Strength, Vector3.Distance(hit.Point, transform.position),
                motor != null && ClimberTransitions.IsAttached(motor.State));
            if (strength <= 0f) return;

            if (input.CameraShake > 0f && tuning.impactCameraMeters > 0f)
            {
                impulse.ImpulseDuration = tuning.impactSeconds;
                impulse.CreateEvent(hit.Point, Vector3.down * (strength * tuning.impactCameraMeters));
            }

            if (input.Gamepad == null || input.GamepadRumble <= 0f) return;
            if (vibrating != input.Gamepad) StopVibration();
            if (strength < RemainingVibration()) return;
            vibrating = input.Gamepad;
            vibrationStrength = strength;
            vibrationStart = Time.unscaledTime;
            UpdateVibration();
        }

        float RemainingVibration() => tuning.impactSeconds <= 0f ? 0f :
            vibrationStrength * Mathf.Clamp01(1f - (Time.unscaledTime - vibrationStart) / tuning.impactSeconds);

        void UpdateVibration()
        {
            if (vibrating == null) return;
            float intensity = RemainingVibration() * input.GamepadRumble;
            if (intensity <= 0f || !vibrating.added || vibrating != input.Gamepad)
            {
                StopVibration();
                return;
            }
            Vector2 speeds = tuning.impactMotors * intensity;
            vibrating.SetMotorSpeeds(Mathf.Clamp01(speeds.x), Mathf.Clamp01(speeds.y));
        }

        void OnDisable() => StopVibration();

        void OnApplicationPause(bool paused)
        {
            if (paused) StopVibration();
        }

        void StopVibration()
        {
            if (vibrating != null && vibrating.added) vibrating.SetMotorSpeeds(0f, 0f);
            vibrating = null;
            vibrationStrength = 0f;
        }
    }
}
