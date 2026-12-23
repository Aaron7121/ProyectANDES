using System;
using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// La cuerda de un ancla en el motor del dueño (S4 · B5, issue #88; GDD 4.2 y 4.6; ADR-002 y ADR-023). El ancla la
    /// lleva el anfitrión y la dibuja el módulo Rope; aquí solo está lo que le hace al movimiento, porque el dueño mueve a
    /// su escalador: Rope le dice dónde está el ancla y cuánto mide la cuerda (<see cref="SetTether(IClimbSurface, Vector3, float)"/>) y el motor la cumple.
    /// <list type="bullet">
    /// <item>La cuerda rodea lo que se interpone (el coloso, una pared): <see cref="RopeWrap"/> guarda los apoyos y el largo
    /// se mide por ellos. Atado, trepa y camina libre dentro del largo; un paso que lo alejaría más no se da.</item>
    /// <item>La cuerda se recoge sola (<see cref="RopeCatch"/>): si cae (soltarse, agotarse, salir de un borde, salir
    /// lanzado en la Sacudida), se bloquea al bajar <see cref="ClimbTuning.ropeCatchSlack"/> por debajo de donde dejó el
    /// apoyo y lo deja colgado ahí (<see cref="ClimberState.Hang"/>), sin herida: la caída se cancela como al agarrarse.
    /// Por encima del ancla cae hasta pasarla, como en escalada de verdad. En cordada solo si otro atado sigue agarrado
    /// (<see cref="RopeBears"/>); si no, sigue cayendo y queda desatado.</item>
    /// <item>Colgado, el stick empuja el balanceo hacia donde apunta (según la cámara). Mantener el salto sube por la
    /// cuerda a la velocidad y el costo de trepar; correr (mantener, o alternar) la suelta y baja, hasta todo su largo,
    /// para balanceos más amplios. Sin subir recupera aliento a <see cref="ClimbTuning.ropeHangRecoveryPerSecond"/>.
    /// Ninguna pulsación repetida (GDD 8).</item>
    /// <item>Subiendo hasta un apoyo, seguir subiendo lo rodea hacia el ancla: así no se queda trabado bajo una arista.
    /// Si en el camino el cuerpo choca y no avanza, la cuerda no se acorta. Con el ancla en un techo sube hasta casi
    /// tocarlo (<see cref="ClimbTuning.ropeCeilingLength"/>) y lo agarra por encima de la cabeza.</item>
    /// <item>Colgado, chocar con el coloso solo frena hacia la superficie: junto a ella se sigue balanceando, y solo en
    /// suelo que se puede pisar queda de pie.</item>
    /// <item>Con la acción del ancla se suelta (<see cref="ReleaseRope"/>) con la velocidad del vaivén más un impulso hacia
    /// donde apunta el stick. Sin cuerda (el ancla se agotó) cae con la que lleva y la herida normal de la altura.</item>
    /// <item>Cuerda entre compañeros (GDD 4.2, pedido por Joel el 21 dic 2026): el ancla es el pecho del compañero y se
    /// mueve con él (<see cref="SetTether(Transform, Vector3, float)"/>). Lo sostiene mientras el compañero está agarrado
    /// o de pie (<see cref="RopeBears"/>, que pone Rope). Si deja de sostener, la cuerda queda floja y no se desata: caen
    /// juntos, y si uno se agarra o pisa suelo, para al otro. Los dos cumplen la misma cuerda, cada uno en su máquina. En
    /// una cordada en línea (A–B–C–D), quien va en medio cuelga de un vecino (su ancla, que elige Rope) y el otro solo lo
    /// limita (<see cref="SetLeash"/>).</item>
    /// <item>Contrapeso (pedido por Joel el 21 dic 2026): si los dos caen a lados distintos de una cornisa, la cuerda queda
    /// apoyada en la arista (<see cref="RopeOverEdge"/>) y cada uno sostiene al otro con su peso
    /// (<see cref="RopeCounterweight"/>). Cada uno sube y baja por su lado sin mover al otro, mientras quede cuerda. En el
    /// aire sin apoyo, la cuerda tensa reparte el tirón entre los dos en vez de soltarse.</item>
    /// </list>
    /// </summary>
    public partial class ClimberMotor
    {
        const float TautSlack = 0.02f;

        bool tethered;
        bool tetherOnWorld;          // el ancla está en mundo, sin superficie en red
        IClimbSurface tetherSurface; // la parte en que está clavada el ancla
        Vector3 tetherLocal;         // el ancla, en el espacio de esa parte (o en mundo, o del compañero)
        bool toPartner;              // atado a un compañero, no a un ancla clavada
        Transform tetherBody;        // el cuerpo del compañero, que hace de ancla y se mueve
        bool leashed;                // en medio de una cordada: el otro vecino lo limita sin sostenerlo
        Transform leashBody;
        Vector3 leashLocal;
        float leashLength;
        float tetherLength;
        float hangLength;            // largo total de la cuerda colgado: baja al subir por ella
        RopeCatch ropeCatch;         // la cuerda se recoge sola: dónde lo para si cae
        readonly RopeWrap wrap = new();
        Vector3 ropeEndLast;         // el pecho la última vez que se pusieron al día los apoyos
        Vector3 ropeAnchorLast;      // y el ancla, que entre compañeros también se mueve
        float ropePath;              // largo por los apoyos la última vez, y cuánto cambió desde la anterior
        float ropePathChange;
        float hangFixed;             // colgado: cuerda del ancla al último apoyo al terminar el frame anterior
        int ropeClimb;

        /// <summary>El dueño está atado a un ancla o a un compañero.</summary>
        public bool IsTethered => tethered && RopeHolds();

        /// <summary>
        /// Atado a un compañero (GDD 4.2, cuerda entre compañeros): el ancla es su cuerpo y se mueve con él. Si el
        /// compañero no puede sostenerlo (<see cref="RopeBears"/> falso), la cuerda queda floja pero no se desata: si
        /// vuelve a sostener, lo para.
        /// </summary>
        public bool TetheredToPartner => IsTethered && toPartner;

        /// <summary>La parte en que está clavada el ancla, si está atado y se puede usar; si no, null.</summary>
        public IClimbSurface TetherSurface => IsTethered && !tetherOnWorld && !toPartner ? tetherSurface : null;

        /// <summary>El ancla en mundo, con la pose de este frame. Solo tiene sentido si <see cref="IsTethered"/>.</summary>
        public Vector3 TetherPoint =>
            toPartner ? (tetherBody != null ? tetherBody.position + tetherBody.rotation * tetherLocal : tetherLocal)
            : !tetherOnWorld && tetherSurface.IsUsable() ? tetherSurface.Frame.TransformPoint(tetherLocal)
            : tetherLocal;

        /// <summary>
        /// Solo el dueño: aliento por segundo que recupera colgado sin subir, en lugar de
        /// <see cref="ClimbTuning.ropeHangRecoveryPerSecond"/>. Lo pone Rope para la cuerda entre compañeros; null, el
        /// del ajuste.
        /// </summary>
        public float? HangRecoveryOverride { get; set; }

        /// <summary>
        /// Solo el dueño, atado a un compañero: si la cuerda tendría que tirar de él de golpe más de estos metros (se
        /// separaron cayendo con la cuerda floja), se suelta en vez de arrastrarlo (<see cref="RopeLost"/>). Lo pone Rope.
        /// </summary>
        public float PartnerSnapLimit { get; set; } = float.PositiveInfinity;

        /// <summary>
        /// En medio de una cordada (GDD 4.2, en línea: A–B–C–D): el otro vecino, el que no es su ancla, también lo limita.
        /// Trepando no se aleja de él más que el tramo y de pie la cuerda tira; colgado o cayendo, solo cuenta el ancla.
        /// </summary>
        public bool HasLeash => leashed && leashBody != null && IsTethered;

        /// <summary>
        /// El tramo hasta el otro vecino tendría que tirar de golpe más de <see cref="PartnerSnapLimit"/>: se soltó por su
        /// cuenta (ya no lo limita). Rope se lo dice al anfitrión.
        /// </summary>
        public event Action LeashLost;

        /// <summary>
        /// Solo el dueño, ya atado a su ancla: el otro vecino de la cordada, en <paramref name="localPoint"/> del espacio
        /// de <paramref name="partner"/> (sin escala: su pecho), con un tramo de <paramref name="length"/> metros.
        /// </summary>
        public void SetLeash(Transform partner, Vector3 localPoint, float length)
        {
            leashed = partner != null;
            leashBody = partner;
            leashLocal = localPoint;
            leashLength = Mathf.Max(0.5f, length);
        }

        /// <summary>Solo el dueño: ya no tiene otro vecino que lo limite.</summary>
        public void ClearLeash()
        {
            leashed = false;
            leashBody = null;
        }

        Vector3 LeashPoint => leashBody.position + leashBody.rotation * leashLocal;

        // Metros que el pecho en <paramref name="chest"/> pasa del tramo hasta el otro vecino (negativo: dentro).
        float LeashExcess(Vector3 chest) =>
            HasLeash ? Vector3.Distance(chest, LeashPoint) - leashLength : float.NegativeInfinity;

        /// <summary>Largo de la cuerda a la que está atado.</summary>
        public float TetherLength => tetherLength;

        /// <summary>Colgado, la cuerda que queda entre el ancla y el pecho, por los apoyos; si no cuelga, 0.</summary>
        public float HangLength => State == ClimberState.Hang ? hangLength : 0f;

        /// <summary>Los apoyos de su cuerda en el coloso o en las paredes (solo en el dueño). Los lee la cuerda dibujada.</summary>
        public RopeWrap RopeWrap => wrap;

        /// <summary>Colgado: +1 si sube por la cuerda este frame, −1 si baja, 0 si no. Para la animación.</summary>
        public int RopeClimb => State == ClimberState.Hang ? ropeClimb : 0;

        /// <summary>Donde se ata la cuerda al escalador: el pecho, a la altura del agarre.</summary>
        public Vector3 RopeChest => transform.position + transform.up * (climbTuning != null ? climbTuning.gripHeight : 1f);

        /// <summary>
        /// La cuerda se tensó y lo dejó colgado este frame: el evento de tensión que Rope replica a los demás (CLAUDE.md:
        /// de la cuerda solo viajan los extremos y la tensión).
        /// </summary>
        public event Action RopeCaught;

        /// <summary>
        /// Solo el dueño: la cuerda lo sostiene si cae o cuelga. Sola, el ancla sostiene a uno; en cordada (2 o más atados)
        /// hace falta otro atado agarrado (GDD 4.2). Lo pone Rope cada frame con lo que ve de los demás.
        /// </summary>
        public bool RopeBears { get; set; } = true;

        /// <summary>
        /// Solo el dueño, atado a un compañero: la cuerda descansa en una arista por encima de los dos (o casi: a menos de
        /// <see cref="ClimbTuning.ropeCornerLength"/>), así que el peso de cada uno sostiene al otro. Sale solo de los apoyos
        /// de la cuerda.
        /// </summary>
        public bool RopeOverEdge =>
            TetheredToPartner && wrap.Rests(TetherPoint, RopeChest, climbTuning.ropeCornerLength);

        /// <summary>
        /// Solo el dueño: lo sostiene el peso del compañero al otro lado de una arista, no un compañero agarrado. La cuerda de
        /// su lado no cambia cuando el otro sube o baja por el suyo, mientras no se acabe el largo total. Lo pone Rope.
        /// </summary>
        public bool RopeCounterweight { get; set; }

        /// <summary>
        /// La cuerda no lo sostuvo (cordada sin nadie agarrado): sigue cayendo, con la herida normal de la altura, y queda
        /// desatado. Rope se lo dice al anfitrión.
        /// </summary>
        public event Action RopeLost;

        /// <summary>
        /// Solo el dueño: lo ata a un ancla en <paramref name="localPoint"/> de <paramref name="surface"/> (o en mundo si
        /// es null) con una cuerda de <paramref name="length"/> metros.
        /// </summary>
        public void SetTether(IClimbSurface surface, Vector3 localPoint, float length)
        {
            toPartner = false;
            tetherBody = null;
            tetherOnWorld = surface == null;
            tetherSurface = surface;
            StartTether(localPoint, length);
        }

        /// <summary>
        /// Solo el dueño: lo ata a un compañero (GDD 4.2, cuerda entre compañeros) con una cuerda de
        /// <paramref name="length"/> metros. El ancla es <paramref name="localPoint"/> en el espacio de
        /// <paramref name="partner"/> (sin escala: su pecho), tal como se ve el compañero en esta máquina.
        /// <paramref name="over"/>: los apoyos por los que ya pasa ese tramo, si los hay, del compañero a él (o al revés, con
        /// <paramref name="reversed"/>).
        /// </summary>
        public void SetTether(Transform partner, Vector3 localPoint, float length, RopeWrap over = null,
                              bool reversed = false)
        {
            toPartner = true;
            tetherBody = partner;
            tetherOnWorld = false;
            tetherSurface = null;
            StartTether(localPoint, length);
            if (over == null) return;
            wrap.CopyFrom(over, reversed);
            ropePath = wrap.PathLength(TetherPoint, RopeChest);
        }

        void StartTether(Vector3 localPoint, float length)
        {
            tethered = true;
            tetherLocal = localPoint;
            tetherLength = Mathf.Max(0.5f, length);
            hangLength = Mathf.Min(hangLength > 0f ? hangLength : tetherLength, tetherLength);
            wrap.Clear();
            ropeEndLast = RopeChest;
            ropeAnchorLast = TetherPoint;
            ropePath = Vector3.Distance(ropeAnchorLast, ropeEndLast);
            ropePathChange = 0f;
            ropeCatch.Reset(ropeEndLast.y);
            RopeBears = true;
            RopeCounterweight = false;
            // Colgado de otra cuerda (en cordada cambia de ancla): cae desde aquí y la nueva lo para poco más abajo, en
            // vez de saltar de golpe al largo de la nueva.
            if (State == ClimberState.Hang) LeaveRope(boost: false, Time.time, keepTether: true);
        }

        /// <summary>Solo el dueño: lo desata. Si colgaba, cae en el frame siguiente con la velocidad que lleva.</summary>
        public void ClearTether()
        {
            tethered = false;
            ClearLeash();
            wrap.Clear();
        }

        /// <summary>
        /// Solo el dueño: se suelta de la cuerda por su cuenta (la acción del ancla). Colgado, sale con la velocidad del
        /// vaivén más el impulso hacia donde apunta el stick; si no colgaba, solo queda desatado. False si no estaba atado.
        /// </summary>
        public bool ReleaseRope()
        {
            if (!tethered) return false;
            LeaveRope(boost: true, Time.time);
            return true;
        }

        void ForgetTether()
        {
            tethered = false;
            toPartner = false;
            tetherBody = null;
            ClearLeash();
            tetherSurface = null;
            hangLength = 0f;
            ropeClimb = 0;
            wrap.Clear();
        }

        // La parte del ancla (o el compañero) sigue ahí. Si la despawnean, la cuerda ya no sujeta.
        bool RopeHolds() => toPartner ? tetherBody != null : tetherOnWorld || tetherSurface.IsUsable();

        // Colgado, lo que lo lleva: la parte del último apoyo, o la del ancla si la cuerda va recta.
        IClimbSurface HangSurface => wrap.Count > 0 ? wrap.LastSurface : TetherSurface;

        // Los apoyos para el pecho de ahora, barriendo desde el de la última vez.
        void UpdateWrap()
        {
            if (!IsTethered)
            {
                wrap.Clear();
                return;
            }
            Vector3 end = RopeChest;
            Vector3 anchorPoint = TetherPoint;
            if (toPartner) // se mueven los dos extremos: la cuerda dobla también la arista por la que cae el compañero
                wrap.Update(anchorPoint, ropeAnchorLast, end, ropeEndLast, climbTuning.RopeWrap, transform, tetherBody);
            else
                wrap.Update(anchorPoint, end, ropeEndLast, climbTuning.RopeWrap, transform);
            ropeEndLast = end;
            ropeAnchorLast = anchorPoint;
            float path = wrap.PathLength(anchorPoint, end);
            ropePathChange = path - ropePath;
            ropePath = path;
        }

        // Cuerda que queda del último apoyo al pecho, con un mínimo para que siempre haya hacia dónde tirar.
        float FreeLength(float total) => Mathf.Max(0.1f, total - wrap.FixedLength(TetherPoint));

        // Después del movimiento normal de este frame (de pie, cayendo o en un salto en la pared).
        void KeepOnRope(float now)
        {
            if (!IsTethered)
            {
                wrap.Clear();
                return;
            }
            KeepOnLeash();
            if (State != ClimberState.Climb) UpdateWrap(); // trepando, ya lo hizo TickClimbOnRope

            // Apoyado, la cuerda se recoge sola; cayendo, se bloquea al bajar la holgura y lo para ahí (no al final).
            Vector3 anchorPoint = TetherPoint;
            Vector3 chest = RopeChest;
            bool falling = State == ClimberState.Fall;
            // Atado a un compañero que no sostiene (caen los dos), nadie asegura y la cuerda no se bloquea: da todo su
            // largo, y si el compañero vuelve a sostener, se bloquea la holgura más abajo.
            if (toPartner && !RopeBears) ropeCatch.Reset(chest.y);
            else ropeCatch.Track(falling, chest.y, wrap.PathLength(anchorPoint, chest), climbTuning.ropeCatchSlack);
            float total = falling ? ropeCatch.Length(tetherLength) : tetherLength;

            Vector3 pivot = wrap.Last(anchorPoint);
            float free = FreeLength(total);
            Vector3 offset = chest - pivot;
            float distance = offset.magnitude;
            if (distance <= free || distance < 1e-4f) return;
            if (toPartner && distance - free > PartnerSnapLimit)
            {
                DropRope(now); // demasiado lejos de su compañero: la cuerda se suelta, no lo teletransporta
                return;
            }
            Vector3 outward = offset / distance;
            switch (State)
            {
                case ClimberState.Fall:
                    if (RopeBears) EnterHang(outward, distance - free, total);
                    else if (!toPartner) DropRope(now); // cordada sin contrapeso: la cuerda no lo para
                    // Atado a un compañero que tampoco sostiene: caen juntos, y tensa la cuerda los junta. Si él se agarra
                    // o pisa suelo, o la cuerda queda sobre una arista, lo para en un frame siguiente.
                    else ShareRope(outward, distance - free);
                    break;

                case ClimberState.Walk:
                case ClimberState.Rest:
                    // La cuerda tira: de pie no se aleja más del ancla sin soltarse.
                    MoveOnRope(-outward * (distance - free));
                    RemoveOutward(outward);
                    break;

                case ClimberState.WallJump:
                    // La cuerda corta el salto: cae y, en el frame siguiente, se queda colgado. Con un compañero que no
                    // sostiene, la cuerda va floja y no lo corta.
                    if (toPartner && !RopeBears) break;
                    flightEnded = true;
                    flightLanded = false;
                    break;
            }
        }

        // Los dos en el aire, sin nadie que sostenga y con la cuerda tensa: se reparten el tirón. Cada uno hace en su máquina
        // la mitad, en posición y en la velocidad con que se separan (dos pesos iguales), así la cuerda no se suelta.
        void ShareRope(Vector3 outward, float excess)
        {
            if (onWalkableGround && body.isGrounded) return; // acaba de aterrizar: en el frame siguiente está de pie
            MoveOnRope(-outward * (0.5f * excess));
            float dt = Time.deltaTime;
            if (dt <= 0f || ropePathChange <= 0f) return;
            velocity -= outward * (0.5f * Mathf.Min(ropePathChange / dt, tuning.maxFallSpeed));
        }

        // Trepar atado: el paso que alargaría la cuerda (por sus apoyos) más que su largo no se da.
        void TickClimbOnRope(float dt)
        {
            if (!IsTethered)
            {
                wrap.Clear();
                TickClimb(dt);
                return;
            }
            ClimbAnchor before = anchor;
            ClimbExit exitBefore = climbExit;
            float twistBefore = moveTwist;
            Vector3 chestBefore = before.IsValid
                ? before.WorldPosition + before.WorldRotation * Vector3.up * climbTuning.gripHeight
                : RopeChest;
            float pathBefore = wrap.PathLength(TetherPoint, chestBefore);
            float leashBefore = LeashExcess(chestBefore);
            TickClimb(dt);
            UpdateWrap();
            if (!before.IsValid) return;

            // Dentro, o ya estaba lejos y se acerca: de su ancla por los apoyos y, en medio de una cordada, del otro vecino.
            float after = wrap.PathLength(TetherPoint, RopeChest);
            float leashAfter = LeashExcess(RopeChest);
            bool ropeOk = after <= tetherLength || after <= pathBefore;
            bool leashOk = leashAfter <= 0f || leashAfter <= leashBefore;
            if (ropeOk && leashOk) return;

            anchor = before;
            climbExit = exitBefore;
            moveTwist = twistBefore;
            transform.SetPositionAndRotation(before.WorldPosition, before.WorldRotation);
            velocity = Vector3.zero;
        }

        // La cuerda lo para con <paramref name="length"/> metros fuera (por los apoyos): de ahí puede subir o bajar.
        void EnterHang(Vector3 outward, float excess, float length)
        {
            hangLength = Mathf.Min(length, tetherLength);
            hangFixed = wrap.FixedLength(TetherPoint);
            ropeClimb = 0;
            MoveOnRope(-outward * excess); // al largo de la cuerda
            RemoveOutward(outward);
            airSprint = false;
            airLaunchSpeed = 0f;
            airCarry = Vector3.zero;
            SetState(ClimberState.Hang);
            RopeCaught?.Invoke();
        }

        // Deja la cuerda: con la velocidad que lleva y, si lo pidió, el impulso hacia donde apunta el stick. Con
        // keepTether sigue atado (la cuerda floja de un compañero que no sostiene): solo deja de colgar.
        void LeaveRope(bool boost, float now, bool keepTether = false)
        {
            bool hanging = State == ClimberState.Hang;
            if (!keepTether)
            {
                tethered = false;
                wrap.Clear();
            }
            ropeClimb = 0;
            if (!hanging) return;

            ClimbTuning t = climbTuning;
            Vector3 launch = velocity;
            Vector3 wish = WishDirection(input.Move);
            if (boost && wish.sqrMagnitude > 1e-4f)
                launch += wish.normalized * t.ropeReleaseBoost + Vector3.up * t.ropeReleaseLift;
            velocity = launch;
            // En el aire conserva el impulso: sin stick no frena y dirigiendo no se le recorta (como el salto atrás).
            airLaunchSpeed = new Vector3(launch.x, 0f, launch.z).magnitude;
            airSprint = false;
            airCarry = tuning.inheritBaseVelocity ? new Vector3(baseVelocity.x, 0f, baseVelocity.z) : Vector3.zero;
            jumpPressedAt = float.NegativeInfinity;
            groundedAt = float.NegativeInfinity;
            regrabAt = now; // puede agarrarse al coloso en cuanto lo alcance
            SetState(ClimberState.Fall); // sin ChangeState, que pondría a cero la velocidad vertical
        }

        void DropRope(float now)
        {
            LeaveRope(boost: false, now);
            RopeLost?.Invoke();
        }

        // Su compañero dejó de sostenerlo: cae con la velocidad que lleva y sigue atado. La cuerda se bloquea de nuevo
        // desde aquí, así que si el compañero vuelve a sostener lo para poco más abajo.
        void SlackRope(float now)
        {
            LeaveRope(boost: false, now, keepTether: true);
            ropeCatch.Reset(RopeChest.y);
        }

        // Colgado: péndulo bajo el último apoyo, con las colisiones del CharacterController.
        void TickHang(float dt, float now)
        {
            if (!IsTethered)
            {
                LeaveRope(boost: false, now); // el ancla se agotó o se soltó: cae desde aquí, con la herida normal
                return;
            }
            if (!RopeBears)
            {
                // Atado a un compañero que deja de sostener: cae con la cuerda floja, sin desatarse. En cordada, el último
                // que lo sostenía se soltó: cae y queda desatado.
                if (toPartner) SlackRope(now);
                else DropRope(now);
                return;
            }
            jumpPressedAt = float.NegativeInfinity; // colgado, el salto es para subir por la cuerda
            if (TryFindGrip(now))
            {
                ropeClimb = 0;
                ChangeState(ClimberState.Climb, false, false, false, now);
                return;
            }

            ClimbTuning t = climbTuning;
            Vector3 anchorPoint = TetherPoint;
            float fixedLength = wrap.FixedLength(anchorPoint);
            Vector3 pivot = wrap.Last(anchorPoint);
            bool corner = wrap.Count > 0;
            // Con el ancla en un techo sube hasta casi tocarlo con la cabeza, para alcanzarlo con las manos.
            bool underCeiling = !corner &&
                                ClimbProbe.TryRaycast(pivot, Vector3.up, t.ropeTopLength, t.surfaceLayers, transform,
                                                      out RaycastHit above) &&
                                above.normal.y < -0.5f;
            float top = corner ? t.ropeCornerLength : underCeiling ? t.ropeCeilingLength : t.ropeTopLength;
            float lowest = Mathf.Min(fixedLength + top, tetherLength);
            // De contrapeso, lo que el compañero sube o baja por su lado es cuerda suya: el largo de este lado no cambia,
            // hasta que entre los dos gastan toda la cuerda.
            if (RopeCounterweight) hangLength += fixedLength - hangFixed;
            hangLength = Mathf.Clamp(hangLength, lowest, tetherLength);

            // Subir (mantener el salto) o bajar (mantener correr). En el ancla, arriba del todo, ya no sube.
            bool atTop = hangLength <= lowest + 1e-3f;
            bool up = input.JumpHeld && breath.CanExert && (corner || !atTop);
            bool down = !up && (sprint.Wanted || input.SprintHeld) && hangLength < tetherLength - 1e-3f;
            bool orbit = up && corner && atTop; // en una arista: la rodea hacia el ancla
            ropeClimb = up ? 1 : down ? -1 : 0;
            if (up)
            {
                hangLength = Mathf.Max(lowest, hangLength - t.climbSpeed * dt);
                breath.Tick(BreathUse.Climb, dt);
            }
            else
            {
                if (down) hangLength = Mathf.Min(tetherLength, hangLength + t.climbSpeed * dt);
                breath.RecoverAt(HangRecoveryOverride ?? t.ropeHangRecoveryPerSecond, dt);
            }
            float free = Mathf.Max(0.1f, hangLength - fixedLength);

            // Balanceo: el stick empuja en el plano perpendicular a la cuerda, hacia donde apunta según la cámara.
            Vector3 chest = RopeChest;
            Vector3 radial = chest - pivot;
            float reach = radial.magnitude;
            Vector3 along = reach > 1e-4f ? radial / reach : Vector3.down;
            Vector3 wish = WishDirection(input.Move);
            if (wish.sqrMagnitude > 1e-4f)
                velocity += Vector3.ProjectOnPlane(wish, along) * (t.ropeSwingAcceleration * dt);
            velocity.y = Mathf.Max(velocity.y - tuning.gravity * dt, -tuning.maxFallSpeed);
            velocity *= Mathf.Exp(-t.ropeSwingDamping * dt);
            Vector3 swing = Vector3.ProjectOnPlane(velocity, along);
            if (swing.magnitude > t.ropeSwingMaxSpeed) velocity -= swing - swing.normalized * t.ropeSwingMaxSpeed;

            Vector3 carry = baseCarry; // lo que movió el apoyo la parte en que está (FollowBase)
            baseCarry = Vector3.zero;
            Vector3 step = velocity * dt;
            if (orbit)
            {
                Vector3 toward = Vector3.ProjectOnPlane(wrap.BeforeLast(anchorPoint) - pivot, along);
                if (toward.sqrMagnitude > 1e-6f) step += toward.normalized * (t.climbSpeed * dt);
            }

            Vector3 target = chest + carry + step;
            Vector3 rope = target - pivot;
            float length = rope.magnitude;
            // Al largo de la cuerda. Bajando con la cuerda tensa, la cuerda lo baja al ritmo al que la suelta, sin
            // tirones de caer y frenar.
            bool lowering = down && reach >= free - t.climbSpeed * dt - TautSlack;
            if (length > 1e-4f && (length > free || lowering)) target = pivot + rope * (free / length);

            // La velocidad es la del paso que quiere dar, no la del que dio: un paso más corto que el mínimo del
            // CharacterController (con muchos FPS, o apoyado en el coloso) no lo mueve, y medirla por lo que se movió
            // la dejaba en cero y el balanceo no arrancaba nunca. Lo que choca la frena solo hacia la superficie
            // (StopAgainst, desde OnControllerColliderHit), así que junto a una pared se sigue balanceando a lo largo.
            velocity = (target - chest - carry) / dt;
            MoveOnRope(target - chest);

            // Tensa, solo se mueve alrededor del apoyo: subir o bajar no deja inercia hacia él ni hacia fuera. Floja (al
            // bajar, al soltarse un apoyo, tras un rebote), cae libre hasta que se tensa: si se le quitara la caída se
            // quedaría flotando hasta subir.
            Vector3 now3 = RopeChest - pivot;
            float actual = now3.magnitude;
            if (actual >= free - TautSlack && actual > 1e-4f)
                velocity = Vector3.ProjectOnPlane(velocity, now3 / actual);
            // Algo lo frena (una pared, una arista): la cuerda no se acorta más de lo que el cuerpo avanzó.
            if (actual > free + TautSlack) hangLength = Mathf.Min(tetherLength, fixedLength + actual);

            if (wish.sqrMagnitude > 1e-4f) Face(wish, dt);
            else
            {
                Vector3 toward = Vector3.ProjectOnPlane(pivot - transform.position, Vector3.up);
                if (toward.sqrMagnitude > 1e-4f)
                    transform.rotation = Quaternion.Slerp(transform.rotation, Upright(toward), 1f - Mathf.Exp(-8f * dt));
            }

            UpdateWrap();
            hangFixed = wrap.FixedLength(TetherPoint);

            // Con los pies en suelo que se puede pisar está de pie, y la cuerda da todo su largo otra vez. Apoyado en algo
            // empinado (el costado del coloso) sigue colgado y balanceándose: se desliza hasta que la cuerda se tensa.
            if (body.isGrounded && velocity.y <= 0f && onWalkableGround)
            {
                ropeClimb = 0;
                ChangeState(ClimberState.Walk, false, false, false, now);
            }
        }

        // En medio de una cordada, de pie: el tramo hasta el otro vecino tira como la cuerda del ancla. Si tendría que
        // tirar de golpe más de PartnerSnapLimit, se suelta en vez de arrastrarlo.
        void KeepOnLeash()
        {
            if (!HasLeash || State is not (ClimberState.Walk or ClimberState.Rest)) return;
            Vector3 offset = RopeChest - LeashPoint;
            float distance = offset.magnitude;
            float excess = distance - leashLength;
            if (excess <= 0f || distance < 1e-4f) return;
            if (excess > PartnerSnapLimit)
            {
                ClearLeash();
                LeashLost?.Invoke();
                return;
            }
            Vector3 outward = offset / distance;
            MoveOnRope(-outward * excess);
            RemoveOutward(outward);
        }

        CollisionFlags MoveOnRope(Vector3 delta)
        {
            // Lo rellena OnControllerColliderHit durante Move, como en MoveBody.
            onWalkableGround = false;
            steepGround = false;
            groundSurface = null;
            return body.enabled ? body.Move(delta) : CollisionFlags.None;
        }

        // Colgado, al chocar: fuera la parte de la velocidad que entra en la superficie; la que va a lo largo se queda.
        void StopAgainst(Vector3 normal)
        {
            float into = Vector3.Dot(velocity, normal);
            if (into < 0f) velocity -= normal * into;
        }

        void RemoveOutward(Vector3 outward)
        {
            float away = Vector3.Dot(velocity, outward);
            if (away > 0f) velocity -= outward * away;
        }
    }

    /// <summary>
    /// El ancla recoge la cuerda sola, como un asegurador (GDD 4.2, propuesto; ADR-023). Apoyado (trepando, de pie, en un
    /// salto dirigido en la pared) la cuerda que sobra no cuenta. Cayendo, se bloquea en cuanto el pecho baja la holgura
    /// por debajo de donde dejó el último apoyo, y desde entonces lo para con lo que hubiera en ese momento entre el ancla
    /// y él (por los apoyos). Un salto que vuelve a su altura no la bloquea: la cuerda da todo su largo. Con una holgura
    /// igual al largo de la cuerda, cae hasta el final, como antes. Sin red ni escena, para las pruebas.
    /// </summary>
    public struct RopeCatch
    {
        float length;

        /// <summary>Ya se bloqueó en esta caída.</summary>
        public bool Locked { get; private set; }

        /// <summary>Altura del pecho al dejar el último apoyo, en mundo.</summary>
        public float TakeoffY { get; private set; }

        /// <summary>Empieza de nuevo, apoyado con el pecho a <paramref name="chestY"/>.</summary>
        public void Reset(float chestY)
        {
            Locked = false;
            TakeoffY = chestY;
        }

        /// <summary>
        /// Un frame. <paramref name="falling"/>: cae (en el aire, sin un salto dirigido); <paramref name="chestY"/>: altura
        /// del pecho; <paramref name="path"/>: lo que mide la cuerda del ancla al pecho por los apoyos;
        /// <paramref name="slack"/>: la holgura, en metros.
        /// </summary>
        public void Track(bool falling, float chestY, float path, float slack)
        {
            if (!falling)
            {
                Reset(chestY);
                return;
            }
            if (Locked || chestY > TakeoffY - slack) return;
            Locked = true;
            length = path;
        }

        /// <summary>Largo, por los apoyos, al que la cuerda lo para si cae: el bloqueado, o todo el de la cuerda.</summary>
        public readonly float Length(float tetherLength) => Locked ? Mathf.Min(length, tetherLength) : tetherLength;
    }
}
