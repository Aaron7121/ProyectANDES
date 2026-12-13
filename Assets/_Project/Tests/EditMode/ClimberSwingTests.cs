using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// AR1.3 (issue #58; ADR-009, capa 3): la parte pura de la capa procedural de <see cref="ClimberVisual"/>. El giro
    /// del balanceo lleva la dirección de reposo a la del cuerpo; en braced la inercia separa los pies de la pared sin
    /// meterlos en ella y el resorte los devuelve; en free hang la gravedad cuelga el cuerpo bajo un techo; el giro
    /// brusco de lo que agarra lanza el cuerpo al revés (de lado y sobre sí mismo); sin pared (las piernas) el péndulo
    /// va a los dos lados; braced ↔ free hang entra con la aceleración, se sostiene y sale; moviéndose siempre se ve
    /// el clip de escalar y el de colgar solo aparece quieto un rato; la aceleración del punto de
    /// agarre y la angular salen de tres poses de la base; y la mano se lleva a la superficie por la normal. Los números
    /// se calculan a mano.
    /// </summary>
    public class ClimberSwingTests
    {
        const float Gravity = 20f;

        [Test]
        public void AlAgarrarse_LaCaidaSeparaLosPiesYElImpulsoLateralConservaElSigno()
        {
            var state = ClimberSwingMath.Catch(default, new Vector3(-3f, -6f, 1f), 1f, 0.5f);
            Assert.AreEqual(3f, state.PitchSpeed);
            Assert.AreEqual(-1.5f, state.RollSpeed);
            Assert.AreEqual(0f, ClimberSwingMath.Catch(default, Vector3.zero, 1f, 0.5f).PitchSpeed);
        }

        static ClimberSwingSettings Settings(float freeHangStiffness = 4f, bool wall = true) => new()
        {
            Length = 0.9f,
            Inertia = 1f,
            TurnInertia = 1f,
            BracedStiffness = 120f,
            FreeHangStiffness = freeHangStiffness,
            BracedDamping = 14f,
            FreeHangDamping = 2.5f,
            BracedMaxPitch = 12f * Mathf.Deg2Rad,
            BracedMaxRoll = 10f * Mathf.Deg2Rad,
            FreeHangMaxPitch = 100f * Mathf.Deg2Rad,
            FreeHangMaxRoll = 45f * Mathf.Deg2Rad,
            BracedTwistStiffness = 90f,
            FreeHangTwistStiffness = 10f,
            BracedTwistDamping = 12f,
            FreeHangTwistDamping = 2.5f,
            BracedMaxTwist = 15f * Mathf.Deg2Rad,
            FreeHangMaxTwist = 60f * Mathf.Deg2Rad,
            Wall = wall,
            MaxStep = 1f / 120f,
        };

        static readonly ClimberHangSettings Hang = new()
        {
            EnterAcceleration = 10f,
            ExitAcceleration = 5f,
            HoldSeconds = 0.6f,
            BlendSeconds = 0.25f,
        };

        static ClimberSwingState Run(ClimberSwingState state, Vector3 gravity, Vector3 acceleration, float freeHang,
                                     in ClimberSwingSettings settings, float seconds, float dt = 1f / 60f) =>
            Run(state, gravity, acceleration, Vector3.zero, freeHang, settings, seconds, dt);

        static ClimberSwingState Run(ClimberSwingState state, Vector3 gravity, Vector3 acceleration, Vector3 angular,
                                     float freeHang, in ClimberSwingSettings settings, float seconds,
                                     float dt = 1f / 60f)
        {
            for (float t = 0f; t < seconds; t += dt)
                state = ClimberSwingMath.Step(state, gravity, acceleration, angular, freeHang, settings, dt);
            return state;
        }

        static void AreEqual(Vector3 expected, Vector3 actual, float tolerance = 1e-4f)
        {
            Assert.That(Vector3.Distance(expected, actual), Is.LessThan(tolerance),
                        $"esperado {expected:F4}, obtenido {actual:F4}");
        }

        // Giro

        [TestCase(0f, 0f, 0f)]
        [TestCase(0.4f, 0f, 0f)]
        [TestCase(0f, -0.7f, 0f)]
        [TestCase(1.2f, 0.5f, 0f)]
        [TestCase(0.3f, -0.2f, 0.8f)]
        public void ElGiroLlevaElReposoALaDireccionDelCuerpo(float pitch, float roll, float twist)
        {
            // El giro sobre el eje largo no cambia hacia dónde cuelga el cuerpo.
            var state = new ClimberSwingState { Pitch = pitch, Roll = roll, Twist = twist };
            AreEqual(ClimberSwingMath.Body(pitch, roll), ClimberSwingMath.Rotation(state) * ClimberSwingMath.RestBody);
        }

        [Test]
        public void PitchPositivo_SeparaLosPiesDeLaPared()
        {
            // La pared está en +Z: los pies se van hacia -Z.
            Assert.That(ClimberSwingMath.Body(0.3f, 0f).z, Is.LessThan(0f));
        }

        // Braced

        [Test]
        public void QuietoYEnBraced_NoSeMueve()
        {
            ClimberSwingState state = Run(ClimberSwingState.Rest, Vector3.down * Gravity, Vector3.zero, 0f,
                                          Settings(), 1f);
            Assert.That(state.Pitch, Is.EqualTo(0f).Within(1e-6f));
            Assert.That(state.Roll, Is.EqualTo(0f).Within(1e-6f));
        }

        [Test]
        public void EnBraced_SiLaParedSeAleja_LosPiesSeQuedanAtras()
        {
            // 5 m/s² hacia la pared: el cuerpo siente 5 / 0,9 = 5,56 rad/s² contra un resorte de 120/s²: 0,046 rad.
            ClimberSwingState state = Run(ClimberSwingState.Rest, Vector3.down * Gravity, new Vector3(0f, 0f, 5f), 0f,
                                          Settings(), 2f);
            Assert.That(state.Pitch, Is.EqualTo(0.0462f).Within(0.002f));
        }

        [Test]
        public void EnBraced_LaParedNoDejaMeterLosPies()
        {
            // La pared se echa encima del escalador: el cuerpo iría hacia la pared, y la pared lo impide.
            ClimberSwingState state = Run(ClimberSwingState.Rest, Vector3.down * Gravity, new Vector3(0f, 0f, -30f), 0f,
                                          Settings(), 1f);
            Assert.That(state.Pitch, Is.EqualTo(0f));
            Assert.That(state.PitchSpeed, Is.GreaterThanOrEqualTo(0f));
        }

        [Test]
        public void EnBraced_NoPasaDelTope()
        {
            ClimberSwingState state = Run(ClimberSwingState.Rest, Vector3.down * Gravity, new Vector3(0f, 0f, 60f), 0f,
                                          Settings(), 1f);
            Assert.That(state.Pitch, Is.EqualTo(12f * Mathf.Deg2Rad).Within(1e-5f));
        }

        [Test]
        public void UnaAceleracionDeLado_ApartaLosPiesAlOtroLado()
        {
            // El agarre acelera a la derecha (+X): los pies se quedan a la izquierda (Roll negativo), -3/0,9/120.
            ClimberSwingState state = Run(ClimberSwingState.Rest, Vector3.down * Gravity, new Vector3(3f, 0f, 0f), 0f,
                                          Settings(), 2f);
            Assert.That(state.Roll, Is.EqualTo(-0.0278f).Within(0.002f));
        }

        [Test]
        public void TrasElEmpujon_VuelveALaPoseDelClip()
        {
            ClimberSwingState state = Run(ClimberSwingState.Rest, Vector3.down * Gravity, new Vector3(4f, 0f, 8f), 0f,
                                          Settings(), 0.5f);
            Assume.That(state.Pitch, Is.GreaterThan(0.01f));
            state = Run(state, Vector3.down * Gravity, Vector3.zero, 0f, Settings(), 2f);
            Assert.That(state.Pitch, Is.EqualTo(0f).Within(1e-3f));
            Assert.That(state.Roll, Is.EqualTo(0f).Within(1e-3f));
        }

        // Giro brusco de lo que agarra

        [Test]
        public void SiLaEstructuraSeLadea_ElCuerpoSeVaAlOtroLado()
        {
            // Aceleración angular de 2 rad/s² alrededor de Z (se ladea): el cuerpo gira al revés, -2/120 en braced.
            ClimberSwingState state = Run(ClimberSwingState.Rest, Vector3.down * Gravity, Vector3.zero,
                                          new Vector3(0f, 0f, 2f), 0f, Settings(), 2f);
            Assert.That(state.Roll, Is.EqualTo(-2f / 120f).Within(0.002f));
        }

        [Test]
        public void SiLaEstructuraGira_ElCuerpoGiraSobreSiMismoAlReves()
        {
            // 5 rad/s² alrededor de Y en free hang: -5/10 = -0,5 rad, dentro del tope de 60°.
            ClimberSwingState state = Run(ClimberSwingState.Rest, Vector3.down * Gravity, Vector3.zero,
                                          new Vector3(0f, 5f, 0f), 1f, Settings(), 10f);
            Assert.That(state.Twist, Is.EqualTo(-0.5f).Within(0.01f));
        }

        [Test]
        public void ElGiroSeExageraConLaInerciaDelGiro()
        {
            ClimberSwingSettings normal = Settings(), exaggerated = Settings();
            exaggerated.TurnInertia = 2f;
            var turn = new Vector3(0f, 0f, 2f);
            ClimberSwingState a = Run(ClimberSwingState.Rest, Vector3.down * Gravity, Vector3.zero, turn, 0f, normal, 2f);
            ClimberSwingState b = Run(ClimberSwingState.Rest, Vector3.down * Gravity, Vector3.zero, turn, 0f,
                                      exaggerated, 2f);
            Assert.That(b.Roll, Is.EqualTo(2f * a.Roll).Within(0.001f));
        }

        [Test]
        public void SinPared_ElPenduloVaALosDosLados()
        {
            // Las piernas: el agarre acelera alejándose (-Z) y las piernas se van hacia la pared (Pitch negativo).
            ClimberSwingState state = Run(ClimberSwingState.Rest, Vector3.down * Gravity, new Vector3(0f, 0f, -5f), 0f,
                                          Settings(wall: false), 2f);
            Assert.That(state.Pitch, Is.EqualTo(-0.0462f).Within(0.002f));
        }

        // Free hang

        [Test]
        public void EnFreeHang_BajoUnTecho_ElCuerpoCuelgaRecto()
        {
            // Techo: la pared está arriba (+Z de la raíz), así que la gravedad apunta a -Z. Sin resorte, a 90°.
            ClimberSwingState state = Run(ClimberSwingState.Rest, new Vector3(0f, 0f, -Gravity), Vector3.zero, 1f,
                                          Settings(freeHangStiffness: 0f), 10f);
            Assert.That(state.Pitch, Is.EqualTo(Mathf.PI / 2f).Within(0.01f));
        }

        [Test]
        public void EnFreeHang_EnUnaParedVertical_SigueEnReposo()
        {
            ClimberSwingState state = Run(ClimberSwingState.Rest, Vector3.down * Gravity, Vector3.zero, 1f, Settings(),
                                          2f);
            Assert.That(state.Pitch, Is.EqualTo(0f).Within(1e-6f));
        }

        [Test]
        public void EnFreeHang_OscilaMasQueEnBraced()
        {
            Vector3 push = new(0f, 0f, 8f);
            ClimberSwingState braced = Run(ClimberSwingState.Rest, Vector3.down * Gravity, push, 0f, Settings(), 0.3f);
            ClimberSwingState free = Run(ClimberSwingState.Rest, Vector3.down * Gravity, push, 1f, Settings(), 0.3f);
            Assert.That(free.Pitch, Is.GreaterThan(braced.Pitch));
        }

        [Test]
        public void AlSoltarse_ElBalanceoVuelveACeroSinSalto()
        {
            var state = new ClimberSwingState { Pitch = 0.5f, Roll = -0.2f, PitchSpeed = 3f };
            state = ClimberSwingMath.Relax(state, 0.2f, 0.2f);
            Assert.That(state.Pitch, Is.EqualTo(0.5f * Mathf.Exp(-1f)).Within(1e-5f));
            Assert.That(state.Roll, Is.EqualTo(-0.2f * Mathf.Exp(-1f)).Within(1e-5f));
            Assert.That(state.PitchSpeed, Is.EqualTo(0f));
        }

        // Braced ↔ free hang

        [Test]
        public void UnaAceleracionFuerte_SueltaLosPies_YLosSostieneHastaQueSeCalma()
        {
            const float dt = 0.1f;
            ClimberHangState state = ClimberSwingMath.StepHang(default, 12f, true, false, Hang, dt);
            Assert.That(state.FreeHang, Is.True);
            Assert.That(state.Blend, Is.EqualTo(0.4f).Within(1e-5f));

            // Entre la salida y la entrada sigue colgado y el tiempo no corre.
            for (int i = 0; i < 10; i++) state = ClimberSwingMath.StepHang(state, 7f, true, false, Hang, dt);
            Assert.That(state.FreeHang, Is.True);
            Assert.That(state.Hold, Is.EqualTo(0.6f).Within(1e-5f));

            // Ya en calma: 0,6 s más y vuelve a braced.
            for (int i = 0; i < 5; i++) state = ClimberSwingMath.StepHang(state, 2f, true, false, Hang, dt);
            Assert.That(state.FreeHang, Is.True);
            for (int i = 0; i < 2; i++) state = ClimberSwingMath.StepHang(state, 2f, true, false, Hang, dt);
            Assert.That(state.FreeHang, Is.False);
        }

        [Test]
        public void PorDebajoDeLaEntrada_SigueEnBraced()
        {
            ClimberHangState state = ClimberSwingMath.StepHang(default, 9f, true, false, Hang, 0.1f);
            Assert.That(state.FreeHang, Is.False);
            Assert.That(state.Blend, Is.EqualTo(0f));
        }

        [Test]
        public void SinParedBajoLosPies_OBajoUnTecho_CuelgaEnFreeHang()
        {
            Assert.That(ClimberSwingMath.StepHang(default, 0f, false, false, Hang, 0.1f).FreeHang, Is.True);
            Assert.That(ClimberSwingMath.StepHang(default, 0f, true, true, Hang, 0.1f).FreeHang, Is.True);
        }

        [Test]
        public void LaMezclaVaPocoAPoco()
        {
            ClimberHangState state = default;
            state = ClimberSwingMath.StepHang(state, 0f, false, false, Hang, 0.1f);
            Assert.That(state.Blend, Is.EqualTo(0.4f).Within(1e-5f));
            state = ClimberSwingMath.StepHang(state, 0f, false, false, Hang, 0.2f);
            Assert.That(state.Blend, Is.EqualTo(1f));
            state = ClimberSwingMath.StepHang(state, 0f, true, false, Hang, 0.1f);
            Assert.That(state.Blend, Is.EqualTo(0.6f).Within(1e-5f));
        }

        // Clip de colgar: moviéndose siempre escalar; quieto un rato, colgar

        static readonly ClimberHangPoseSettings Pose = new()
        {
            MoveSpeed = 0.15f,
            StillSeconds = 0.35f,
            BlendInSeconds = 0.3f,
            BlendOutSeconds = 0.1f,
        };

        static ClimberHangPoseState RunPose(ClimberHangPoseState state, float allowed, float speed, int frames,
                                            float dt = 0.1f)
        {
            for (int i = 0; i < frames; i++) state = ClimberSwingMath.StepHangPose(state, allowed, speed, Pose, dt);
            return state;
        }

        [Test]
        public void Moviendose_SiempreLaEscalada()
        {
            ClimberHangPoseState state = RunPose(default, 1f, 0.5f, 20);
            Assert.That(state.Weight, Is.EqualTo(0f));
        }

        [Test]
        public void AlPararse_EsperaAntesDeColgar()
        {
            // 0,3 s quieto: aún no llega a 0,35 s, sigue la escalada.
            ClimberHangPoseState state = RunPose(default, 1f, 0f, 3);
            Assert.That(state.Weight, Is.EqualTo(0f));
            // En el cuarto frame pasa de 0,35 s y empieza la mezcla: 0,1 / 0,3 por frame.
            state = RunPose(state, 1f, 0f, 1);
            Assert.That(state.Weight, Is.EqualTo(1f / 3f).Within(1e-4f));
            state = RunPose(state, 1f, 0f, 2);
            Assert.That(state.Weight, Is.EqualTo(1f).Within(1e-4f));
        }

        [Test]
        public void AlVolverAMoverse_VuelveALaEscaladaEnseguida()
        {
            // La salida dura 0,1 s: en un frame de 0,1 s ya está en el clip de escalar.
            ClimberHangPoseState state = RunPose(default, 1f, 0f, 10);
            Assume.That(state.Weight, Is.EqualTo(1f));
            state = RunPose(state, 1f, 0.5f, 1);
            Assert.That(state.StillTime, Is.EqualTo(0f));
            Assert.That(state.Weight, Is.EqualTo(0f).Within(1e-4f));
        }

        [Test]
        public void ConSoloPiesSueltos_ColgarSigueLaMezclaDeFreeHang()
        {
            // hangOnlyWithFeetFree: lo permitido es la mezcla de free hang (aquí, a medias).
            ClimberHangPoseState state = RunPose(default, 0.5f, 0f, 20);
            Assert.That(state.Weight, Is.EqualTo(0.5f).Within(1e-4f));
        }

        [Test]
        public void SinEscalar_NoCuelga()
        {
            ClimberHangPoseState state = RunPose(default, 0f, 0f, 20);
            Assert.That(state.Weight, Is.EqualTo(0f));
        }

        [Test]
        public void UnParonCorto_NoLlegaAColgar()
        {
            // Quieto 0,3 s, se mueve un frame y vuelve a pararse: el tiempo quieto empieza de nuevo.
            ClimberHangPoseState state = RunPose(default, 1f, 0f, 3);
            state = RunPose(state, 1f, 0.5f, 1);
            state = RunPose(state, 1f, 0f, 3);
            Assert.That(state.Weight, Is.EqualTo(0f));
        }

        // Aceleración del punto de agarre

        [Test]
        public void LaBaseQueAceleraEnLinea_DaSuAceleracion()
        {
            // x = ½·a·t² en t = 0, 0,1 y 0,2 s.
            var a = new Vector3(3f, -1f, 2f);
            Matrix4x4 older = Matrix4x4.Translate(Vector3.zero);
            Matrix4x4 previous = Matrix4x4.Translate(0.5f * a * 0.01f);
            Matrix4x4 current = Matrix4x4.Translate(0.5f * a * 0.04f);
            AreEqual(a, ClimberSwingMath.PointAcceleration(new Vector3(1f, 2f, 3f), current, previous, older, 0.1f,
                                                           0.1f), 1e-3f);
        }

        [Test]
        public void LaBaseAVelocidadConstante_NoAcelera()
        {
            var v = new Vector3(2f, 0f, -1f);
            AreEqual(Vector3.zero, ClimberSwingMath.PointAcceleration(
                         Vector3.one, Matrix4x4.Translate(v * 0.2f), Matrix4x4.Translate(v * 0.1f),
                         Matrix4x4.identity, 0.1f, 0.1f), 1e-4f);
        }

        [Test]
        public void LaBaseQueGira_DaLaCentripetaHaciaElEje()
        {
            // 2 rad/s alrededor de Y, punto a 1,5 m: ω²·r = 6 m/s² hacia el eje.
            const float omega = 2f, dt = 1f / 60f;
            var local = new Vector3(1.5f, 0f, 0f);
            Matrix4x4 At(int frame) => Matrix4x4.Rotate(Quaternion.Euler(0f, omega * dt * frame * Mathf.Rad2Deg, 0f));
            Vector3 a = ClimberSwingMath.PointAcceleration(local, At(2), At(1), At(0), dt, dt);
            Vector3 point = At(2).MultiplyPoint3x4(local);
            Assert.That(a.magnitude, Is.EqualTo(6f).Within(0.06f));
            Assert.That(Vector3.Dot(a.normalized, -point.normalized), Is.GreaterThan(0.99f));
        }

        [Test]
        public void LaVelocidadAngularSaleDelGiroEntreDosOrientaciones()
        {
            Quaternion from = Quaternion.Euler(10f, 20f, 0f);
            Quaternion to = Quaternion.AngleAxis(6f, Vector3.forward) * from;
            Vector3 omega = ClimberSwingMath.AngularVelocity(from, to, 0.1f);
            AreEqual(new Vector3(0f, 0f, 6f * Mathf.Deg2Rad / 0.1f), omega, 1e-3f);
        }

        [Test]
        public void LaBaseQueEmpiezaAGirar_DaSuAceleracionAngular()
        {
            // Quieta, luego 1 rad/s alrededor de X: (1 - 0) / 0,1 = 10 rad/s².
            Quaternion older = Quaternion.identity, previous = Quaternion.identity;
            Quaternion current = Quaternion.AngleAxis(0.1f * Mathf.Rad2Deg, Vector3.right);
            AreEqual(new Vector3(10f, 0f, 0f),
                     ClimberSwingMath.AngularAcceleration(current, previous, older, 0.1f, 0.1f), 1e-2f);
        }

        // IK

        [Test]
        public void LaManoSeLlevaALaSuperficiePorLaNormal()
        {
            // Pared en z = 0,3 mirando al escalador (-Z); la mano del clip la atraviesa hasta z = 0,5.
            Vector3 onWall = ClimberSwingMath.OntoSurface(new Vector3(0.2f, 1f, 0.5f), new Vector3(0f, 0f, 0.3f),
                                                          Vector3.back, 0.04f);
            AreEqual(new Vector3(0.2f, 1f, 0.26f), onWall);
        }

        [Test]
        public void ElAjustePasaLosGradosARadianes_YLaSalidaNoSuperaLaEntrada()
        {
            var tuning = ScriptableObject.CreateInstance<ClimberVisualTuning>();
            try
            {
                tuning.freeHangExitAcceleration = 50f;
                Assert.That(tuning.Swing.BracedMaxPitch, Is.EqualTo(tuning.bracedMaxPitch * Mathf.Deg2Rad));
                Assert.That(tuning.Hang.ExitAcceleration, Is.EqualTo(tuning.freeHangEnterAcceleration));
            }
            finally
            {
                Object.DestroyImmediate(tuning);
            }
        }
    }
}
