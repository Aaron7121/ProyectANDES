using System;
using UnityEngine;

namespace ANDES.Player
{
    /// <summary>Números de <see cref="ClimberCapeCloth"/>. Cada lista va del cuello al borde.</summary>
    [Serializable]
    public struct CapeClothSettings
    {
        [Tooltip("Fuerza con que la tela vuelve a la forma modelada (1/s²), del cuello al borde. Alta = el poncho conserva " +
                 "su volumen; baja = cuelga y ondea más.")]
        public float[] shape;

        [Tooltip("Cuánto más firme es la forma según lo lejos que está la tela del costado: en el costado, a 30, a 60 y a " +
                 "90 grados (el pecho y la espalda). Sujeta el pecho para que un brazo levantado solo suba su lado.")]
        public float[] hold;

        [Tooltip("Cuánto se mecen el pecho, la espalda y los costados con la inercia y el aire: metros por cada m/s² en el " +
                 "borde. Más = más tela suelta.")]
        [Min(0f)] public float sway;

        [Tooltip("Vaivenes por segundo. Menos = tela más pesada.")]
        [Min(0.2f)] public float swayFrequency;

        [Tooltip("Cuánto se amortigua el vaivén (0 a 1). Bajo = sigue meciéndose al parar; 1 = se asienta sin rebote.")]
        [Range(0.05f, 1.5f)] public float swayDamping;

        [Tooltip("Metros que el borde puede mecerse como mucho.")]
        [Min(0f)] public float maxSway;

        [Tooltip("Cuánto se abre el poncho al caer y se cierra al subir, por cada metro de vaivén hacia arriba.")]
        [Min(0f)] public float flare;

        [Tooltip("Gravedad de la tela (m/s²). Con el cuerpo derecho la forma modelada ya cuelga, así que solo se nota al " +
                 "inclinarse.")]
        [Min(0f)] public float gravity;

        [Tooltip("Peso de la tela que un brazo ha levantado (m/s²): cuánto tira hacia abajo lo que cuelga de él.")]
        [Min(0f)] public float drape;

        [Tooltip("Cuánto frena la tela (1/s). Más = más pesada y tranquila; menos = rebota.")]
        [Min(0f)] public float damping;

        [Tooltip("Arrastre del aire (1/s): cuánto la empujan el viento y la velocidad del escalador.")]
        [Min(0f)] public float air;

        [Tooltip("Aceleración máxima que sienten la inercia y el aire (m/s²). Evita latigazos.")]
        [Min(0f)] public float maxAcceleration;

        [Tooltip("Velocidad máxima de la tela respecto al pecho (m/s).")]
        [Min(0.1f)] public float maxSpeed;

        [Tooltip("Cuánto puede estirarse la tela (0,05 = 5 %).")]
        [Range(0f, 0.5f)] public float stretch;

        [Tooltip("Cuánto puede estirarse a lo ancho, entre el costado que sube con el brazo y el pecho.")]
        [Range(0f, 1f)] public float widthStretch;

        [Tooltip("Cuánto se resiste a juntarse y hacer pliegues (0 a 1).")]
        [Range(0f, 1f)] public float folds;

        [Tooltip("Cuánto se resiste a doblarse en pico (0 a 1). Más = curvas más suaves.")]
        [Range(0f, 1f)] public float smooth;

        [Tooltip("Metros entre el centro del brazo y la tela que descansa en él, del hombro a la muñeca.")]
        public float[] armRadius;

        [Tooltip("Cuánto de la mano va también por dentro (0 = la tela tapa hasta la muñeca, 1 = toda la mano).")]
        [Range(0f, 1f)] public float coverHand;

        [Tooltip("Metros que un brazo levantado puede subir los hombros del poncho.")]
        [Min(0f)] public float shoulderGive;

        [Tooltip("Segundos que tarda lo que se ve en alcanzar a la tela. Más = más suave, pero un brazo rápido puede asomar " +
                 "un instante.")]
        [Min(0f)] public float settleSeconds;

        [Tooltip("Segundos que la tela se adelanta a los brazos, para que uno rápido no asome. Parecido a «Settle Seconds».")]
        [Min(0f)] public float armLead;

        [Tooltip("Lo más rápido que un brazo aparta la tela (m/s). Menos = no da saltos, pero puede asomar.")]
        [Min(0.5f)] public float maxPushSpeed;

        [Tooltip("Pasos de simulación por segundo, siempre los mismos aunque cambien los fps. Más = más firme y más caro.")]
        [Range(50f, 240f)] public float stepsPerSecond;

        [Tooltip("Pasadas por paso de simulación. Más = la tela se estira menos y cuesta más.")]
        [Range(2, 16)] public int iterations;

        public static CapeClothSettings Default => new()
        {
            shape = new[] { 90f, 45f, 25f, 18f },
            hold = new[] { 1f, 4f, 80f, 200f },
            sway = 0.012f,
            swayFrequency = 1.5f,
            swayDamping = 0.35f,
            maxSway = 0.09f,
            flare = 0.8f,
            gravity = 6f,
            drape = 6f,
            damping = 7f,
            air = 2.5f,
            maxAcceleration = 6f,
            maxSpeed = 3f,
            stretch = 0.04f,
            widthStretch = 0.6f,
            folds = 0.15f,
            smooth = 0.3f,
            armRadius = new[] { 0.05f, 0.055f, 0.05f, 0.045f },
            coverHand = 0.4f,
            shoulderGive = 0.08f,
            settleSeconds = 0.02f,
            armLead = 0.02f,
            maxPushSpeed = 14f,
            stepsPerSecond = 120f,
            iterations = 4,
        };
    }

    /// <summary>
    /// El poncho como una sola tela (ADR-018): los puntos de las cadenas, unidos entre sí con su largo de reposo. Los
    /// brazos la levantan por dentro y lo que sobra cuelga; un tirón hacia la forma modelada conserva el volumen. Es
    /// dinámica basada en posiciones, en pasos fijos, así que da lo mismo a 30 que a 144 fps. No usa transforms.
    /// Los puntos van por cadena, de la raíz al borde.
    /// </summary>
    public sealed class ClimberCapeCloth
    {
        const int MaxSubsteps = 5, SettleSteps = 12;
        const int UpperSamples = 4, ForearmSamples = 4, ArmSamples = UpperSamples + ForearmSamples;
        const float Reach = 0.07f;       // un brazo que ya salió por el borde de la tela deja de levantarla
        const float HandLength = 0.5f;   // de la mano, en largos de antebrazo
        const float MaxLead = 0.08f;     // metros que se adelanta a un brazo rápido
        const float LongestEdge = 0.32f; // de un triángulo de la tela, ya estirado
        const float Tiny = 1e-6f;

        /// <summary>Los puntos que se dibujan, en mundo.</summary>
        public readonly Vector3[] Shown;

        readonly Vector3[] points, shownOffset;

        readonly int chains, stride;
        readonly Vector3[] rest, velocity, start, target, normals;
        readonly Link[] links;
        readonly float[] ropeLength;     // de la raíz a cada punto, siguiendo la tela
        readonly Vector3[] swayOffset, swayVelocity;     // por cadena, en mundo
        readonly float[] fromSide;       // por cadena: 0 en el costado, 1 en el pecho y la espalda
        readonly float[] lifted;         // 0 a 1: cuánto levanta un brazo cada punto
        readonly Vector3[] armsBefore = new Vector3[6], armsNow = new Vector3[6];
        readonly Vector3[] armsSeen = new Vector3[6], armsAhead = new Vector3[6];
        readonly Contact[] contacts = new Contact[ArmSamples * 2];
        readonly float outward;

        bool hasState;
        float pending;                   // tiempo aún sin simular
        Vector3 lastPosition, chestVelocity;
        Quaternion lastRotation, smoothRotation;

        enum LinkKind : byte { Down, Around, Cross, Bend }

        struct Link
        {
            public int A, B;
            public float Length;
            public float ShareA;     // parte del arreglo que mueve A; la raíz casi no cede
            public LinkKind Kind;
        }

        struct Contact
        {
            public int A, B, C;
            public Vector3 Weights, Normal, Point;
            public float Margin, Strength, Room;
        }

        /// <param name="rest">Forma modelada: por cadena, la raíz y la punta de cada hueso, respecto al pecho y con los ejes
        /// del modelo en reposo.</param>
        public ClimberCapeCloth(Vector3[] rest, int chains, int stride)
        {
            this.rest = (Vector3[])rest.Clone();
            this.chains = chains;
            this.stride = stride;
            int count = rest.Length;
            points = new Vector3[count];
            Shown = new Vector3[count];
            shownOffset = new Vector3[count];
            velocity = new Vector3[count];
            start = new Vector3[count];
            target = new Vector3[count];
            normals = new Vector3[count];
            ropeLength = new float[count];
            lifted = new float[count];
            swayOffset = new Vector3[chains];
            swayVelocity = new Vector3[chains];
            fromSide = new float[chains];
            for (int k = 0; k < chains; k++) fromSide[k] = Mathf.Abs(Mathf.Abs(2f * k / chains - 1f) - 0.5f) * 2f;
            outward = ClimberCapeMath.Outward(rest, chains, stride);

            var list = new System.Collections.Generic.List<Link>();
            for (int k = 0; k < chains; k++)
                for (int j = 0; j < stride; j++)
                {
                    int a = k * stride + j, next = (k + 1) % chains * stride + j;
                    if (j > 0) ropeLength[a] = ropeLength[a - 1] + Vector3.Distance(rest[a], rest[a - 1]);
                    if (j + 1 < stride)
                    {
                        Add(a, a + 1, LinkKind.Down);
                        Add(a, next + 1, LinkKind.Cross);
                        Add(next, a + 1, LinkKind.Cross);
                    }
                    if (j > 0) Add(a, next, LinkKind.Around);
                    if (j + 2 < stride) Add(a, a + 2, LinkKind.Bend);
                    if (j > 0) Add(a, (k + 2) % chains * stride + j, LinkKind.Bend);
                }
            links = list.ToArray();

            void Add(int a, int b, LinkKind kind)
            {
                bool rootA = a % stride == 0, rootB = b % stride == 0;
                list.Add(new Link
                {
                    A = a, B = b, Length = Vector3.Distance(rest[a], rest[b]), Kind = kind,
                    ShareA = rootA == rootB ? 0.5f : rootA ? 0.1f : 0.9f,
                });
            }
        }

        /// <summary>La tela en su forma, sin velocidad, en el próximo paso.</summary>
        public void Reset() => hasState = false;

        /// <summary>Avanza la tela un frame.</summary>
        /// <param name="toWorld">Giro de los ejes del modelo en reposo a los del pecho de este frame.</param>
        /// <param name="wind">Velocidad del aire (m/s).</param>
        /// <param name="arms">Hombro, codo y muñeca del brazo izquierdo y del derecho, en mundo.</param>
        public void Step(in CapeClothSettings s, float dt, Vector3 chest, Quaternion toWorld, Vector3 wind,
                         float movementInertia, float rotationInertia, float smoothingSeconds, Vector3[] arms,
                         CapeShape[] shapes, int shapeCount, float pointRadius)
        {
            float stepSeconds = 1f / Mathf.Max(50f, s.stepsPerSecond);
            for (int i = 0; i < rest.Length; i++) target[i] = chest + toWorld * rest[i];
            if (!hasState)
            {
                Array.Copy(target, points, points.Length);
                Array.Clear(velocity, 0, velocity.Length);
                Array.Clear(lifted, 0, lifted.Length);
                Array.Clear(swayOffset, 0, chains);
                Array.Clear(swayVelocity, 0, chains);
                Array.Copy(arms, armsBefore, armsBefore.Length);
                Array.Copy(arms, armsSeen, armsSeen.Length);
                chestVelocity = Vector3.zero;
                lastPosition = chest;
                lastRotation = smoothRotation = toWorld;
                pending = 0f;
                hasState = true;
                // La forma modelada no cuenta con dónde están ahora los brazos: se asienta antes de verse.
                for (int step = 0; step < SettleSteps; step++)
                {
                    Array.Copy(arms, armsNow, armsNow.Length);
                    Substep(s, stepSeconds, Vector3.zero, shapes, shapeCount, pointRadius);
                }
                for (int i = 0; i < points.Length; i++) shownOffset[i] = Conjugate(toWorld) * (points[i] - chest);
                Show(chest, toWorld, 1f);
                return;
            }
            if (dt <= 0f) return;

            // La tela va con el pecho. La inercia y el aire la apartan después, con un tope, así que un arranque en seco no
            // le da un latigazo.
            float follow = smoothingSeconds > 0f ? 1f - Mathf.Exp(-dt / smoothingSeconds) : 1f;
            Vector3 before = chestVelocity;
            chestVelocity += ((chest - lastPosition) / dt - chestVelocity) * follow;
            Vector3 felt = (wind - chestVelocity * movementInertia) * s.air - (chestVelocity - before) * (movementInertia / dt);
            felt = Clamp(felt, s.maxAcceleration);
            Vector3 lean = (Vector3.down - toWorld * Vector3.down) * s.gravity;

            Quaternion smoothBefore = smoothRotation;
            smoothRotation = Blend(smoothRotation, toWorld, follow);
            Quaternion lag = Blend(Quaternion.identity, smoothBefore * Conjugate(smoothRotation), rotationInertia);
            Quaternion carry = lag * (toWorld * Conjugate(lastRotation));
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = chest + carry * (points[i] - lastPosition);
                velocity[i] = carry * velocity[i];
            }
            Quaternion rigid = toWorld * Conjugate(lastRotation);
            Sway(s, dt, felt, carry, toWorld);
            for (int i = 0; i < armsBefore.Length; i++)
            {
                armsBefore[i] = chest + rigid * (armsBefore[i] - lastPosition);
                armsSeen[i] = chest + rigid * (armsSeen[i] - lastPosition);
                // Lo que se ve va un poco por detrás de la tela, así que la tela va lo mismo por delante del brazo.
                armsAhead[i] = arms[i] + Clamp((arms[i] - armsSeen[i]) * (s.armLead / dt), MaxLead);
                armsSeen[i] = arms[i];
            }

            // Pasos fijos: a 30 o a 240 fps la tela es igual de firme. Con muchos fps hay frames sin paso; lo que se ve va
            // suavizado, así que no se nota.
            pending += dt;
            int steps = Mathf.FloorToInt(pending / stepSeconds + 0.01f);
            pending = Mathf.Max(0f, pending - steps * stepSeconds);
            steps = Mathf.Min(steps, MaxSubsteps);
            for (int step = 1; step <= steps; step++)
            {
                for (int i = 0; i < armsNow.Length; i++)
                    armsNow[i] = Vector3.Lerp(armsBefore[i], armsAhead[i], step / (float)steps);
                Substep(s, stepSeconds, lean, shapes, shapeCount, pointRadius);
            }
            if (steps > 0) Array.Copy(armsAhead, armsBefore, armsBefore.Length);

            Show(chest, toWorld, s.settleSeconds > 0f ? 1f - Mathf.Exp(-dt / s.settleSeconds) : 1f);
            lastPosition = chest;
            lastRotation = toWorld;
        }

        // Lo que se dibuja sigue a la tela con un retraso corto, respecto al pecho: quita el temblor sin que el poncho se
        // despegue del cuerpo.
        void Show(Vector3 chest, Quaternion toWorld, float follow)
        {
            Quaternion toShape = Conjugate(toWorld);
            for (int i = 0; i < points.Length; i++)
            {
                shownOffset[i] = Vector3.Lerp(shownOffset[i], toShape * (points[i] - chest), follow);
                Shown[i] = chest + toWorld * shownOffset[i];
            }
        }

        // El vaivén mueve la forma que busca la tela, no la tela: así el pecho puede ser firme frente a un brazo que tira de
        // él y aun así mecerse. Cada cadena tiene su ritmo, y arrastra un poco a las vecinas: la onda recorre el borde.
        void Sway(in CapeClothSettings s, float dt, Vector3 felt, Quaternion carry, Quaternion toWorld)
        {
            float omega = 2f * Mathf.PI * s.swayFrequency;
            for (int k = 0; k < chains; k++)
            {
                float own = omega * (1f + 0.12f * Mathf.Sin(k * 2.4f));
                Vector3 offset = carry * swayOffset[k], speed = carry * swayVelocity[k];
                Vector3 neighbours = (swayOffset[(k + 1) % chains] + swayOffset[(k + chains - 1) % chains]) * 0.5f;
                Vector3 wanted = Vector3.Lerp(felt * s.sway, neighbours, 0.25f);
                // Muelle implícito: no se dispara con un frame largo.
                float stiffness = own * own, damping = 2f * s.swayDamping * own;
                speed = (speed + (wanted - offset) * (stiffness * dt)) / (1f + damping * dt + stiffness * dt * dt);
                offset += speed * dt;
                swayOffset[k] = Clamp(offset, s.maxSway);
                swayVelocity[k] = speed;
            }
            Vector3 up = toWorld * Vector3.up;
            for (int k = 0; k < chains; k++)
            {
                Vector3 offset = swayOffset[k];
                float rise = Vector3.Dot(offset, up);
                Vector3 hem = rest[k * stride + stride - 1];
                Vector3 open = toWorld * new Vector3(hem.x, 0f, hem.z).normalized * (rise * s.flare);
                Vector3 move = offset - up * (rise * 0.5f) + open;
                for (int j = 1; j < stride; j++)
                {
                    float down = j / (float)(stride - 1);
                    target[k * stride + j] += move * (down * Mathf.Sqrt(down));
                }
            }
        }

        void Substep(in CapeClothSettings s, float h, Vector3 lean, CapeShape[] shapes, int shapeCount, float pointRadius)
        {
            float keep = Mathf.Exp(-s.damping * h);
            for (int i = 0; i < points.Length; i++)
            {
                start[i] = points[i];
                int level = i % stride;
                if (level == 0)
                {
                    points[i] = Vector3.Lerp(points[i], target[i], 1f - Mathf.Exp(-14f * h));
                    continue;
                }
                float pull = At(s.shape, level - 1) * Along(s.hold, fromSide[i / stride]);
                Vector3 acceleration = lean * (level / (float)(stride - 1)) +
                                       Vector3.down * (s.drape * lifted[i]);
                velocity[i] = (velocity[i] + acceleration * h) * keep;
                points[i] += velocity[i] * h;
                // Implícito: una forma muy firme no hace vibrar la tela.
                float hold = pull * h * h;
                points[i] += (target[i] - points[i]) * (hold / (1f + hold));
            }

            FindContacts(s, h);
            for (int pass = 0; pass < s.iterations; pass++)
            {
                SolveLinks(s);
                SolveArms();
                bool collide = pass >= s.iterations - 2;     // basta con sacarla del cuerpo al final
                for (int i = 0; i < points.Length; i++)
                {
                    if (i % stride == 0)
                    {
                        points[i] = target[i] + Clamp(points[i] - target[i], s.shoulderGive);
                        continue;
                    }
                    // Nunca más lejos de su raíz que el largo de la tela: evita que se estire en cadena.
                    int root = i - i % stride;
                    points[i] = points[root] + Clamp(points[i] - points[root], ropeLength[i] * (1f + s.stretch));
                    if (!collide) continue;
                    for (int c = 0; c < shapeCount; c++) ClimberCapeMath.Collide(ref points[i], pointRadius, shapes[c]);
                }
            }
            for (int i = 0; i < points.Length; i++) velocity[i] = Clamp((points[i] - start[i]) / h, s.maxSpeed);
        }

        // En escalares: es el bucle que más se repite y los operadores de Vector3 cuestan el triple en Mono.
        void SolveLinks(in CapeClothSettings s)
        {
            Vector3[] p = points;
            for (int l = 0; l < links.Length; l++)
            {
                ref Link link = ref links[l];
                ref Vector3 a = ref p[link.A], b = ref p[link.B];
                float x = b.x - a.x, y = b.y - a.y, z = b.z - a.z;
                float sqr = x * x + y * y + z * z;
                bool down = link.Kind == LinkKind.Down;
                float longest = link.Length * (1f + (down ? s.stretch : s.widthStretch));
                float to, amount;
                if (sqr > longest * longest)
                {
                    if (link.Kind == LinkKind.Bend) continue;
                    to = longest;
                    amount = down ? 1f : link.Kind == LinkKind.Around ? 0.9f : 0.4f;
                }
                else if (sqr < link.Length * link.Length && sqr > Tiny)
                {
                    to = link.Length;
                    amount = down ? 0.8f : link.Kind == LinkKind.Bend ? s.smooth : s.folds;
                }
                else continue;
                float length = (float)Math.Sqrt(sqr), move = (length - to) * amount / length;
                float moveA = move * link.ShareA, moveB = move - moveA;
                a.x += x * moveA;
                a.y += y * moveA;
                a.z += z * moveA;
                b.x -= x * moveB;
                b.y -= y * moveB;
                b.z -= z * moveB;
            }
        }

        // Qué parte de la tela descansa en cada punto del brazo. Se busca una vez por paso; las pasadas la reutilizan.
        void FindContacts(in CapeClothSettings s, float h)
        {
            Array.Clear(normals, 0, normals.Length);
            for (int k = 0; k < chains; k++)
                for (int j = 0; j + 1 < stride; j++)
                {
                    int a = k * stride + j, n = (k + 1) % chains * stride + j;
                    AddNormal(a, a + 1, n);
                    AddNormal(n, a + 1, n + 1);
                }
            for (int i = 0; i < normals.Length; i++)
            {
                normals[i] = normals[i].normalized * outward;
                lifted[i] *= 0.8f;
            }

            for (int c = 0; c < contacts.Length; c++)
            {
                int side = c / ArmSamples, sample = c % ArmSamples + 1;
                Vector3 shoulder = armsNow[side * 3], elbow = armsNow[side * 3 + 1], wrist = armsNow[side * 3 + 2];
                wrist += (wrist - elbow) * (s.coverHand * HandLength);
                Vector3 p = sample <= UpperSamples
                    ? Vector3.Lerp(shoulder, elbow, sample / (float)UpperSamples)
                    : Vector3.Lerp(elbow, wrist, (sample - UpperSamples) / (float)ForearmSamples);
                Contact contact = Nearest(p, side * chains / 2, contacts[c]);
                Vector3 w = contact.Weights;
                Vector3 normal = normals[contact.A] * w.x + normals[contact.B] * w.y + normals[contact.C] * w.z;
                contact.Strength = 0f;
                if (normal.sqrMagnitude > 1e-4f)
                {
                    contact.Normal = normal.normalized;
                    contact.Point = p;
                    contact.Margin = Along(s.armRadius, sample / (float)ArmSamples);
                    Vector3 delta = p - (points[contact.A] * w.x + points[contact.B] * w.y + points[contact.C] * w.z);
                    float aside = (delta - contact.Normal * Vector3.Dot(delta, contact.Normal)).magnitude;
                    contact.Strength = Mathf.Max(0f, 1f - aside / Reach);
                }
                contact.Room = s.maxPushSpeed * h;
                contacts[c] = contact;
            }
        }

        void AddNormal(int a, int b, int c)
        {
            Vector3 normal = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
            normals[a] += normal;
            normals[b] += normal;
            normals[c] += normal;
        }

        Contact Nearest(Vector3 p, int firstChain, in Contact last)
        {
            Contact best = default;
            float bestSqr = float.MaxValue, bestDistance = 1e3f;
            if (last.A != last.B) Try(last.A, last.B, last.C);     // casi siempre sigue siendo el mismo: descarta el resto
            // Una tira más por delante y por detrás de su mitad: un antebrazo puede cruzar el pecho.
            for (int q = -1; q <= chains / 2; q++)
            {
                int k = (firstChain + q + chains) % chains * stride, n = (firstChain + q + 1) % chains * stride;
                for (int j = 0; j + 1 < stride; j++)
                {
                    Try(k + j, k + j + 1, n + j);
                    Try(n + j, k + j + 1, n + j + 1);
                }
            }
            return best;

            void Try(int a, int b, int c)
            {
                // Descarta por distancia a una esquina antes de la cuenta cara.
                Vector3 corner = points[a];
                float x = p.x - corner.x, y = p.y - corner.y, z = p.z - corner.z, near = bestDistance + LongestEdge;
                if (x * x + y * y + z * z > near * near) return;
                Vector3 w = ClimberCapeMath.ClosestOnTriangle(p, points[a], points[b], points[c]);
                float sqr = (p - (points[a] * w.x + points[b] * w.y + points[c] * w.z)).sqrMagnitude;
                if (sqr >= bestSqr) return;
                bestSqr = sqr;
                bestDistance = Mathf.Sqrt(sqr);
                best.A = a;
                best.B = b;
                best.C = c;
                best.Weights = w;
            }
        }

        void SolveArms()
        {
            for (int c = 0; c < contacts.Length; c++)
            {
                Contact contact = contacts[c];
                if (contact.Strength <= 0f) continue;
                Vector3 w = contact.Weights;
                Vector3 surface = points[contact.A] * w.x + points[contact.B] * w.y + points[contact.C] * w.z;
                float missing = Vector3.Dot(contact.Point - surface, contact.Normal) + contact.Margin;
                missing = Mathf.Min(missing * contact.Strength, contact.Room);
                if (missing <= 0f) continue;
                contacts[c].Room -= missing;
                Vector3 push = contact.Normal * (missing / w.sqrMagnitude);
                Push(contact.A, push * w.x, w.x);
                Push(contact.B, push * w.y, w.y);
                Push(contact.C, push * w.z, w.z);
            }

            void Push(int i, Vector3 by, float weight)
            {
                points[i] += by;
                lifted[i] = Mathf.Max(lifted[i], weight);
            }
        }

        static float At(float[] values, int level) =>
            values == null || values.Length == 0 ? 0f : values[Mathf.Min(level, values.Length - 1)];

        static float Along(float[] values, float along)
        {
            if (values == null || values.Length == 0) return 0.06f;
            float f = along * (values.Length - 1);
            int low = Mathf.Min((int)f, values.Length - 1), high = Mathf.Min(low + 1, values.Length - 1);
            return Mathf.Lerp(values[low], values[high], f - low);
        }

        static Vector3 Clamp(Vector3 v, float max)
        {
            float sqr = v.sqrMagnitude;
            return sqr > max * max ? v * (max / Mathf.Sqrt(sqr)) : v;
        }

        static Quaternion Conjugate(Quaternion q) => new(-q.x, -q.y, -q.z, q.w);

        static Quaternion Blend(Quaternion a, Quaternion b, float t)
        {
            float sign = a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w < 0f ? -t : t;
            float keep = 1f - t;
            var q = new Quaternion(a.x * keep + b.x * sign, a.y * keep + b.y * sign, a.z * keep + b.z * sign,
                                   a.w * keep + b.w * sign);
            float length = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return new Quaternion(q.x / length, q.y / length, q.z / length, q.w / length);
        }
    }
}
