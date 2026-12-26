using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// AR1.2 (TDD 7.1): lo que <see cref="ClimberAnimator"/> le pasa al Animator del escalador. La velocidad se suaviza
    /// y la vertical no; el ritmo solo sube por encima del clip; una caída larga pasa a la pose de caída y una que hace
    /// daño aterriza duro; coronar se reconoce por la subida de golpe al dejar de escalar; escalando, el modelo se
    /// acerca a la pared y el clip de trepar va hacia atrás al bajar. Los números son los de los assets, pasados a mano.
    /// </summary>
    public class ClimberAnimationTests
    {
        const float Smoothing = 0.1f;
        const float RunClip = 3.49f;
        const float ClimbClip = 0.52f;
        const float MaxRate = 3f;
        const float Gravity = 20f;
        const float FallingDrop = 1.5f;
        const float SafeFall = 5f;
        const float SurfaceOffset = 0.45f;
        const float ClipWall = 0.3f;
        const float OffsetSeconds = 0.15f;
        const float MantleRise = 0.5f;
        const float MantleSignal = 0.2f;
        const float Dt = 1f / 60f;
        const float Tolerance = 1e-3f;

        static readonly ClimberAnimationSettings Settings = new()
        {
            SmoothingSeconds = Smoothing,
            RunClipSpeed = RunClip,
            ClimbClipSpeed = ClimbClip,
            MaxPlayRate = MaxRate,
            FallingSpeed = ClimberAnimationSettings.SpeedAfterDrop(Gravity, FallingDrop),
            HardLandingSpeed = ClimberAnimationSettings.SpeedAfterDrop(Gravity, SafeFall),
            ClimbModelForward = SurfaceOffset - ClipWall,
            ModelOffsetSeconds = OffsetSeconds,
            MantleMinRise = MantleRise,
            MantleSignalSeconds = MantleSignal,
            StopMinSpeed = 4f,
            StopMinRunSeconds = 0.5f,
            StopConfirmSeconds = 0.07f,
            StopSignalSeconds = 0.75f,
            BackJumpMinSpeed = 3.5f,
        };

        static ClimberAnimationSignals Step(ClimberAnimationSignals previous, ClimberState state, Vector3 velocity,
                                            float dt = Dt, bool measured = true) =>
            ClimberAnimationRules.Step(previous, state, velocity * dt, dt, Settings, measured);

        // Avanza a 60 fps con la misma velocidad.
        static ClimberAnimationSignals Run(ClimberAnimationSignals signals, ClimberState state, Vector3 velocity,
                                           float seconds)
        {
            int frames = Mathf.RoundToInt(seconds / Dt);
            for (int i = 0; i < frames; i++) signals = Step(signals, state, velocity);
            return signals;
        }

        static ClimberAnimationSignals Run(ClimberState state, Vector3 velocity, float seconds) =>
            Run(ClimberAnimationSignals.Idle, state, velocity, seconds);

        // Cae desde quieto los metros pedidos con la gravedad de los ajustes, a 60 fps, y aterriza.
        static ClimberAnimationSignals FallAndLand(float height)
        {
            ClimberAnimationSignals signals = Step(ClimberAnimationSignals.Idle, ClimberState.Fall, Vector3.zero);
            float fallen = 0f, speed = 0f;
            while (fallen < height)
            {
                speed += Gravity * Dt;
                fallen += speed * Dt;
                signals = Step(signals, ClimberState.Fall, Vector3.down * speed);
            }
            return Step(signals, ClimberState.Walk, Vector3.zero);
        }

        // Frenada

        const float WalkSpeed = 3.1f, SprintSpeed = 5.25f, Braking = 26f;

        // Lleva esa velocidad un rato, frena como el motor (MovementTuning_Nuevo.groundAcceleration) y se queda quieto.
        static ClimberAnimationSignals Brake(float speed, float dt, float seconds = 1f)
        {
            ClimberAnimationSignals signals = ClimberAnimationSignals.Idle;
            for (float t = 0f; t < seconds; t += dt) signals = Step(signals, ClimberState.Walk, Vector3.forward * speed, dt);
            for (speed -= Braking * dt; speed > 0f; speed -= Braking * dt)
                signals = Step(signals, ClimberState.Walk, Vector3.forward * speed, dt);
            for (float t = 0f; t < 0.1f; t += dt) signals = Step(signals, ClimberState.Walk, Vector3.zero, dt);
            return signals;
        }

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(144)]
        public void PararseEsprintando_MuestraLaFrenada(int fps)
        {
            Assert.IsTrue(Brake(SprintSpeed, 1f / fps).Stopping);
        }

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(144)]
        public void PararseCaminando_NoMuestraLaFrenada(int fps)
        {
            Assert.IsFalse(Brake(WalkSpeed, 1f / fps).Stopping);
        }

        [Test]
        public void UnToqueDeEsprint_NoMuestraLaFrenada()
        {
            Assert.IsFalse(Brake(SprintSpeed, Dt, 0.3f).Stopping);
        }

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(144)]
        public void CambiarDeSentidoEsprintando_NuncaMuestraLaFrenada(int fps)
        {
            float dt = 1f / fps;
            ClimberAnimationSignals signals = ClimberAnimationSignals.Idle;
            for (float t = 0f; t < 1f; t += dt) signals = Step(signals, ClimberState.Walk, Vector3.forward * SprintSpeed, dt);
            for (float speed = SprintSpeed; speed > -SprintSpeed; speed -= Braking * dt)
            {
                signals = Step(signals, ClimberState.Walk, Vector3.forward * speed, dt);
                Assert.IsFalse(signals.Stopping, $"a {speed} m/s");
            }
        }

        [Test]
        public void EsprintarCaminarYPararse_NoMuestraLaFrenada()
        {
            ClimberAnimationSignals signals = ClimberAnimationSignals.Idle;
            for (int i = 0; i < 60; i++) signals = Step(signals, ClimberState.Walk, Vector3.forward * SprintSpeed);
            for (int i = 0; i < 60; i++) signals = Step(signals, ClimberState.Walk, Vector3.forward * WalkSpeed);
            Assert.IsFalse(Run(signals, ClimberState.Walk, Vector3.zero, 0.1f).Stopping);
        }

        [Test]
        public void Frenada_AcabaSolaYNoSeRepite()
        {
            ClimberAnimationSignals signals = Brake(SprintSpeed, Dt);
            signals = Run(signals, ClimberState.Walk, Vector3.zero, 0.9f);
            Assert.IsFalse(signals.Stopping);
            Assert.IsFalse(Run(signals, ClimberState.Walk, Vector3.zero, 0.5f).Stopping);
        }

        [Test]
        public void Frenada_SeCortaAlMoverseOAlSaltar()
        {
            ClimberAnimationSignals signals = Brake(SprintSpeed, Dt);
            Assert.IsFalse(Step(signals, ClimberState.Walk, Vector3.forward * 2f).Stopping);
            Assert.IsFalse(Step(signals, ClimberState.Fall, Vector3.up * 6f).Stopping);
        }

        // Estados

        [Test]
        public void ElInspectorExponeCincoReaccionesConTramosValidos()
        {
            var tuning = UnityEditor.AssetDatabase.LoadAssetAtPath<AnimationTuning>(
                "Assets/_Project/Tuning/AnimationTuning.asset");
            var editor = UnityEditor.Editor.CreateEditor(tuning);
            try
            {
                Assert.AreEqual("AnimationTuningEditor", editor.GetType().Name);
                var properties = editor.serializedObject.GetIterator();
                int count = 0;
                bool enter = true;
                while (properties.NextVisible(enter))
                {
                    enter = false;
                    if (properties.type != nameof(ReactionPlayback)) continue;
                    var clip = (ReactionPlayback)properties.boxedValue;
                    Assert.That(clip.startPercent, Is.InRange(0, 99));
                    Assert.That(clip.endPercent, Is.InRange(clip.startPercent + 1, 100));
                    Assert.Greater(clip.speed, 0f);
                    count++;
                }
                Assert.AreEqual(5, count);
            }
            finally { Object.DestroyImmediate(editor); }
        }

        [TestCase(0, 50, 1f, 1f)]
        [TestCase(25, 75, 2f, 0.5f)]
        [TestCase(40, 100, 0.5f, 2.4f)]
        public void DuracionDelTramoDependeDeInicioFinYVelocidad(int start, int end, float speed, float expected)
        {
            var clip = new ReactionPlayback(end) { startPercent = start, speed = speed };
            Assert.AreEqual(expected, clip.Duration(2f), 0.0001f);
        }

        [TestCase(ClimberState.Walk, true, false)]
        [TestCase(ClimberState.Rest, true, false)]
        [TestCase(ClimberState.Climb, false, true)]
        [TestCase(ClimberState.Fall, false, false)]
        [TestCase(ClimberState.WallJump, false, false)]
        public void DePieYEscalando_SegunElEstado(ClimberState state, bool grounded, bool climbing)
        {
            ClimberAnimationSignals signals = Step(ClimberAnimationSignals.Idle, state, Vector3.zero);
            Assert.AreEqual(grounded, signals.Grounded);
            Assert.AreEqual(climbing, signals.Climbing);
        }

        [Test]
        public void EmpiezaQuietoYDePie()
        {
            ClimberAnimationSignals idle = ClimberAnimationSignals.Idle;
            Assert.AreEqual(0f, idle.Speed);
            Assert.IsTrue(idle.Grounded);
            Assert.IsFalse(idle.Climbing || idle.Falling || idle.HardLanding || idle.Mantling);
            Assert.AreEqual(1f, idle.PlayRate);
        }

        // Velocidad

        [Test]
        public void Velocidad_LlegaALaDelPlano()
        {
            Assert.AreEqual(5f, Run(ClimberState.Walk, new Vector3(3f, 0f, 4f), 2f).Speed, Tolerance);
        }

        [Test]
        public void Velocidad_EnElAireNoCuentaLoVertical()
        {
            Assert.AreEqual(2f, Run(ClimberState.Fall, new Vector3(0f, -9f, 2f), 2f).Speed, Tolerance);
        }

        [Test]
        public void Velocidad_EscalandoCuentaTodoElMovimiento()
        {
            Assert.AreEqual(1.5f, Run(ClimberState.Climb, new Vector3(0.9f, 1.2f, 0f), 2f).Speed, Tolerance);
        }

        [Test]
        public void Velocidad_SeSuavizaConSuConstante()
        {
            ClimberAnimationSignals signals = Step(ClimberAnimationSignals.Idle, ClimberState.Walk,
                                                   new Vector3(5f, 0f, 0f), Smoothing);
            Assert.AreEqual(5f * (1f - Mathf.Exp(-1f)), signals.Speed, Tolerance);
        }

        [Test]
        public void Velocidad_BajaAlParar()
        {
            ClimberAnimationSignals moving = Run(ClimberState.Walk, new Vector3(4.5f, 0f, 0f), 1f);
            ClimberAnimationSignals stopped = Step(moving, ClimberState.Walk, Vector3.zero);
            Assert.Less(stopped.Speed, moving.Speed);
            Assert.Greater(stopped.Speed, 0f, "Un frame no basta para pararse del todo: el suavizado evita el salto.");
        }

        [Test]
        public void SaltoDePose_NoCambiaLaVelocidad()
        {
            ClimberAnimationSignals walking = Run(ClimberState.Walk, new Vector3(4.5f, 0f, 0f), 1f);
            ClimberAnimationSignals signals = Step(walking, ClimberState.Walk, new Vector3(0f, 0f, 90f), measured: false);
            Assert.AreEqual(walking.Speed, signals.Speed);
            Assert.AreEqual(walking.VerticalSpeed, signals.VerticalSpeed);
        }

        [TestCase(5f)]
        [TestCase(-3f)]
        public void VelocidadVertical_InmediataYConSigno(float vertical)
        {
            ClimberAnimationSignals signals = Step(ClimberAnimationSignals.Idle, ClimberState.Fall,
                                                   new Vector3(0f, vertical, 0f));
            Assert.AreEqual(vertical, signals.VerticalSpeed, Tolerance);
        }

        // Ritmo

        [TestCase(0f, 1f)]
        [TestCase(1.1f, 1f)]
        [TestCase(RunClip, 1f)]
        [TestCase(4.5f, 4.5f / RunClip)]
        [TestCase(7f, 7f / RunClip)]
        [TestCase(20f, MaxRate)]
        public void Ritmo_SoloSubePorEncimaDelClip(float speed, float rate)
        {
            Assert.AreEqual(rate, ClimberAnimationRules.PlayRate(speed, RunClip, MaxRate), Tolerance);
        }

        [Test]
        public void Ritmo_SinClipEsUno()
        {
            Assert.AreEqual(1f, ClimberAnimationRules.PlayRate(7f, 0f, MaxRate));
        }

        [Test]
        public void Ritmo_TopeMenorQueUnoSeTomaComoUno()
        {
            Assert.AreEqual(1f, ClimberAnimationRules.PlayRate(7f, RunClip, 0.5f));
        }

        [Test]
        public void Ritmo_SigueALaVelocidadSuavizada()
        {
            Assert.AreEqual(7f / RunClip, Run(ClimberState.Walk, new Vector3(0f, 0f, 7f), 2f).PlayRate, Tolerance);
        }

        // Escalada

        [Test]
        public void Trepar_UsaElRitmoDelClipDeTrepar()
        {
            ClimberAnimationSignals signals = Run(ClimberState.Climb, new Vector3(0f, 1.2f, 0f), 2f);
            Assert.AreEqual(1.2f / ClimbClip, signals.PlayRate, Tolerance);
        }

        [Test]
        public void Trepar_DeLadoVaHaciaDelante()
        {
            Assert.Greater(Run(ClimberState.Climb, new Vector3(1.2f, -0.3f, 0f), 2f).PlayRate, 0f);
        }

        [Test]
        public void Bajar_VaHaciaAtras()
        {
            ClimberAnimationSignals signals = Run(ClimberState.Climb, new Vector3(0.3f, -1.2f, 0f), 2f);
            Assert.AreEqual(-new Vector2(0.3f, -1.2f).magnitude / ClimbClip, signals.PlayRate, Tolerance);
        }

        [Test]
        public void Bajar_ConservaElSentidoEnUnSaltoDePose()
        {
            ClimberAnimationSignals down = Run(ClimberState.Climb, new Vector3(0f, -1.2f, 0f), 1f);
            ClimberAnimationSignals signals = Step(down, ClimberState.Climb, new Vector3(30f, 0f, 0f), measured: false);
            Assert.Less(signals.PlayRate, 0f);
        }

        [Test]
        public void Escalando_ElModeloSeAcercaALaParedYVuelveAlSoltarse()
        {
            ClimberAnimationSignals climbing = Run(ClimberState.Climb, Vector3.zero, 2f);
            Assert.AreEqual(SurfaceOffset - ClipWall, climbing.ModelForward, Tolerance);

            ClimberAnimationSignals oneStep = Step(ClimberAnimationSignals.Idle, ClimberState.Climb, Vector3.zero,
                                                   OffsetSeconds);
            Assert.AreEqual((SurfaceOffset - ClipWall) * (1f - Mathf.Exp(-1f)), oneStep.ModelForward, Tolerance);

            Assert.AreEqual(0f, Run(climbing, ClimberState.Fall, Vector3.zero, 2f).ModelForward, Tolerance);
        }

        [Test]
        public void Ajustes_ElModeloNuncaSeAlejaDeLaPared()
        {
            var animation = ScriptableObject.CreateInstance<AnimationTuning>();
            var climb = ScriptableObject.CreateInstance<ClimbTuning>();
            try
            {
                animation.climbClipWallDistance = 1f;
                climb.surfaceOffset = 0.45f;
                Assert.AreEqual(0f, ClimberAnimationSettings.From(animation, null, climb, null).ClimbModelForward);
            }
            finally
            {
                Object.DestroyImmediate(animation);
                Object.DestroyImmediate(climb);
            }
        }

        // Caída y aterrizaje

        [Test]
        public void VelocidadTrasCaer_EsLaDeCaidaLibre()
        {
            Assert.AreEqual(10f, ClimberAnimationSettings.SpeedAfterDrop(Gravity, 2.5f), Tolerance);
            Assert.AreEqual(0f, ClimberAnimationSettings.SpeedAfterDrop(Gravity, -1f));
        }

        [Test]
        public void Salto_NoLlegaALaPoseDeCaida()
        {
            // Un salto de 1,2 m aterriza a sqrt(2 g h) = 6,9 m/s, por debajo de la pose de caída (1,5 m: 7,7 m/s).
            ClimberAnimationSignals landed = FallAndLand(1.2f);
            Assert.IsFalse(landed.HardLanding);
            Assert.Less(landed.FallSpeed, Settings.FallingSpeed);
        }

        [Test]
        public void CaidaLarga_PasaALaPoseDeCaida()
        {
            ClimberAnimationSignals signals = Step(ClimberAnimationSignals.Idle, ClimberState.Fall, Vector3.zero);
            signals = Step(signals, ClimberState.Fall, Vector3.down * 8f);
            Assert.IsTrue(signals.Falling);
            signals = Step(signals, ClimberState.Fall, Vector3.down * 2f);
            Assert.IsTrue(signals.Falling, "La pose de caída se queda hasta aterrizar aunque frene.");
            Assert.IsFalse(Step(signals, ClimberState.Walk, Vector3.zero).Falling);
        }

        [TestCase(3f, false)]
        [TestCase(6f, true)]
        public void Aterrizaje_EsDuroDesdeLaAlturaQueHaceDanio(float height, bool hard)
        {
            Assert.AreEqual(hard, FallAndLand(height).HardLanding);
        }

        [Test]
        public void Aterrizaje_LaCaidaSeReiniciaAlDespegar()
        {
            ClimberAnimationSignals landed = FallAndLand(6f);
            Assert.IsTrue(landed.HardLanding);
            ClimberAnimationSignals jump = Step(landed, ClimberState.Fall, Vector3.up * 6f);
            Assert.AreEqual(0f, jump.FallSpeed);
            Assert.IsFalse(jump.HardLanding);
        }

        [Test]
        public void Aterrizaje_SoltarseDeLaParedEsUnDespegue()
        {
            ClimberAnimationSignals landed = FallAndLand(6f);
            ClimberAnimationSignals climbing = Run(landed, ClimberState.Climb, Vector3.zero, 0.5f);
            Assert.AreEqual(0f, Step(climbing, ClimberState.Fall, Vector3.zero).FallSpeed);
        }

        [Test]
        public void Aterrizaje_SinAjustesDeVidaNuncaEsDuro()
        {
            var animation = ScriptableObject.CreateInstance<AnimationTuning>();
            var movement = ScriptableObject.CreateInstance<MovementTuning>();
            try
            {
                ClimberAnimationSettings settings = ClimberAnimationSettings.From(animation, movement, null, null);
                Assert.IsTrue(float.IsPositiveInfinity(settings.HardLandingSpeed));
                Assert.AreEqual(ClimberAnimationSettings.SpeedAfterDrop(movement.gravity, animation.fallingPoseDrop),
                                settings.FallingSpeed, Tolerance);
            }
            finally
            {
                Object.DestroyImmediate(animation);
                Object.DestroyImmediate(movement);
            }
        }

        // Coronar

        [Test]
        public void Coronar_SubirDeGolpeAlDejarDeEscalar()
        {
            ClimberAnimationSignals climbing = Run(ClimberState.Climb, new Vector3(0f, 1f, 0f), 1f);
            ClimberAnimationSignals top = ClimberAnimationRules.Step(climbing, ClimberState.Walk,
                                                                     new Vector3(0f, 1.1f, 0.9f), Dt, Settings,
                                                                     measured: false);
            Assert.IsTrue(top.Mantling);
            Assert.IsTrue(top.Grounded);
            Assert.IsFalse(top.Climbing);
        }

        // Coronar con duración

        static ClimberAnimationSettings Lasting
        {
            get
            {
                ClimberAnimationSettings s = Settings;
                s.MantleSeconds = 0.7f;
                s.StandUpSeconds = 0.5f;
                return s;
            }
        }

        static ClimberAnimationSignals RunLasting(ClimberAnimationSignals signals, ClimberState state, Vector3 velocity,
                                                  float seconds, bool lying = false)
        {
            for (int i = 0; i < Mathf.RoundToInt(seconds / Dt); i++)
                signals = ClimberAnimationRules.Step(signals, state, velocity * Dt, Dt, Lasting, lying: lying);
            return signals;
        }

        [TestCase(false, 0.7f)]
        [TestCase(true, 0.5f)]
        public void Coronar_ElClipVaConElEstado_YTerminaDeErguirse(bool lying, float seconds)
        {
            ClimberAnimationSignals s = RunLasting(Run(ClimberState.Climb, Vector3.zero, 0.5f), ClimberState.Mantle,
                                                   Vector3.up, seconds, lying);
            Assert.AreEqual(lying, s.MantleLying);
            Assert.AreEqual(MantlePath.StateEnd, s.MantlePhase, 0.03f);
            Assert.IsTrue(s.Mantling);
            Assert.IsFalse(s.Grounded || s.Climbing || s.Falling);

            s = RunLasting(s, ClimberState.Walk, Vector3.zero, 0.1f);
            Assert.IsTrue(s.Mantling, "Quieto, el clip acaba.");
            s = RunLasting(s, ClimberState.Rest, Vector3.zero, 0.4f);
            Assert.IsFalse(s.Mantling);
        }

        [Test]
        public void Coronar_UnBordeBajo_EmpiezaConElClipAvanzado()
        {
            const float start = 0.45f;
            ClimberAnimationSignals s = Run(ClimberState.Walk, 3f * Vector3.forward, 0.5f);
            for (int i = 0; i < Mathf.RoundToInt(0.7f * (1f - start) / Dt); i++)
            {
                s = ClimberAnimationRules.Step(s, ClimberState.Mantle, Vector3.up * Dt, Dt, Lasting, vaultStart: start);
                if (i == 0) Assert.AreEqual(MantlePath.StateEnd * start, s.MantlePhase, 0.03f);
            }
            Assert.AreEqual(MantlePath.StateEnd, s.MantlePhase, 0.03f);
        }

        [Test]
        public void Coronar_SiEchaAAndar_ElRestoDelClipSobra()
        {
            ClimberAnimationSignals s = RunLasting(Run(ClimberState.Climb, Vector3.zero, 0.5f), ClimberState.Mantle,
                                                   Vector3.up, 0.7f);
            Assert.IsFalse(RunLasting(s, ClimberState.Walk, 3f * Vector3.forward, 2f * Dt).Mantling);
        }

        [Test]
        public void Coronar_Interrumpido_NoSigueConElClip()
        {
            ClimberAnimationSignals s = RunLasting(Run(ClimberState.Climb, Vector3.zero, 0.5f), ClimberState.Mantle,
                                                   Vector3.up, 0.3f);
            Assert.IsFalse(RunLasting(s, ClimberState.Fall, Vector3.zero, Dt).Mantling);
        }

        [Test]
        public void Coronar_ConDuracion_LaSubidaDeGolpeNoCuenta()
        {
            ClimberAnimationSignals climbing = Run(ClimberState.Climb, Vector3.zero, 0.5f);
            Assert.IsFalse(ClimberAnimationRules.Step(climbing, ClimberState.Walk, Vector3.up, Dt, Lasting,
                                                      measured: false).Mantling);
        }

        [Test]
        public void Coronar_LaSenalDuraSuTiempo()
        {
            ClimberAnimationSignals climbing = Run(ClimberState.Climb, Vector3.zero, 0.5f);
            ClimberAnimationSignals signals = ClimberAnimationRules.Step(climbing, ClimberState.Walk, Vector3.up, Dt,
                                                                         Settings, measured: false);
            signals = Run(signals, ClimberState.Walk, Vector3.zero, MantleSignal - 2f * Dt);
            Assert.IsTrue(signals.Mantling);
            signals = Run(signals, ClimberState.Walk, Vector3.zero, 3f * Dt);
            Assert.IsFalse(signals.Mantling);
        }

        [TestCase(ClimberState.Walk, -0.2f)]
        [TestCase(ClimberState.Walk, 0.3f)]
        [TestCase(ClimberState.Fall, 1.1f)]
        public void Coronar_NoAlPonerseDePieAbajoNiAlCaer(ClimberState next, float rise)
        {
            ClimberAnimationSignals climbing = Run(ClimberState.Climb, Vector3.zero, 0.5f);
            ClimberAnimationSignals signals = ClimberAnimationRules.Step(climbing, next, Vector3.up * rise, Dt,
                                                                         Settings, measured: false);
            Assert.IsFalse(signals.Mantling);
        }

        [Test]
        public void Coronar_NoSiYaEstabaDePie()
        {
            ClimberAnimationSignals walking = Run(ClimberState.Walk, Vector3.zero, 0.5f);
            Assert.IsFalse(Step(walking, ClimberState.Walk, Vector3.up * 60f, measured: false).Mantling);
        }

        // Cuerda (S4 · B5, issue #88)

        [Test]
        public void Cuerda_ColgadoTieneSuPropiaPose()
        {
            ClimberAnimationSignals signals = Run(ClimberState.Hang, new Vector3(2f, -1f, 0f), 0.5f);
            Assert.IsTrue(signals.OnRope);
            Assert.IsFalse(signals.Climbing, "colgado va con el clip de la cuerda, no con el de trepar por la pared");
            Assert.IsFalse(signals.Grounded);
            Assert.IsFalse(signals.Falling, "el vaivén no es caer");
            Assert.AreEqual(0f, signals.ModelForward, Tolerance, "en la cuerda el modelo no se acerca a ninguna pared");
        }

        [Test]
        public void Cuerda_SubeBajaOQuedaQuieto()
        {
            ClimberAnimationSettings settings = Settings;
            settings.RopeClimbRate = 1.5f;
            ClimberAnimationSignals hanging = Run(ClimberState.Hang, Vector3.zero, 0.2f);
            float Rate(int ropeClimb) =>
                ClimberAnimationRules.Step(hanging, ClimberState.Hang, Vector3.zero, Dt, settings, ropeClimb: ropeClimb)
                                     .PlayRate;
            Assert.AreEqual(1.5f, Rate(1), Tolerance, "subiendo, al ritmo del clip");
            Assert.AreEqual(-1.5f, Rate(-1), Tolerance, "bajando, el clip hacia atrás");
            Assert.AreEqual(0f, Rate(0), Tolerance, "colgado quieto, el clip parado");
        }

        [Test]
        public void Cuerda_AlSoltarseLaCaidaSeMideDesdeAhi()
        {
            ClimberAnimationSignals fallen = Run(ClimberState.Fall, Vector3.down * 15f, 0.5f);
            Assert.IsTrue(fallen.HardLanding, "antes de que la cuerda lo pare, ya caía rápido");
            ClimberAnimationSignals hanging = Run(fallen, ClimberState.Hang, Vector3.zero, 0.5f);
            Assert.IsFalse(hanging.HardLanding, "colgado, tocar suelo no es un aterrizaje duro");
            ClimberAnimationSignals released = Step(hanging, ClimberState.Fall, Vector3.zero);
            Assert.AreEqual(0f, released.FallSpeed, Tolerance, "la caída anterior la cortó la cuerda");
            Assert.IsFalse(released.HardLanding);
        }

        // Saltos desde la pared

        static ClimberAnimationSignals StepBody(ClimberAnimationSignals previous, ClimberState state, Vector3 body,
                                                bool measured = true) =>
            ClimberAnimationRules.Step(previous, state, body * Dt, Dt, Settings, measured, bodyVelocity: body);

        [Test]
        public void SaltoEnLaPared_ConservaLaDireccionYSiguePegado()
        {
            ClimberAnimationSignals climbing = Run(ClimberState.Climb, Vector3.zero, 1f);
            ClimberAnimationSignals jump = StepBody(climbing, ClimberState.WallJump, Vector3.zero);
            Assert.IsTrue(jump.WallJumping);
            Assert.AreEqual(Vector2.up, jump.WallJumpDirection, "sin medida todavía, hacia arriba");
            jump = StepBody(jump, ClimberState.WallJump, Vector3.left * 8f);
            jump = StepBody(jump, ClimberState.WallJump, Vector3.zero); // frena al llegar
            Assert.AreEqual(-1f, jump.WallJumpDirection.x, Tolerance);
            Assert.AreEqual(climbing.ModelForward, jump.ModelForward, Tolerance, "el cuerpo no se aparta de la pared");
            Assert.IsFalse(StepBody(jump, ClimberState.Climb, Vector3.zero).WallJumping);
        }

        [TestCase(5f, true)]
        [TestCase(2f, false)]
        public void SaltoHaciaAtras_SeDistingueDeSoltarse(float away, bool expected)
        {
            ClimberAnimationSignals climbing = Run(ClimberState.Climb, Vector3.zero, 0.5f);
            ClimberAnimationSignals signals = StepBody(climbing, ClimberState.Fall, Vector3.zero, measured: false);
            signals = StepBody(signals, ClimberState.Fall, new Vector3(0f, 1f, -away));
            Assert.AreEqual(expected, signals.BackJumping);
            for (int i = 0; i < 30; i++) signals = StepBody(signals, ClimberState.Fall, new Vector3(0f, -1f, -away));
            Assert.IsFalse(signals.BackJumping, "la señal dura un momento y no se repite");
        }

        [Test]
        public void SaltoHaciaAtras_DeEspaldasALaPared_SaleEnElActo()
        {
            ClimberAnimationSignals waiting = Run(ClimberState.Climb, Vector3.zero, 0.5f);
            waiting = ClimberAnimationRules.Step(waiting, ClimberState.Climb, Vector3.zero, Dt, Settings, backCharge: true);
            Assert.IsTrue(waiting.BackCharging);
            ClimberAnimationSignals jump = StepBody(waiting, ClimberState.Fall, Vector3.zero, measured: false);
            Assert.IsTrue(jump.BackJumping);
            Assert.IsFalse(jump.BackCharging);
            Assert.Less(jump.ModelForward, 0f, "la raíz ya mira al otro lado: el modelo no debe saltar de sitio");
            Assert.AreEqual(0f, Run(jump, ClimberState.Fall, Vector3.forward * 6f, 1f).ModelForward, 0.01f);
        }

        [Test]
        public void PrepararElSaltoHaciaAtras_SoloEscalando() =>
            Assert.IsFalse(ClimberAnimationRules.Step(ClimberAnimationSignals.Idle, ClimberState.Walk, Vector3.zero, Dt, Settings,
                                                      backCharge: true).BackCharging);

        [Test]
        public void CaerDeUnBordeHaciaAtras_NoEsUnSaltoDesdeLaPared()
        {
            ClimberAnimationSignals walking = Run(ClimberState.Walk, Vector3.back * 6f, 0.5f);
            Assert.IsFalse(StepBody(walking, ClimberState.Fall, Vector3.back * 6f).BackJumping);
        }

        // Tiempo

        [Test]
        public void SinTiempo_ConservaLoAnterior()
        {
            ClimberAnimationSignals previous = Run(ClimberState.Walk, new Vector3(4.5f, 0f, 0f), 1f);
            ClimberAnimationSignals signals = ClimberAnimationRules.Step(previous, ClimberState.Fall, Vector3.up, 0f,
                                                                         Settings);
            Assert.AreEqual(previous.Speed, signals.Speed);
            Assert.AreEqual(previous.Grounded, signals.Grounded);
            Assert.AreEqual(previous.PlayRate, signals.PlayRate);
        }

        [Test]
        public void SoloLasLlegadasRapidasSonAVecesConUnaMano()
        {
            int count = 0;
            Assert.IsFalse(ClimberAnimationRules.OneHandCatch(3f, 4f, 2, ref count), "llega despacio");
            Assert.AreEqual(0, count, "y no cuenta");
            Assert.IsFalse(ClimberAnimationRules.OneHandCatch(5f, 4f, 2, ref count));
            Assert.IsTrue(ClimberAnimationRules.OneHandCatch(5f, 4f, 2, ref count), "una de cada dos");
            Assert.IsFalse(ClimberAnimationRules.OneHandCatch(5f, 4f, 2, ref count));
            Assert.IsFalse(ClimberAnimationRules.OneHandCatch(9f, 4f, 0, ref count), "0 = nunca");
        }
    }
}
