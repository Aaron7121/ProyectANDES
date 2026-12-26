using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Escalar por debajo (Joel, 25 dic 2026). Hacia el techo entran poco a poco clips propios: cuerpo pegado, brazos
    /// estirados y pies puestos. En calma ya no cuelga en vertical, porque el gorro queda por encima de las manos y no cabe. En
    /// un latigazo se suelta igual que en la pared, pero cae solo hasta donde la cabeza no toca.
    /// <para>Al agarrarse y al soltarse la raíz gira de golpe. Lo visible sale de donde estaba, con la velocidad que traía, y
    /// gira alrededor del pecho mientras las manos buscan el techo; los pies llegan al final.</para>
    /// Con <see cref="ClimberVisualTuning.roofPose"/> 0 no hace nada (el cuy).
    /// </summary>
    public partial class ClimberVisual
    {
        const float RoofGrab = 0.5f;      // a partir de aquí, agarrarse es agarrarse a un techo
        const float SettleFeet = 0.35f;   // parte del giro que falta cuando los pies ya buscan el techo
        const float SettleDone = 0.005f;
        const float ReachOut = 0.12f;     // metros que se abren las manos al subirlas, para no pasar por el gorro
        const float MaxSettleSpeed = 4f;  // m/s que se conservan al agarrarse
        const float RoofSeconds = 0.2f;

        float roofWeight;
        bool settling, sagged;
        float settle, settleSpeed;                // parte del giro que falta: 1 al empezar, 0 al terminar
        Vector3 settleOffset, settleOffsetSpeed;  // lo que le falta al pecho, en el espacio de la base
        Quaternion settleTurn = Quaternion.identity;
        Vector3 drawnPosition;                    // la última pose dibujada, con balanceo, en el espacio de su base
        Quaternion drawnRotation = Quaternion.identity;

        // La cara agarrada, para que la cabeza no entre tampoco mientras se suelta.
        bool hasRoof;
        Transform roofFrame;
        Vector3 roofPoint, roofNormal;

        Transform head;
        Vector3 skull, hat; // centros de la cabeza y del pompón, en el espacio del hueso
        bool hasRoofParameters;

        float RoofTarget(ClimberVisualTuning t) =>
            t.roofPose * RoofPose.Weight(transform.forward.y, t.roofFromDegrees, t.roofToDegrees);

        /// <summary>Lo que agarra, o acaba de soltar, es un techo para lo que se ve.</summary>
        public bool UnderRoof => roofWeight >= RoofGrab || (sync.State == ClimberState.Climb && RoofTarget(Procedural) >= RoofGrab);

        /// <summary>Segundos del giro al agarrarse a un techo o soltarse de él.</summary>
        public float RoofTurnSeconds => Procedural.roofTurnSeconds;

        void MeasureHead()
        {
            if (animator == null || !animator.isHuman || visual == null) return;
            head = animator.GetBoneTransform(HumanBodyBones.Head);
            if (head == null) return;
            ClimberVisualTuning t = Procedural;
            // Aquí el modelo aún tiene la pose del FBX: de pie, mirando a su +Z.
            skull = head.InverseTransformPoint(head.position + visual.up * t.headHeight);
            hat = head.InverseTransformPoint(head.position + visual.up * t.hatHeight - visual.forward * HatBack);
        }

        const float HatBack = 0.06f; // el pompón cae hacia la nuca

        void UpdateRoof(ClimberVisualTuning t, bool climbing, bool grabbed, float dt)
        {
            float target = climbing ? RoofTarget(t) : 0f;
            roofWeight = grabbed ? target : Mathf.Lerp(target, roofWeight, Mathf.Exp(-dt / RoofSeconds));
        }

        // Empieza a llevar lo visible de donde está (position, rotation) a la raíz nueva, en el espacio de la base. La velocidad va
        // en mundo.
        void StartSettle(Vector3 position, Quaternion rotation, Vector3 root, Quaternion rootRotation, Transform frame, Vector3 speed)
        {
            settling = true;
            sagged = false;
            settle = 1f;
            settleSpeed = 0f;
            settleOffset = position + InFrame(frame, rotation * Chest) - (root + InFrame(frame, rootRotation * Chest));
            speed = Vector3.ClampMagnitude(speed, MaxSettleSpeed);
            settleOffsetSpeed = frame != null ? frame.InverseTransformVector(speed) : speed;
            float side = transform.InverseTransformDirection(speed).x;
            settleTurn = RoofPose.Choose(Quaternion.Inverse(rootRotation) * rotation, Mathf.Abs(side) > 0.3f ? side : 1f);
            // El balanceo ya va dentro de la pose de salida.
            swing = ClimberSwingState.Rest;
            stretch = stretchSpeed = Vector3.zero;
            bodyOffset = Vector3.zero;
        }

        Vector3 Chest => Vector3.up * (motor.ClimbTuning != null ? motor.ClimbTuning.gripHeight : 1.2f);

        // Metros con los ejes de la base, a su espacio: los huesos del coloso tienen escala.
        static Vector3 InFrame(Transform frame, Vector3 metres) =>
            frame == null ? metres : frame.InverseTransformVector(frame.rotation * metres);

        // Desfase de lo visible respecto a la raíz mientras gira. Gira sobre el pecho: sobre los pies, la cabeza haría un arco de
        // más de un metro.
        void StepSettle(ClimberVisualTuning t, bool climbing, Quaternion rootRotation, Transform frame, float dt)
        {
            if (!settling) return;
            settle = RoofPose.Settle(settle, ref settleSpeed, t.roofTurnSeconds, dt);
            settleOffset = RoofPose.Settle(settleOffset, ref settleOffsetSpeed, t.roofTurnSeconds, dt);
            // Los brazos cogen el peso: el cuerpo cede un poco y vuelve.
            if (!sagged && settle < SettleFeet)
            {
                sagged = true;
                if (climbing) stretchSpeed.z -= t.roofCatchSag;
            }
            rotationOffset = RoofPose.Partial(settleTurn, settle);
            offset = settleOffset + InFrame(frame, rootRotation * (Chest - rotationOffset * Chest));
            if (settle < SettleDone && settleOffset.sqrMagnitude < 1e-5f) settling = false;
        }

        // Bajo un techo el cuerpo cuelga y se balancea, pero no más de lo que deja la cabeza.
        ClimberSwingSettings RoofSwing(ClimberVisualTuning t, Vector3 position, Quaternion rotation, Vector3 pivotWorld)
        {
            ClimberSwingSettings s = t.Swing;
            if (roofWeight <= 0.001f || head == null) return s;
            Quaternion toRoot = Quaternion.Inverse(transform.rotation);
            float surface = Vector3.Dot(SurfacePoint - pivotWorld, transform.forward);
            float limit = Mathf.Min(Room(skull, t.headRadius), Room(hat, t.hatRadius));
            s.BracedMaxPitch = Mathf.Lerp(s.BracedMaxPitch, Mathf.Min(s.BracedMaxPitch, limit), roofWeight);
            s.FreeHangMaxPitch = Mathf.Lerp(s.FreeHangMaxPitch, Mathf.Min(s.FreeHangMaxPitch, limit), roofWeight);
            s.FreeHangMaxTwist = Mathf.Lerp(s.FreeHangMaxTwist, Mathf.Min(s.FreeHangMaxTwist, t.roofMaxTwist * Mathf.Deg2Rad), roofWeight);
            return s;

            float Room(Vector3 bone, float radius)
            {
                Vector3 drawn = position + rotation * visual.InverseTransformPoint(head.TransformPoint(bone));
                Vector3 fromHands = toRoot * (drawn - pivotWorld);
                return RoofPose.MaxPitch(fromHands.y, -fromHands.z, surface, radius);
            }
        }

        Vector3 SurfacePoint =>
            transform.position + transform.forward * (motor.ClimbTuning != null ? motor.ClimbTuning.surfaceOffset : 0.45f);

        // Última red: si aun así la cabeza entraría en la cara agarrada, el cuerpo se separa lo justo.
        void KeepHeadOut(ClimberVisualTuning t, bool climbing, Transform frame)
        {
            if (head == null || t.roofPose <= 0f) return;
            if (climbing)
            {
                hasRoof = roofWeight > 0.001f;
                roofFrame = frame;
                roofPoint = frame.InverseTransformPoint(SurfacePoint);
                roofNormal = frame.InverseTransformDirection(-transform.forward);
            }
            if (!hasRoof || !(climbing || settling) || !Usable(roofFrame))
            {
                hasRoof = false;
                return;
            }
            // Al empezar a girar ya está fuera; el peso entra con el giro para que no haya tirón.
            float weight = climbing ? roofWeight : 1f;
            if (settling) weight = Mathf.Lerp(weight, 1f, settle * 4f) * Mathf.Clamp01((1f - settle) * 8f);
            Vector3 point = roofFrame.TransformPoint(roofPoint), normal = roofFrame.TransformDirection(roofNormal);
            float inside = Mathf.Max(t.headRadius - Vector3.Dot(head.TransformPoint(skull) - point, normal),
                                     t.hatRadius - Vector3.Dot(head.TransformPoint(hat) - point, normal));
            if (inside > 0f) visual.position += normal * (inside * weight);
        }

        // Mientras el cuerpo gira, cada mano sube recta desde su hombro hacia el techo y al final va a su agarre. Si no, los
        // brazos se cruzarían: el agarre de cada mano está al otro lado hasta que termina la vuelta.
        Vector3 SettleReach(ClimberVisualTuning t, int hand, Vector3 hold)
        {
            if (!settling || roofWeight <= 0f) return hold;
            float up = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.6f, settle));
            Vector3 shoulder = rig.Root(hand), normal = -transform.forward;
            float gap = Vector3.Dot(shoulder - SurfacePoint, normal) - t.handSurfaceOffset;
            Vector3 outward = hand == ClimberLimbRig.LeftHand ? -visual.right : visual.right;
            return Vector3.Lerp(hold, shoulder - normal * gap + outward * ReachOut, up);
        }

        void ApplyRoofAnimator()
        {
            if (!hasRoofParameters) return;
            animator.SetFloat(RoofId, roofWeight);
            // Aguantando un tirón o sin pies, manda lo de siempre: encogerse y colgar.
            animator.SetFloat(RoofStillId, roofWeight * (1f - Mathf.Max(braceWeight, hangPose.Weight)));
        }

        void ResetRoof()
        {
            roofWeight = 0f;
            settling = hasRoof = false;
            settle = 0f;
        }

        static readonly int RoofId = Animator.StringToHash("Roof");
        static readonly int RoofStillId = Animator.StringToHash("RoofStill");
    }
}
