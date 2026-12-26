using System.Collections.Generic;
using ANDES.Core;
using ANDES.Player;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Rope
{
    /// <summary>
    /// Cordada entre compañeros en red (GDD 4.2, pedida por Joel el 21 dic 2026; ADR-002). Va en línea, A–B–C–D, con un
    /// tramo de <see cref="PitonTuning.partnerRopeLength"/> entre cada dos vecinos: los 4 jugadores caben en una. Con la
    /// acción del ancla, agarrado o de pie y sin cuerda, se ata a un compañero con un extremo libre a menos de
    /// <see cref="PitonTuning.partnerTieRadius"/>; así se alarga la cordada por sus extremos. La misma acción, atado,
    /// desata todos sus tramos: si iba en medio, la cordada queda partida en dos.
    /// <list type="bullet">
    /// <item>Quién sostiene a quién (<see cref="BearsFor"/>): un vecino sostiene si está agarrado o de pie, o si cuelga y
    /// a él lo sostiene su otro vecino. Si D cae y C cuelga de B agarrado, D cuelga de C.</item>
    /// <item>La cornisa también sostiene (<see cref="Counterweights"/>, pedido por Joel el 21 dic 2026): si dos vecinos caen
    /// a lados distintos de una arista, la cuerda queda apoyada en ella y cada uno es el contrapeso del otro. Sale solo de
    /// los apoyos de la cuerda. No cuesta aliento, pero gasta la resistencia del tramo.</item>
    /// <item>Cada dueño cumple la cordada en su motor: cuelga de un vecino que lo sostiene (su ancla, el más alto; solo
    /// cambia si deja de sostenerlo) y el otro vecino solo lo limita (<see cref="ClimberMotor.SetLeash"/>). Paga su
    /// aliento: quien ata, el atado; quien sostiene, el tirón y la tensión de cada vecino colgado; quien cuelga recupera.
    /// </item>
    /// <item>El anfitrión es dueño de los tramos: valida el atado, lleva la resistencia de cada tramo (solo se gasta con
    /// alguien colgado de él) y lo rompe al agotarse.</item>
    /// <item>Si nadie sostiene, la cuerda va floja y no se desata: si uno se agarra o pisa suelo, para a los demás. Si se
    /// tensa en el aire, junta a los dos.</item>
    /// <item>De la cuerda solo viajan los tramos, la resistencia y el evento de tensión; cada máquina la dibuja.</item>
    /// </list>
    /// Quien va atado a un ancla no se ata a compañeros, ni al revés.
    /// </summary>
    public partial class Pitons
    {
        // Margen para decir que un tramo que desaparece se rompió (y no que lo desataron).
        const float BrokenMargin = 0.25f;

        // Metros que otro vecino que sostiene debe estar por encima del ancla actual para cambiar a él sin colgar.
        const float HigherAnchorMargin = 1.5f;

        // Al elegir de quién colgar, un contrapeso vale como si estuviera estos metros más abajo: antes, quien sostiene de
        // verdad.
        const float CounterweightRank = 1000f;

        // Vecinos como mucho que se recorren al buscar quién sostiene: una cordada de 4.
        const int MaxRopeDepth = 4;

        NetworkList<PartnerTie> partners;
        // Un tramo dibujado por cada tramo atado, con la clave de sus dos extremos.
        readonly Dictionary<(ulong, ulong), RopeLine> partnerRopes = new();
        readonly List<(ulong, ulong)> stalePartnerRopes = new();
        readonly List<PartnerTie> worn = new();
        readonly List<ulong> neighbors = new();
        readonly List<ulong> scratch = new();

        // Dueño local.
        ulong appliedPartner = PitonHost.Nobody;          // vecino que su motor tiene de ancla
        ulong appliedLeash = PitonHost.Nobody;            // vecino que su motor tiene de límite
        readonly Dictionary<ulong, float> known = new();  // vecinos que ya vio, con la resistencia de su tramo
        readonly HashSet<ulong> quiet = new();            // vecinos cuyo tramo se quitó por su cuenta: ya avisado

        /// <summary>Cuántos tramos de cordada hay atados.</summary>
        public int PartnerCount => partners?.Count ?? 0;

        /// <summary>El tramo de cordada <paramref name="index"/>.</summary>
        public PartnerTie PartnerAt(int index) => partners[index];

        /// <summary>Cuántos tramos lleva ese cliente: 0, 1 en un extremo o 2 en medio.</summary>
        public int PartnerCountOf(ulong clientId) => partners != null ? PitonHost.CountOf(AsList, clientId) : 0;

        /// <summary>Cuántos van en la cordada de ese cliente, él incluido (1 si no lleva tramos).</summary>
        public int RopeSize(ulong clientId)
        {
            if (partners == null) return 1;
            PitonHost.RopeOf(AsList, clientId, scratch);
            return scratch.Count;
        }

        /// <summary>
        /// El tramo de ese cliente al que le queda menos resistencia, si lleva alguno. Es el que se romperá antes.
        /// </summary>
        public bool TryGetWeakestPartnerTie(ulong clientId, out PartnerTie weakest)
        {
            weakest = default;
            bool found = false;
            double best = double.PositiveInfinity;
            for (int k = 0; k < PartnerCount; k++)
            {
                PartnerTie tie = partners[k];
                if (!tie.Has(clientId)) continue;
                double left = tie.Remaining(Now);
                if (left >= best) continue;
                best = left;
                weakest = tie;
                found = true;
            }
            return found;
        }

        /// <summary>Lleva alguna cuerda, de un ancla o de cordada, según las listas que se ven aquí.</summary>
        public bool IsRoped(ulong clientId) => TieOf(clientId) >= 0 || PartnerCountOf(clientId) > 0;

        /// <summary>
        /// <paramref name="holder"/> sostiene a su vecino <paramref name="from"/> (con lo que se ve en esta máquina): agarrado
        /// o de pie sobre suelo pisable (decidido por Joel el 21 dic 2026), o colgando de otro vecino que a su vez lo
        /// sostiene. Fuera de juego, nunca.
        /// </summary>
        public bool BearsFor(ulong holder, ulong from) => BearsFor(holder, from, 0);

        bool BearsFor(ulong holder, ulong from, int depth)
        {
            IClimberView climber = ClimberRegistry.Find(holder);
            if (climber == null || climber.IsIncapacitated) return false;
            if (climber.TryGetGrip(out _, out _)) return true;
            ClimberState? state = StateOf(holder);
            if (state is ClimberState.Walk or ClimberState.Rest or ClimberState.Mantle) return true; // coronando no lo suelta
            if (state != ClimberState.Hang || depth >= MaxRopeDepth || partners == null) return false;
            for (int k = 0; k < partners.Count; k++)
            {
                PartnerTie tie = partners[k];
                if (!tie.Has(holder)) continue;
                ulong next = tie.Other(holder);
                if (next != from && (BearsFor(next, holder, depth + 1) || Counterweights(next, holder))) return true;
            }
            return false;
        }

        /// <summary>
        /// <paramref name="other"/> sostiene a su vecino <paramref name="climber"/> solo con su peso: los dos están en el
        /// aire, a lados distintos de una arista donde descansa la cuerda. En la máquina de uno de los dos lo dicen los
        /// apoyos de su motor; en las demás, los de la cuerda dibujada. No mira qué hacen los otros: solo la geometría.
        /// </summary>
        public bool Counterweights(ulong other, ulong climber)
        {
            IClimberView view = ClimberRegistry.Find(other);
            if (view == null || view.IsIncapacitated) return false;
            if (StateOf(other) is not (ClimberState.Hang or ClimberState.Fall or ClimberState.WallJump)) return false;
            if (localView != null && localMotor != null && localMotor.TetheredToPartner)
            {
                ulong me = localView.OwnerClientId;
                if ((other == me && climber == appliedPartner) || (climber == me && other == appliedPartner))
                    return localMotor.RopeOverEdge;
            }
            int k = TieIndex(other, climber);
            if (k < 0 || !partnerRopes.TryGetValue((partners[k].A, partners[k].B), out RopeLine rope)) return false;
            float tolerance = view is Component c && c.TryGetComponent(out ClimberMotor motor) && motor.ClimbTuning != null
                ? motor.ClimbTuning.ropeCornerLength
                : 0f;
            return rope.OverEdge(tolerance);
        }

        /// <summary>
        /// Ese vecino lo sostiene si cae o cuelga, agarrado o de pie (<see cref="BearsFor(ulong, ulong)"/>) o de contrapeso
        /// (<see cref="Counterweights"/>).
        /// </summary>
        public bool Sustains(ulong other, ulong climber) => BearsFor(other, climber) || Counterweights(other, climber);

        /// <summary>
        /// Ese cliente cuelga solo del peso de un vecino al otro lado de una arista: nadie agarrado ni de pie lo sostiene.
        /// </summary>
        public bool HangsByCounterweight(ulong clientId)
        {
            if (StateOf(clientId) != ClimberState.Hang) return false;
            bool weight = false;
            for (int k = 0; k < PartnerCount; k++)
            {
                PartnerTie tie = partners[k];
                if (!tie.Has(clientId)) continue;
                if (BearsFor(tie.Other(clientId), clientId)) return false;
                weight |= Counterweights(tie.Other(clientId), clientId);
            }
            return weight;
        }

        /// <summary>Algún vecino de cordada sostiene a ese cliente si cae (con lo que se ve en esta máquina).</summary>
        public bool AnyoneBears(ulong clientId)
        {
            for (int k = 0; k < PartnerCount; k++)
            {
                PartnerTie tie = partners[k];
                if (tie.Has(clientId) && Sustains(tie.Other(clientId), clientId)) return true;
            }
            return false;
        }

        /// <summary>
        /// Ese cliente sostiene a un vecino de cordada: alguno cuelga y él lo puede sostener (se marca en pantalla y sobre
        /// él, GDD 8).
        /// </summary>
        public bool IsHoldingPartner(ulong clientId)
        {
            for (int k = 0; k < PartnerCount; k++)
            {
                PartnerTie tie = partners[k];
                if (!tie.Has(clientId)) continue;
                ulong other = tie.Other(clientId);
                if (StateOf(other) == ClimberState.Hang && BearsFor(clientId, other)) return true;
            }
            return false;
        }

        /// <summary>
        /// El compañero con un extremo libre (sin ancla, con menos de dos tramos, en otra cordada y no fuera de juego) más
        /// cercano a <paramref name="chest"/>, a menos del radio para atarse, sin contar a <paramref name="self"/>; o
        /// <see cref="PitonHost.Nobody"/>.
        /// </summary>
        public ulong PartnerInReach(Vector3 chest, ulong self, out float distance)
        {
            ulong near = PitonHost.Nobody;
            distance = tuning.partnerTieRadius;
            scratch.Clear();
            if (partners != null) PitonHost.RopeOf(AsList, self, scratch); // su propia cordada: atarse cerraría un círculo
            IReadOnlyList<IClimberView> all = ClimberRegistry.All;
            for (int i = 0; i < all.Count; i++)
            {
                IClimberView other = all[i];
                ulong id = other.OwnerClientId;
                if (id == self || other.IsIncapacitated || TieOf(id) >= 0) continue;
                if (PartnerCountOf(id) >= PitonHost.MaxPartnerTies || scratch.Contains(id)) continue;
                float d = Vector3.Distance(other.BodyCenter, chest);
                if (d > distance) continue;
                distance = d;
                near = id;
            }
            return near;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Dueño local.

        // Lo que se quita: los tramos que ya no están (desatados por uno de los dos, rotos o tras reaparecer). Sin tramos,
        // el motor queda desatado.
        void DropPartnerRopes(ulong me)
        {
            if (known.Count == 0) return;
            neighbors.Clear();
            if (partners != null) PitonHost.Neighbors(AsList, me, neighbors);
            scratch.Clear();
            foreach (ulong n in known.Keys)
                if (!neighbors.Contains(n))
                    scratch.Add(n);
            foreach (ulong gone in scratch)
            {
                // Si lo desató él (o se le soltó), ya se avisó.
                if (!quiet.Remove(gone))
                    Notify(known[gone] <= BrokenMargin ? "¡Se rompió un tramo de la cuerda!" : "Un compañero se desató");
                known.Remove(gone);
                if (gone == appliedLeash)
                {
                    localMotor.ClearLeash();
                    appliedLeash = PitonHost.Nobody;
                }
                if (gone == appliedPartner)
                {
                    localMotor.ClearTether(); // si colgaba de él, cae (o lo para el otro tramo en el frame siguiente)
                    appliedPartner = PitonHost.Nobody;
                    appliedLeash = PitonHost.Nobody;
                }
            }
            if (known.Count == 0) ForgetLocalPartner();
        }

        // Lo que se pone y lo de cada frame: de qué vecino cuelga, cuál lo limita, si lo sostienen y el aliento.
        void UpdatePartnerRopes(ulong me, float dt)
        {
            neighbors.Clear();
            if (partners != null) PitonHost.Neighbors(AsList, me, neighbors);
            if (neighbors.Count == 0) return;

            // Tramos nuevos: quien los ató paga el aliento de atarse (GDD 4.6).
            foreach (ulong n in neighbors)
            {
                if (known.ContainsKey(n)) continue;
                int k = TieIndex(me, n);
                if (k >= 0 && partners[k].A == me) localMotor.Breath.TrySpend(tuning.partnerTieCost);
                known[n] = tuning.partnerResistanceSeconds;
            }
            foreach (ulong n in neighbors)
            {
                int k = TieIndex(me, n);
                if (k >= 0) known[n] = (float)partners[k].Remaining(Now);
            }

            ulong anchor = ChooseAnchor(me);
            if (anchor == PitonHost.Nobody) return; // los vecinos aún no están aquí: se espera
            if (anchor != appliedPartner)
            {
                var body = (Component)ClimberRegistry.Find(anchor);
                // Si ese tramo ya pasaba por una arista (era el del otro vecino), sigue pasando por ella.
                RopeWrap over = null;
                bool reversed = false;
                int k = TieIndex(me, anchor);
                if (k >= 0 && partnerRopes.TryGetValue((partners[k].A, partners[k].B), out RopeLine rope))
                    over = rope.WrapToward(localMotor.transform, out reversed);
                localMotor.SetTether(body.transform, Vector3.up * GripHeight(), tuning.partnerRopeLength, over, reversed);
                localMotor.HangRecoveryOverride = tuning.partnerHangRecoveryPerSecond;
                localMotor.PartnerSnapLimit = tuning.partnerSnapLimit;
                appliedPartner = anchor;
                appliedLeash = PitonHost.Nobody; // SetTether no lo toca, pero el otro vecino puede haber cambiado
                localMotor.ClearLeash();
            }

            // En medio de la cordada, el otro vecino lo limita.
            ulong leash = PitonHost.Nobody;
            foreach (ulong n in neighbors)
                if (n != appliedPartner && ClimberRegistry.Find(n) is Component)
                    leash = n;
            if (leash != appliedLeash)
            {
                if (leash == PitonHost.Nobody) localMotor.ClearLeash();
                else
                    localMotor.SetLeash(((Component)ClimberRegistry.Find(leash)).transform, Vector3.up * GripHeight(),
                                        tuning.partnerRopeLength);
                appliedLeash = leash;
            }

            bool bears = BearsFor(appliedPartner, me);
            localMotor.RopeCounterweight = !bears && Counterweights(appliedPartner, me);
            localMotor.RopeBears = bears || localMotor.RopeCounterweight;

            // Sostiene a cada vecino que cuelga y al que puede sostener: la tensión le gasta aliento (el tirón va con el
            // evento de tensión). Si uno cuelga entre dos que lo sostienen, pagan los dos.
            foreach (ulong n in neighbors)
                if (StateOf(n) == ClimberState.Hang && BearsFor(me, n))
                    localMotor.Breath.Drain(tuning.partnerTensionPerSecond * dt);
        }

        // De qué vecino cuelga: el que ya tiene mientras lo siga sosteniendo (colgado o cayendo no cambia de golpe); si no,
        // el más alto de los que lo sostienen, que es el que para antes una caída; si nadie lo sostiene, el que ya tenía.
        // Apoyado, cambia a otro que lo sostenga si está bastante más alto.
        ulong ChooseAnchor(ulong me)
        {
            ulong current = neighbors.Contains(appliedPartner) && ClimberRegistry.Find(appliedPartner) is Component
                ? appliedPartner
                : PitonHost.Nobody;
            bool currentBears = current != PitonHost.Nobody && Sustains(current, me);
            bool loose = localMotor.State is ClimberState.Hang or ClimberState.Fall;

            ulong best = PitonHost.Nobody;
            float bestY = float.NegativeInfinity;
            ulong any = PitonHost.Nobody;
            foreach (ulong n in neighbors)
            {
                IClimberView view = ClimberRegistry.Find(n);
                if (view == null) continue;
                if (any == PitonHost.Nobody) any = n;
                if (!Sustains(n, me)) continue;
                float y = AnchorRank(n, me);
                if (y <= bestY) continue;
                bestY = y;
                best = n;
            }

            if (currentBears)
            {
                if (loose || best == current || best == PitonHost.Nobody) return current;
                return bestY > AnchorRank(current, me) + HigherAnchorMargin ? best : current;
            }
            if (best != PitonHost.Nobody) return best;
            return current != PitonHost.Nobody ? current : any;
        }

        // Altura de un vecino que sostiene, para elegir ancla; un contrapeso va siempre detrás de quien sostiene de verdad.
        float AnchorRank(ulong n, ulong me) =>
            ClimberRegistry.Find(n).BodyCenter.y - (BearsFor(n, me) ? 0f : CounterweightRank);

        // La acción del ancla sin cuerda junto a un compañero con un extremo libre: atarse a él si está más cerca que el
        // ancla al alcance (si hay). True si la acción ya quedó resuelta (pidió el atado o avisó).
        bool TryTiePartner(ulong me, Vector3 chest, int nearPiton)
        {
            bool steady = localMotor.State is ClimberState.Climb or ClimberState.Walk or ClimberState.Rest;
            if (!steady) return false;
            ulong partner = PartnerInReach(chest, me, out float distance);
            if (partner == PitonHost.Nobody) return false;
            if (nearPiton >= 0 && Vector3.Distance(WorldPosition(list[nearPiton]), chest) < distance) return false;
            if (!localMotor.Breath.CanPay(tuning.partnerTieCost))
            {
                Notify($"Sin aliento para atarte ({tuning.partnerTieCost:0})");
                return true;
            }
            TiePartnerRpc(partner);
            return true;
        }

        // Desata todos sus tramos por su cuenta (la acción del ancla): no se avisa de cada uno.
        void ReleasePartnerRopes()
        {
            foreach (ulong n in known.Keys) quiet.Add(n);
        }

        float GripHeight() => localMotor.ClimbTuning != null ? localMotor.ClimbTuning.gripHeight : 1f;

        void ForgetLocalPartner()
        {
            if (localMotor != null)
            {
                localMotor.HangRecoveryOverride = null;
                localMotor.PartnerSnapLimit = float.PositiveInfinity;
                localMotor.ClearLeash();
            }
            appliedPartner = PitonHost.Nobody;
            appliedLeash = PitonHost.Nobody;
            known.Clear();
            quiet.Clear();
        }

        // El tramo hasta su ancla o hasta el otro vecino se soltó por su cuenta (se separaron demasiado cayendo): solo ese
        // tramo se desata.
        void OnPartnerSegmentLost(ulong other)
        {
            if (other == PitonHost.Nobody) return;
            quiet.Add(other);
            Notify("Os separasteis demasiado: se soltó un tramo de la cuerda");
            UntieSegmentRpc(other);
        }

        void OnLeashLost() => OnPartnerSegmentLost(appliedLeash);

        // El evento de tensión de un escalador: tirón en sus tramos y, si es mi vecino y lo sostengo, el aliento del tirón.
        void OnPartnerTension(ulong climber)
        {
            for (int k = 0; k < PartnerCount; k++)
            {
                PartnerTie tie = partners[k];
                if (tie.Has(climber) && partnerRopes.TryGetValue((tie.A, tie.B), out RopeLine rope)) rope.Snap();
            }
            if (localView == null || localMotor == null) return;
            ulong me = localView.OwnerClientId;
            if (TieIndex(me, climber) >= 0 && BearsFor(me, climber)) localMotor.Breath.Drain(tuning.partnerCatchCost);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Anfitrión.

        [Rpc(SendTo.Server)]
        void TiePartnerRpc(ulong other, RpcParams rpcParams = default)
        {
            if (host == null) return;
            ulong who = rpcParams.Receive.SenderClientId;
            IClimberView climber = ClimberRegistry.Find(who);
            IClimberView partner = ClimberRegistry.Find(other);
            PitonResult result;
            if (climber == null || partner == null) result = PitonResult.TooFar;
            else if (partner.IsIncapacitated) result = PitonResult.PartnerDown;
            else if (!climber.TryGetGrip(out _, out _) && StateOf(who) is not (ClimberState.Walk or ClimberState.Rest))
                result = PitonResult.NotSteady;
            else
                result = host.TryTiePartner(who, other, Vector3.Distance(climber.BodyCenter, partner.BodyCenter),
                                            tuning.partnerTieRadius + tuning.hostSlack,
                                            tuning.partnerResistanceSeconds, Now);
            Answer(who, result, $"el cliente {who} se ata al cliente {other} ({RopeSizeOnHost(who)} en la cordada)");
        }

        [Rpc(SendTo.Server)]
        void UntieSegmentRpc(ulong other, RpcParams rpcParams = default)
        {
            ulong who = rpcParams.Receive.SenderClientId;
            if (host == null || !host.UntieSegment(who, other)) return;
            Publish();
            if (logEvents) Debug.Log($"[{nameof(Pitons)}] t={Now:0.00} · se suelta el tramo entre {who} y {other}.", this);
        }

        int RopeSizeOnHost(ulong clientId)
        {
            PitonHost.RopeOf(host.Partners, clientId, scratch);
            return scratch.Count;
        }

        // Cada frame: un tramo tiene carga si uno de sus extremos cuelga y el otro lo sostiene, también de contrapeso en una
        // arista (tal como lo ve el anfitrión); sin resistencia, se rompe.
        void TickPartnersHost(double now)
        {
            bool changed = false;
            for (int k = 0; k < host.Partners.Count; k++)
            {
                PartnerTie tie = host.Partners[k];
                bool loaded = (StateOf(tie.A) == ClimberState.Hang && Sustains(tie.B, tie.A)) ||
                              (StateOf(tie.B) == ClimberState.Hang && Sustains(tie.A, tie.B));
                changed |= host.SetLoaded(k, loaded, now);
            }
            worn.Clear();
            if (host.BreakWorn(now, worn))
            {
                changed = true;
                if (logEvents)
                    foreach (PartnerTie t in worn)
                        Debug.Log($"[{nameof(Pitons)}] t={now:0.00} · se rompe el tramo entre {t.A} y {t.B}.", this);
            }
            if (changed) Publish();
        }

        // -------------------------------------------------------------------------------------------------------------
        // Todas las máquinas: cada tramo de cordada.

        void UpdatePartnerVisuals(double now, Camera view, float dt)
        {
            stalePartnerRopes.Clear();
            stalePartnerRopes.AddRange(partnerRopes.Keys);
            for (int k = 0; k < PartnerCount; k++)
            {
                PartnerTie tie = partners[k];
                IClimberView viewA = ClimberRegistry.Find(tie.A);
                IClimberView viewB = ClimberRegistry.Find(tie.B);
                if (viewA is not Component || viewB is not Component) continue;
                (ulong, ulong) key = (tie.A, tie.B);
                stalePartnerRopes.Remove(key);
                if (!partnerRopes.TryGetValue(key, out RopeLine rope))
                {
                    rope = ropePool.Get();
                    partnerRopes.Add(key, rope);
                }

                // En la máquina de uno de los dos, el tramo hasta su ancla sale de ella y llega a él por los apoyos que
                // cumple su motor; los demás tramos van de A a B y calculan sus apoyos con lo que se ve.
                bool mine = localMotor != null && localMotor.TetheredToPartner && localView != null &&
                            tie.Joins(localView.OwnerClientId, appliedPartner);
                IClimberView endView = mine ? localView : viewB;
                IClimberView startView = endView == viewA ? viewB : viewA;
                var end = (Component)endView;
                var start = (Component)startView;
                ulong endId = endView.OwnerClientId;
                ulong startId = startView.OwnerClientId;
                Vector3 endPoint = HoldOf(end, mine ? localMotor.RopeChest : endView.BodyCenter);
                Vector3 startPoint = HoldOf(start, startView.BodyCenter);
                RopeWrap wrap = mine ? localMotor.RopeWrap : null;

                bool endHangs = StateOf(endId) == ClimberState.Hang && BearsFor(startId, endId);
                bool startHangs = StateOf(startId) == ClimberState.Hang && BearsFor(endId, startId);
                bool overEdge = Counterweights(startId, endId) || Counterweights(endId, startId);
                float slack = endHangs || startHangs || overEdge ? 0f : SlackOf(end, null);
                rope.Show(startPoint, endPoint, wrap, WrapSettingsOf(end), end.transform, slack,
                          (float)tie.Remaining(now), endHangs || startHangs, dt, view, tuning.partnerRopeLength,
                          labelAtAnchor: endHangs, partner: start.transform);
            }
            foreach ((ulong, ulong) key in stalePartnerRopes)
            {
                ropePool.Release(partnerRopes[key]); // al pool, no a la basura (ADR-027)
                partnerRopes.Remove(key);
            }
        }

        void ReleasePartnerVisuals()
        {
            foreach (RopeLine r in partnerRopes.Values) ropePool?.Release(r);
            partnerRopes.Clear();
        }

        // Los tramos replicados como lista de solo lectura, para la forma de la cordada (PitonHost).
        IReadOnlyList<PartnerTie> AsList => partnerView ??= new PartnerListView(this);
        PartnerListView partnerView;

        sealed class PartnerListView : IReadOnlyList<PartnerTie>
        {
            readonly Pitons owner;
            public PartnerListView(Pitons owner) => this.owner = owner;
            public int Count => owner.PartnerCount;
            public PartnerTie this[int index] => owner.partners[index];

            public IEnumerator<PartnerTie> GetEnumerator()
            {
                for (int k = 0; k < Count; k++) yield return owner.partners[k];
            }

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }

        int PartnerTieOf(ulong clientId)
        {
            if (partners == null) return -1;
            for (int k = 0; k < partners.Count; k++)
                if (partners[k].Has(clientId))
                    return k;
            return -1;
        }

        int TieIndex(ulong a, ulong b)
        {
            for (int k = 0; k < PartnerCount; k++)
                if (partners[k].Joins(a, b))
                    return k;
            return -1;
        }
    }
}
