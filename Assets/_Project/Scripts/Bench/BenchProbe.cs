using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ANDES.Colossus;
using ANDES.Player;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Bench
{
    /// <summary>
    /// Sonda del banco de medición (S2-2, issue #55; sustituye a <c>PlatformJitterProbe</c> del spike C3). En cada máquina
    /// y para cada copia de cada escalador, mide cuánto se mueve por frame en el espacio de su base y aplica el criterio
    /// del hito con <see cref="JerkMeter"/>: separa los tirones de red de los que ya venían en los datos del dueño y de
    /// los atascos de esta máquina. Cuenta también los agarres perdidos (dueño y observador), los fps y el RTT. Durante la
    /// ventana de medición escribe un CSV con una fila por copia y frame.
    /// <para>Desde el S3 (C1, issue #64) mide también cualquier base móvil (<see cref="IMovingBase"/>), pieza por pieza
    /// (cada pared de la superficie del S2, cada hueso del coloso), con <see cref="SurfaceMeter"/>: la velocidad de cada
    /// pieza frente a su tope, sus saltos y los saltos de la hora del servidor. Cada salto va a <c>events-*.csv</c>.</para>
    /// <para>La crea <see cref="BenchSession"/> en las pruebas a mano. Se ejecuta al final del frame, después de que
    /// <c>ClimberSync</c> coloque a los compañeros.</para>
    /// </summary>
    [DefaultExecutionOrder(10000)]
    public class BenchProbe : MonoBehaviour
    {
        class Track
        {
            public ClimberSync Sync;
            public ClimberMotor Motor;
            public int Id;
            public readonly SourceTrack Source = new();
            public Action<ClimbSnapshot> OnSnapshot;

            // Frame anterior.
            public bool HasSample;
            public Vector3 Local;
            public Transform Frame;
            public byte Teleport;
            public ClimberState State;
            public double RenderTime;
            public bool ChangingBase;

            // Épocas de los datos del dueño: cambian con la base o con un teletransporte.
            public int Epoch;
            public bool HasSnapshot;
            public NetworkBehaviourReference LastBase;
            public byte LastTeleport;

            // Agarre perdido visto desde aquí.
            public float Unresolved;
            public bool EpisodeCounted;
            public int GripLossesSeen;
        }

        readonly List<Track> tracks = new();
        readonly Dictionary<int, PairSummary> pairs = new();
        readonly List<SurfacePart> parts = new();
        readonly Dictionary<string, SurfacePartSummary> partStats = new();
        readonly List<float> frameTimes = new();
        readonly List<float> rttSamples = new();
        readonly StringBuilder line = new();

        NetworkManager nm;
        SpeedLimits limits;
        bool hasLimits;
        float typicalDt = 1f / 60f;
        float nextRefresh;
        float nextRtt;
        float lastSurfaceJumpAt = float.NegativeInfinity;
        double lastServerTime;
        bool hasServerTime;
        float windowStart;
        float rttNow;
        StreamWriter csv;
        StreamWriter events;
        InstanceSummary summary;
        GUIStyle labelStyle;

        /// <summary>Está dentro de la ventana de medición.</summary>
        public bool Measuring { get; private set; }

        /// <summary>Texto de estado que muestra en pantalla (lo escribe <see cref="BenchSession"/>).</summary>
        public string Status { get; set; } = "";

        /// <summary>Muestra el recuadro en pantalla (F8 lo oculta).</summary>
        public bool ShowOverlay { get; set; } = true;

        /// <summary>Escalador propio (para contar sus agarres perdidos).</summary>
        public ClimberSync Own { get; private set; }

        /// <summary>Escaladores con copia en esta máquina ahora mismo.</summary>
        public int ClimberCount => tracks.Count;

        public void Configure(string run, int latencyMs, string outDir)
        {
            nm = NetworkManager.Singleton;
            summary = new InstanceSummary { run = run, latencyMs = latencyMs };
            OutDir = outDir;
        }

        public string OutDir { get; private set; }

        /// <summary>Empieza la ventana: pone a cero lo contado y abre el CSV.</summary>
        public void BeginWindow()
        {
            if (nm == null) nm = NetworkManager.Singleton;
            pairs.Clear();
            partStats.Clear();
            frameTimes.Clear();
            rttSamples.Clear();
            foreach (Track t in tracks) t.GripLossesSeen = t.Motor != null ? t.Motor.GripLossCount : 0;
            windowStart = Time.unscaledTime;
            summary.role = nm != null && nm.IsServer ? "host" : "client";
            summary.clientId = nm != null ? (int)nm.LocalClientId : 0;
            summary.platformMoving = parts.Count == 0 || parts.Exists(p => Alive(p) && p.Base.IsMoving);
            summary.surfaceJumps = 0;
            summary.clockJumps = 0;
            summary.clockJumpMaxMs = 0f;

            if (!string.IsNullOrEmpty(OutDir))
            {
                Directory.CreateDirectory(OutDir);
                string suffix = summary.role == "host" ? "host" : $"client{summary.clientId}";
                csv = new StreamWriter(Path.Combine(OutDir, $"frames-{suffix}.csv"), false, new UTF8Encoding(false), 1 << 16);
                csv.WriteLine("observer,target,remote,t_local,t_server,dt,state,base,lx,ly,lz,disp,limit,src_speed," +
                              "ratio,cause,rtt_ms");
                events = new StreamWriter(Path.Combine(OutDir, $"events-{suffix}.csv"), false, new UTF8Encoding(false));
                events.WriteLine("t_local,t_server,dt,server_step,kind,part,disp,speed,cap");
            }
            Measuring = true;
        }

        /// <summary>Termina la ventana, cierra los CSV y devuelve el resumen (también lo escribe en la carpeta).</summary>
        public InstanceSummary EndWindow()
        {
            InstanceSummary result = Save();
            Measuring = false;
            csv?.Dispose();
            csv = null;
            events?.Dispose();
            events = null;
            return result;
        }

        /// <summary>
        /// Escribe el resumen de lo medido hasta ahora sin cerrar la ventana: si Unity se cierra de golpe, queda lo último
        /// guardado.
        /// </summary>
        public InstanceSummary Save()
        {
            csv?.Flush();
            events?.Flush();
            float window = Time.unscaledTime - windowStart;
            summary.windowSeconds = window;
            summary.frames = frameTimes.Count;
            summary.fpsMean = window > 0f ? frameTimes.Count / window : 0f;
            float p99 = BenchStats.Percentile(new List<float>(frameTimes), 0.99f); // copia: Percentile ordena
            summary.fpsLow1 = p99 > 0f ? 1f / p99 : 0f;
            summary.rttMeanMs = BenchStats.Mean(rttSamples);
            summary.rttP95Ms = BenchStats.Percentile(new List<float>(rttSamples), 0.95f);
            summary.pairs = new List<PairSummary>(pairs.Values);
            summary.pairs.Sort((a, b) => a.target.CompareTo(b.target));
            summary.parts = new List<SurfacePartSummary>(partStats.Values);
            summary.parts.Sort((a, b) => string.CompareOrdinal(a.part, b.part));

            if (!string.IsNullOrEmpty(OutDir))
            {
                File.WriteAllText(Path.Combine(OutDir, summary.FileName), JsonUtility.ToJson(summary, true));
                File.WriteAllText(Path.Combine(OutDir, "report.md"), BenchReport.ToMarkdown(new[] { summary }, 1));
            }
            return summary;
        }

        void OnDestroy()
        {
            csv?.Dispose();
            events?.Dispose();
            foreach (Track t in tracks)
                if (t.Sync != null) t.Sync.SnapshotReceived -= t.OnSnapshot;
        }

        void LateUpdate()
        {
            float dt = Time.unscaledDeltaTime;
            if (dt <= 0f) return;
            if (nm == null) nm = NetworkManager.Singleton;
            if (Time.unscaledTime >= nextRefresh) Refresh();

            bool stall = JerkMeter.IsStall(dt, typicalDt);
            if (!stall) typicalDt += (dt - typicalDt) * 0.05f;

            double serverStep = MeasureClock(dt);
            MeasureSurfaces(dt, serverStep);

            if (Time.unscaledTime >= nextRtt)
            {
                nextRtt = Time.unscaledTime + 0.25f;
                rttNow = MeasureRtt();
                if (Measuring && rttNow >= 0f) rttSamples.Add(rttNow);
            }
            if (Measuring) frameTimes.Add(dt);

            foreach (Track t in tracks)
            {
                if (t.Sync == null || !t.Sync.IsSpawned) continue;
                Measure(t, dt, stall);
            }
        }

        // Cuánto avanzó la hora del servidor en este frame (dt sin conexión) y si saltó.
        double MeasureClock(float dt)
        {
            bool online = nm != null && nm.IsListening && (nm.IsServer || nm.IsConnectedClient);
            if (!online)
            {
                hasServerTime = false;
                return dt;
            }

            double now = nm.ServerTime.Time;
            double step = hasServerTime ? now - lastServerTime : dt;
            bool jumped = hasServerTime && SurfaceMeter.IsClockJump(step, dt);
            lastServerTime = now;
            hasServerTime = true;
            if (!jumped || !Measuring) return step;

            float errorMs = (float)((step - dt) * 1000.0);
            summary.clockJumps++;
            summary.clockJumpMaxMs = Mathf.Max(summary.clockJumpMaxMs, Mathf.Abs(errorMs));
            WriteEvent(dt, step, "hora", "", 0f, 0f, 0f);
            Debug.LogWarning($"[Banco] La hora del servidor saltó {errorMs:+0;-0} ms en un frame de {dt * 1000f:0} ms " +
                             $"(hora {now:F3}, saltos {summary.clockJumps}).");
            return step;
        }

        // Cada pieza de cada base móvil: velocidad frente a su tope y saltos.
        void MeasureSurfaces(float dt, double serverStep)
        {
            SurfacePart worst = null;
            float worstDisplacement = 0f;
            float worstRatio = 0f;
            foreach (SurfacePart p in parts)
            {
                if (!Alive(p) || !p.Step(out float displacement)) continue;
                bool jump = SurfaceMeter.IsJump(displacement, p.Cap, dt);
                if (jump)
                {
                    float ratio = displacement / SurfaceMeter.JumpThreshold(p.Cap, dt);
                    if (ratio > worstRatio)
                    {
                        worst = p;
                        worstRatio = ratio;
                        worstDisplacement = displacement;
                    }
                }
                if (!Measuring) continue;
                SurfacePartSummary s = PartStats(p);
                if (jump) s.jumps++;
                else s.peakSpeed = Mathf.Max(s.peakSpeed, displacement / dt);
            }

            if (worst == null) return;
            lastSurfaceJumpAt = Time.unscaledTime;
            if (!Measuring) return;
            summary.surfaceJumps++;
            float speed = worstDisplacement / dt;
            WriteEvent(dt, serverStep, "superficie", worst.Name, worstDisplacement, speed, worst.Cap);
            Debug.LogWarning($"[Banco] La superficie saltó: {worst.Name} a {speed:F2} m/s (tope {worst.Cap:F2}) en un " +
                             $"frame de {dt * 1000f:0} ms; la hora avanzó {serverStep * 1000.0:0} ms " +
                             $"(saltos {summary.surfaceJumps}).");
        }

        SurfacePartSummary PartStats(SurfacePart p)
        {
            if (!partStats.TryGetValue(p.Name, out SurfacePartSummary s))
            {
                s = new SurfacePartSummary { part = p.Name, cap = p.Cap };
                partStats.Add(p.Name, s);
            }
            return s;
        }

        void WriteEvent(float dt, double serverStep, string kind, string part, float displacement, float speed, float cap)
        {
            if (events == null) return;
            CultureInfo c = CultureInfo.InvariantCulture;
            events.WriteLine(string.Join(",",
                Time.unscaledTime.ToString("0.0000", c), (nm != null ? nm.ServerTime.Time : 0.0).ToString("0.0000", c),
                dt.ToString("0.00000", c), serverStep.ToString("0.00000", c), kind, part,
                displacement.ToString("0.00000", c), speed.ToString("0.###", c), cap.ToString("0.###", c)));
        }

        // La pieza y su base siguen existiendo (el operador de Unity detecta los destruidos).
        static bool Alive(SurfacePart p) => p.Frame != null && p.Base is UnityEngine.Object b && b != null;

        void Measure(Track t, float dt, bool stall)
        {
            ClimberSync sync = t.Sync;
            bool remote = !sync.IsOwner;
            if (!hasLimits && t.Motor != null && t.Motor.Tuning != null && t.Motor.ClimbTuning != null)
            {
                limits = SpeedLimits.From(t.Motor.Tuning, t.Motor.ClimbTuning);
                hasLimits = true;
            }

            Transform frame = sync.BaseFrame;
            bool resolved = sync.BaseResolved;
            byte teleport = sync.TeleportCount;
            ClimberState state = sync.State;
            Vector3 position = sync.transform.position;
            Vector3 local = frame != null ? frame.InverseTransformPoint(position) : position;
            PairSummary stats = Measuring ? Stats(t) : null;

            // Agarre perdido visto desde aquí: el compañero agarrado sin superficie a la que ir pegado.
            if (remote && ClimberTransitions.IsAttached(state) && !resolved)
            {
                t.Unresolved += dt;
                if (!t.EpisodeCounted && t.Unresolved > BenchCriteria.UnresolvedBaseSeconds)
                {
                    t.EpisodeCounted = true;
                    if (stats != null) stats.gripLossesObserved++;
                }
            }
            else
            {
                t.Unresolved = 0f;
                t.EpisodeCounted = false;
            }

            // Agarre perdido por el propio dueño.
            if (!remote && t.Motor != null && t.Motor.GripLossCount != t.GripLossesSeen)
            {
                int lost = t.Motor.GripLossCount - t.GripLossesSeen;
                t.GripLossesSeen = t.Motor.GripLossCount;
                if (Measuring)
                {
                    summary.ownGripLosses += lost;
                    bool surfaceJumped = Time.unscaledTime - lastSurfaceJumpAt <= BenchCriteria.SurfaceJumpWindowSeconds;
                    if (nm != null && !nm.IsServer && surfaceJumped) summary.ownGripLossesNetwork += lost;
                }
            }

            // El paso de una base a otra (un envío, al agarrarse o caer sobre la losa) no tiene un espacio común en que
            // medir: se excluye, como el cambio de base en el propio frame. También el primer frame después: parte de la
            // pose a medio paso y recorre lo que le quedaba (los 13 «tirones de red» del anfitrión en la corrida por
            // Relay del 14 nov 2026, issue #57, eran todos ese frame).
            bool changingBase = remote && (sync.ChangingBase || t.ChangingBase);
            bool continuous = t.HasSample && resolved && frame == t.Frame && teleport == t.Teleport && hasLimits &&
                              !changingBase;
            if (stats != null && resolved) stats.seconds += dt;

            if (continuous)
            {
                var sample = new FrameSample
                {
                    Displacement = (local - t.Local).magnitude,
                    Dt = dt,
                    SpeedLimit = limits.For(t.State, state),
                    Remote = remote,
                    Stall = stall,
                };
                if (remote)
                    sample.SourceSpeed = t.Source.MaxSpeed(t.RenderTime - BenchCriteria.OwnerSnapMarginSeconds,
                                                           sync.RenderTimeNow);
                JerkCause cause = JerkMeter.Classify(sample);
                float ratio = sample.Displacement / JerkMeter.Threshold(sample.SpeedLimit, dt);

                if (stats != null)
                {
                    stats.frames++;
                    // Peor frame que se puede achacar a la red: ni los saltos del dueño ni los atascos de esta máquina.
                    if ((cause is JerkCause.None or JerkCause.Network) && ratio > stats.worstRatio)
                        stats.worstRatio = ratio;
                    switch (cause)
                    {
                        case JerkCause.Network: stats.jerksNetwork++; break;
                        case JerkCause.Owner: stats.jerksOwner++; break;
                        case JerkCause.Other: stats.jerksOther++; break;
                        case JerkCause.Own: stats.jerksOwn++; break;
                    }
                    WriteRow(t, remote, dt, state, frame, local, sample, ratio, cause.ToString());
                }
            }
            else if (stats != null)
            {
                stats.excludedFrames++;
                WriteRow(t, remote, dt, state, frame, local, default, 0f,
                         !resolved ? "unresolved" : changingBase ? "rebase" : "excluded");
            }

            t.HasSample = resolved;
            t.Local = local;
            t.Frame = frame;
            t.Teleport = teleport;
            t.State = state;
            t.RenderTime = sync.RenderTimeNow;
            t.ChangingBase = remote && sync.ChangingBase;
        }

        PairSummary Stats(Track t)
        {
            if (!pairs.TryGetValue(t.Id, out PairSummary s))
            {
                s = new PairSummary { target = t.Id, remote = !t.Sync.IsOwner };
                pairs.Add(t.Id, s);
            }
            return s;
        }

        void WriteRow(Track t, bool remote, float dt, ClimberState state, Transform frame, Vector3 local,
                      in FrameSample s, float ratio, string cause)
        {
            if (csv == null) return;
            CultureInfo c = CultureInfo.InvariantCulture;
            line.Clear();
            line.Append(summary.clientId).Append(',').Append(t.Id).Append(',').Append(remote ? 1 : 0).Append(',')
                .Append(Time.unscaledTime.ToString("0.0000", c)).Append(',')
                .Append((nm != null ? nm.ServerTime.Time : 0.0).ToString("0.0000", c)).Append(',')
                .Append(dt.ToString("0.00000", c)).Append(',').Append(state).Append(',')
                .Append(frame != null ? frame.name : "mundo").Append(',')
                .Append(local.x.ToString("0.0000", c)).Append(',').Append(local.y.ToString("0.0000", c)).Append(',')
                .Append(local.z.ToString("0.0000", c)).Append(',')
                .Append(s.Displacement.ToString("0.00000", c)).Append(',').Append(s.SpeedLimit.ToString("0.##", c))
                .Append(',').Append(s.SourceSpeed.ToString("0.###", c)).Append(',').Append(ratio.ToString("0.###", c))
                .Append(',').Append(cause).Append(',').Append(rttNow.ToString("0", c));
            csv.WriteLine(line);
        }

        // Los escaladores aparecen y desaparecen con las conexiones: se repasa la lista una vez por segundo.
        void Refresh()
        {
            nextRefresh = Time.unscaledTime + 1f;
            if (parts.Count == 0 || !parts.TrueForAll(Alive)) DiscoverParts();

            for (int i = tracks.Count - 1; i >= 0; i--)
            {
                if (tracks[i].Sync != null) continue;
                tracks.RemoveAt(i);
            }
            Own = null;
            foreach (ClimberSync sync in FindObjectsByType<ClimberSync>(FindObjectsSortMode.None))
            {
                if (!sync.IsSpawned) continue;
                if (sync.IsOwner) Own = sync;
                if (tracks.Exists(t => t.Sync == sync)) continue;
                var track = new Track { Sync = sync, Motor = sync.GetComponent<ClimberMotor>(), Id = (int)sync.OwnerClientId };
                track.GripLossesSeen = track.Motor != null ? track.Motor.GripLossCount : 0;
                track.OnSnapshot = snapshot => Record(track, snapshot);
                sync.SnapshotReceived += track.OnSnapshot;
                tracks.Add(track);
            }
        }

        // Las bases móviles de la escena, pieza por pieza. Están colocadas en la escena, así que basta con buscarlas al
        // empezar y si alguna desaparece.
        void DiscoverParts()
        {
            parts.Clear();
            foreach (MonoBehaviour b in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
                if (b is IMovingBase movingBase) parts.AddRange(SurfaceMeter.Discover(movingBase));
        }

        static void Record(Track t, ClimbSnapshot snapshot)
        {
            if (!t.HasSnapshot || !snapshot.Base.Equals(t.LastBase) || snapshot.TeleportCount != t.LastTeleport) t.Epoch++;
            t.HasSnapshot = true;
            t.LastBase = snapshot.Base;
            t.LastTeleport = snapshot.TeleportCount;
            // Con el mismo hueco que el búfer de la copia: tras un rato quieto, el salto cabe en el último envío.
            t.Source.Add(snapshot.Time, snapshot.Position, t.Epoch, t.Sync.SendInterval, t.Sync.IdleGapSeconds);
        }

        float MeasureRtt()
        {
            if (nm == null || !nm.IsListening || nm.NetworkConfig.NetworkTransport == null) return -1f;
            NetworkTransport transport = nm.NetworkConfig.NetworkTransport;
            if (!nm.IsServer) return nm.IsConnectedClient ? transport.GetCurrentRtt(NetworkManager.ServerClientId) : -1f;

            float sum = 0f;
            int n = 0;
            foreach (ulong id in nm.ConnectedClientsIds)
            {
                if (id == NetworkManager.ServerClientId) continue;
                sum += transport.GetCurrentRtt(id);
                n++;
            }
            return n > 0 ? sum / n : -1f;
        }

        void OnGUI()
        {
            if (Application.isBatchMode || !ShowOverlay) return;
            labelStyle ??= new GUIStyle(GUI.skin.label) { wordWrap = true };
            line.Clear();
            line.Append(Status);
            float fps = typicalDt > 0f ? 1f / typicalDt : 0f;
            line.Append($"\n{fps:0} fps · RTT {(rttNow >= 0f ? rttNow.ToString("0") : "-")} ms");
            if (Measuring)
            {
                line.Append($"\nSaltos de la superficie {summary.surfaceJumps} · de la hora {summary.clockJumps}");
                foreach (PairSummary p in pairs.Values)
                {
                    if (!p.remote) continue;
                    line.Append($"\nJ{p.target}: {p.NetworkJerksPerMinute:0.0} tirones de red/min " +
                                $"(red {p.jerksNetwork}, dueño {p.jerksOwner}, otra {p.jerksOther}), " +
                                $"agarres perdidos {p.gripLossesObserved}");
                }
            }
            const float Width = 520f;
            string body = line.ToString();
            float height = labelStyle.CalcHeight(new GUIContent(body), Width) + 4f;
            GUI.Box(new Rect(6f, 36f, Width + 8f, height + 22f), "Banco de medición (S2-2) · F8 oculta");
            GUI.Label(new Rect(10f, 56f, Width, height), body, labelStyle);
        }
    }
}
