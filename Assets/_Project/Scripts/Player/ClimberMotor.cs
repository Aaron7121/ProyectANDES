using System;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Estados de locomoción del escalador. B2 implementa Caminar y Caer; el agarre (B4, issue #30) añade Escalar y
    /// Descansar.
    /// </summary>
    public enum ClimberState
    {
        /// <summary>Caminar: en el suelo, con CharacterController.</summary>
        Walk,

        /// <summary>Caer: en el aire tras saltar o salir de un borde, con CharacterController.</summary>
        Fall,
    }

    /// <summary>
    /// Locomoción del escalador en tercera persona (S1 · B2, issue #28). Cuerpo con CharacterController cinemático,
    /// sin Rigidbody (ADR-006, decisión 1). Movimiento relativo a la cámara; el personaje gira hacia donde camina.
    /// Solo el dueño se mueve aquí (ADR-002); las demás copias las mueve la red.
    /// </summary>
    [RequireComponent(typeof(CharacterController), typeof(ClimberInput))]
    public class ClimberMotor : NetworkBehaviour
    {
        [SerializeField, Tooltip("Asset MovementTuning con velocidades, salto y gravedad.")]
        MovementTuning tuning;

        [SerializeField, Tooltip("Separación en X entre jugadores al aparecer, en metros, para que no nazcan " +
                                 "superpuestos. Provisional hasta que el encuentro tenga puntos de aparición.")]
        float spawnSpacing = 2f;

        CharacterController body;
        ClimberInput input;
        Vector3 velocity;
        float groundedAt = float.NegativeInfinity;
        float jumpPressedAt = float.NegativeInfinity;

        /// <summary>Estado actual. Empieza en Caer y pasa a Caminar al tocar el suelo.</summary>
        public ClimberState State { get; private set; } = ClimberState.Fall;

        /// <summary>Se dispara al cambiar de estado, con (anterior, nuevo). Solo en el dueño.</summary>
        public event Action<ClimberState, ClimberState> StateChanged;

        /// <summary>Velocidad actual en m/s, en espacio de mundo. Solo tiene sentido en el dueño.</summary>
        public Vector3 Velocity => velocity;

        void Awake()
        {
            body = GetComponent<CharacterController>();
            input = GetComponent<ClimberInput>();
        }

        public override void OnNetworkSpawn()
        {
            if (!IsOwner) return;

            if (tuning == null)
                Debug.LogError($"[{nameof(ClimberMotor)}] Falta asignar MovementTuning en el prefab.", this);

            Teleport(transform.position + Vector3.right * (spawnSpacing * OwnerClientId));
        }

        void Update()
        {
            if (!IsOwner || !IsSpawned || tuning == null) return;

            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            float now = Time.time;

            if (input.JumpPressedThisFrame) jumpPressedAt = now;
            Vector3 wish = WishDirection(input.Move);

            TryJump(now);
            switch (State)
            {
                case ClimberState.Walk: TickWalk(wish, dt); break;
                case ClimberState.Fall: TickFall(wish, dt); break;
            }
            Face(wish, dt);

            CollisionFlags hits = body.Move(velocity * dt);
            AfterMove(hits, now);
        }

        /// <summary>Coloca al personaje sin pasar por el CharacterController, que si no deshace el cambio.</summary>
        public void Teleport(Vector3 position)
        {
            body.enabled = false;
            transform.position = position;
            body.enabled = true;
            velocity = Vector3.zero;
        }

        // Salta si hubo pulsación hace poco (búfer) y se tocó el suelo hace poco (tiempo coyote).
        void TryJump(float now)
        {
            bool buffered = now - jumpPressedAt <= tuning.jumpBufferTime;
            bool onGroundRecently = now - groundedAt <= tuning.coyoteTime;
            if (!buffered || !onGroundRecently) return;

            velocity.y = Mathf.Sqrt(2f * tuning.gravity * tuning.jumpHeight);
            jumpPressedAt = float.NegativeInfinity;
            groundedAt = float.NegativeInfinity;
            SetState(ClimberState.Fall);
        }

        void TickWalk(Vector3 wish, float dt)
        {
            Vector3 horizontal = Accelerate(wish, tuning.groundAcceleration, dt);
            velocity = new Vector3(horizontal.x, -tuning.groundSnapSpeed, horizontal.z);
        }

        void TickFall(Vector3 wish, float dt)
        {
            Vector3 horizontal = Accelerate(wish, tuning.airAcceleration, dt);
            float vertical = Mathf.Max(velocity.y - tuning.gravity * dt, -tuning.maxFallSpeed);
            velocity = new Vector3(horizontal.x, vertical, horizontal.z);
        }

        void AfterMove(CollisionFlags hits, float now)
        {
            bool grounded = body.isGrounded;
            switch (State)
            {
                case ClimberState.Walk:
                    if (grounded)
                    {
                        groundedAt = now;
                    }
                    else
                    {
                        velocity.y = 0f;
                        SetState(ClimberState.Fall);
                    }
                    break;

                case ClimberState.Fall:
                    if ((hits & CollisionFlags.Above) != 0 && velocity.y > 0f) velocity.y = 0f;
                    if (grounded && velocity.y <= 0f)
                    {
                        groundedAt = now;
                        SetState(ClimberState.Walk);
                    }
                    break;
            }
        }

        Vector3 Accelerate(Vector3 wish, float acceleration, float dt)
        {
            var current = new Vector3(velocity.x, 0f, velocity.z);
            return Vector3.MoveTowards(current, wish * tuning.walkSpeed, acceleration * dt);
        }

        void Face(Vector3 wish, float dt)
        {
            if (wish.sqrMagnitude < 1e-4f) return;
            Quaternion target = Quaternion.LookRotation(wish, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, target, tuning.turnSpeed * dt);
        }

        // Pasa la entrada (x = derecha, y = adelante) al plano horizontal según hacia dónde mira la cámara.
        static Vector3 WishDirection(Vector2 move)
        {
            if (move.sqrMagnitude < 1e-6f) return Vector3.zero;

            Transform view = Camera.main != null ? Camera.main.transform : null;
            if (view == null) return new Vector3(move.x, 0f, move.y);

            Vector3 forward = Vector3.ProjectOnPlane(view.forward, Vector3.up);
            if (forward.sqrMagnitude < 1e-4f) forward = Vector3.ProjectOnPlane(view.up, Vector3.up);
            forward.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            return forward * move.y + right * move.x;
        }

        void SetState(ClimberState next)
        {
            if (next == State) return;
            ClimberState previous = State;
            State = next;
            StateChanged?.Invoke(previous, next);
        }
    }
}
