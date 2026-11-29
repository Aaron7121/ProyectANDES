using System.Collections.Generic;
using ANDES.Colossus;
using ANDES.Encounter;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// S4 · B1 (issue #82): puntos débiles en red (ADR-021). Las reglas del D1 para cargar un punto (GDD 4.4 y 4.6) y lo
    /// que decide el anfitrión: quién carga cada punto, cuándo se completa, qué la corta y cuándo se apaga el punto
    /// activo. La ventana de sincronía como victoria y el enganche son del B2 (issue #83). Los puntos por defecto se
    /// comprueban sobre el prefab real del coloso.
    /// </summary>
    public class WeakPointTests
    {
        const float Charge = 2f;
        const float Window = 3f;
        const float Radius = 1.5f;
        const ulong Ana = 1, Beto = 2;

        static WeakPointBlock Allow(ulong climber, int point) => WeakPointBlock.None;

        static WeakPointBlock Rules(ColossusPhase phase = ColossusPhase.Chaos,
                                    ColossusShakeStage shake = ColossusShakeStage.None, bool incapacitated = false,
                                    bool gripping = true, bool onPart = true, float distance = 1f) =>
            WeakPointRules.Check(phase, shake, incapacitated, gripping, onPart, distance, Radius);

        static void Tick(WeakPointHost host, double now, bool chaos = true) =>
            host.Tick(now, chaos, Charge, Window, Allow);

        // -------------------------------------------------------------------------------------------------------------
        // Reglas

        [Test]
        public void Rules_AllowGrippingTheRightPartInChaosWithinTheRadius()
        {
            Assert.That(Rules(), Is.EqualTo(WeakPointBlock.None));
        }

        [Test]
        public void Rules_RadiusEdgeCounts()
        {
            Assert.That(Rules(distance: Radius), Is.EqualTo(WeakPointBlock.None));
            Assert.That(Rules(distance: Radius + 0.001f), Is.EqualTo(WeakPointBlock.TooFar));
            Assert.That(Rules(distance: float.NaN), Is.EqualTo(WeakPointBlock.TooFar));
        }

        [Test]
        public void Rules_OnlyInChaos([Values(ColossusPhase.Rest, ColossusPhase.Calm, ColossusPhase.Awaken,
                                              ColossusPhase.Resolution, ColossusPhase.Walk)] ColossusPhase phase)
        {
            Assert.That(Rules(phase), Is.EqualTo(WeakPointBlock.NotChaos));
        }

        [Test]
        public void Rules_TheShakeCutsButItsWarningAndRecoveryDoNot()
        {
            Assert.That(Rules(shake: ColossusShakeStage.Shake), Is.EqualTo(WeakPointBlock.Shake));
            Assert.That(Rules(shake: ColossusShakeStage.Telegraph), Is.EqualTo(WeakPointBlock.None));
            Assert.That(Rules(shake: ColossusShakeStage.Recovery), Is.EqualTo(WeakPointBlock.None));
        }

        [Test]
        public void Rules_NeedAGripOnThePointsPart()
        {
            Assert.That(Rules(gripping: false, onPart: false), Is.EqualTo(WeakPointBlock.NotGripping));
            Assert.That(Rules(onPart: false), Is.EqualTo(WeakPointBlock.OtherPart));
        }

        [Test]
        public void Rules_IncapacitatedComesFirst()
        {
            Assert.That(Rules(ColossusPhase.Calm, ColossusShakeStage.Shake, incapacitated: true, gripping: false),
                Is.EqualTo(WeakPointBlock.Incapacitated));
        }

        [Test]
        public void Rules_EveryBlockHasText([Values] WeakPointBlock block)
        {
            Assert.That(WeakPointRules.Describe(block), Is.Not.Empty.And.Not.EqualTo(block.ToString()));
        }

        // -------------------------------------------------------------------------------------------------------------
        // Anfitrión

        [Test]
        public void Host_ChargeCompletesAtTheExactTime()
        {
            var host = new WeakPointHost(3);
            host.Request(Ana, 1);
            Tick(host, 10.0);
            Assert.That(host[1].Stage, Is.EqualTo(WeakPointStage.Charging));
            Assert.That(host[1].Climber, Is.EqualTo(Ana));
            Assert.That(host[1].Since, Is.EqualTo(10.0));

            Tick(host, 11.999);
            Assert.That(host[1].Stage, Is.EqualTo(WeakPointStage.Charging));

            // El frame que lo ve llega tarde; el punto queda activo desde los 2 s exactos.
            Tick(host, 12.5);
            Assert.That(host[1].Stage, Is.EqualTo(WeakPointStage.Active));
            Assert.That(host[1].Since, Is.EqualTo(12.0));
            Assert.That(host[1].Until, Is.EqualTo(15.0));
            Assert.That(host.RequestCount, Is.Zero, "completada, la petición se retira");
        }

        [Test]
        public void Host_ActivePointTurnsOffAtTheEndOfItsWindow()
        {
            var host = new WeakPointHost(1);
            host.Request(Ana, 0);
            Tick(host, 0.0);
            Tick(host, 2.0);
            Tick(host, 4.999);
            Assert.That(host[0].Stage, Is.EqualTo(WeakPointStage.Active));
            Tick(host, 5.0);
            Assert.That(host[0].Stage, Is.EqualTo(WeakPointStage.Idle));
        }

        [Test]
        public void Host_ReleasingCutsTheCharge()
        {
            var host = new WeakPointHost(1);
            host.Request(Ana, 0);
            Tick(host, 0.0);
            host.Release(Ana);
            Tick(host, 1.0);
            Assert.That(host[0].Stage, Is.EqualTo(WeakPointStage.Idle));
            Assert.That(host.WasCut(0), Is.True);
            Assert.That(host.CutReason(0), Is.EqualTo(WeakPointBlock.None), "nadie la cortó: dejó de pedirla");
        }

        [Test]
        public void Host_BrokenRuleCutsTheChargeAndItDoesNotRestartAlone()
        {
            var host = new WeakPointHost(1);
            WeakPointBlock rule = WeakPointBlock.None;
            host.Request(Ana, 0);
            host.Tick(0.0, true, Charge, Window, (_, _) => rule);

            rule = WeakPointBlock.Shake;
            host.Tick(1.0, true, Charge, Window, (_, _) => rule);
            Assert.That(host[0].Stage, Is.EqualTo(WeakPointStage.Idle));
            Assert.That(host.WasCut(0), Is.True);
            Assert.That(host.CutReason(0), Is.EqualTo(WeakPointBlock.Shake));
            Assert.That(host.RequestCount, Is.Zero);

            rule = WeakPointBlock.None;
            host.Tick(1.5, true, Charge, Window, (_, _) => rule);
            Assert.That(host[0].Stage, Is.EqualTo(WeakPointStage.Idle), "hay que volver a pedirlo");
        }

        [Test]
        public void Host_PendingRequestStartsWhenTheRulesAllowIt()
        {
            var host = new WeakPointHost(1);
            WeakPointBlock rule = WeakPointBlock.TooFar;
            host.Request(Ana, 0);
            host.Tick(0.0, true, Charge, Window, (_, _) => rule);
            Assert.That(host[0].Stage, Is.EqualTo(WeakPointStage.Idle));
            Assert.That(host.WasCut(0), Is.False);
            Assert.That(host.RequestCount, Is.EqualTo(1), "espera; el cliente la retira si tarda");

            rule = WeakPointBlock.None;
            host.Tick(0.3, true, Charge, Window, (_, _) => rule);
            Assert.That(host[0].Stage, Is.EqualTo(WeakPointStage.Charging));
            Assert.That(host[0].Since, Is.EqualTo(0.3));
        }

        [Test]
        public void Host_OnlyOneClimberChargesAPoint()
        {
            var host = new WeakPointHost(1);
            host.Request(Ana, 0);
            host.Request(Beto, 0);
            Tick(host, 0.0);
            Tick(host, 1.0);
            Assert.That(host[0].Climber, Is.EqualTo(Ana), "el primero que lo pidió");

            host.Release(Ana);
            Tick(host, 1.5); // se corta la de Ana y empieza la de Beto
            Assert.That(host[0].Stage, Is.EqualTo(WeakPointStage.Charging));
            Assert.That(host[0].Climber, Is.EqualTo(Beto));
            Assert.That(host[0].Since, Is.EqualTo(1.5));
        }

        [Test]
        public void Host_AnActivePointCannotBeChargedAgain()
        {
            var host = new WeakPointHost(1);
            host.Request(Ana, 0);
            Tick(host, 0.0);
            Tick(host, 2.0);
            host.Request(Beto, 0);
            Tick(host, 3.0);
            Assert.That(host[0].Stage, Is.EqualTo(WeakPointStage.Active));
            Assert.That(host[0].Climber, Is.EqualTo(Ana));
        }

        [Test]
        public void Host_AskingForAnotherPointCutsTheFirst()
        {
            var host = new WeakPointHost(2);
            host.Request(Ana, 0);
            Tick(host, 0.0);
            host.Request(Ana, 1);
            Tick(host, 0.5);
            Assert.That(host[0].Stage, Is.EqualTo(WeakPointStage.Idle));
            Assert.That(host.WasCut(0), Is.True);
            Assert.That(host[1].Stage, Is.EqualTo(WeakPointStage.Charging));
            Assert.That(host[1].Since, Is.EqualTo(0.5));
            Assert.That(host.RequestCount, Is.EqualTo(1));
        }

        [Test]
        public void Host_AskingAgainForTheSamePointKeepsTheCharge()
        {
            var host = new WeakPointHost(1);
            host.Request(Ana, 0);
            Tick(host, 0.0);
            host.Request(Ana, 0);
            Tick(host, 1.0);
            Assert.That(host[0].Since, Is.EqualTo(0.0));
        }

        [Test]
        public void Host_TwoClimbersChargeTwoPointsAtOnce()
        {
            var host = new WeakPointHost(3);
            host.Request(Ana, 0);
            Tick(host, 0.0);
            host.Request(Beto, 2);
            Tick(host, 0.4);
            Tick(host, 2.5);
            Assert.That(host[0].Stage, Is.EqualTo(WeakPointStage.Active));
            Assert.That(host[0].Since, Is.EqualTo(2.0));
            Assert.That(host[2].Stage, Is.EqualTo(WeakPointStage.Active));
            Assert.That(host[2].Since, Is.EqualTo(2.4).Within(1e-9));
            Assert.That(host[1].Stage, Is.EqualTo(WeakPointStage.Idle));
        }

        [Test]
        public void Host_LeavingChaosResetsEverything()
        {
            var host = new WeakPointHost(2);
            host.Request(Ana, 0);
            Tick(host, 0.0);
            Tick(host, 2.0);
            host.Request(Beto, 1);
            Tick(host, 2.5);

            bool changed = host.Tick(3.0, false, Charge, Window, Allow);
            Assert.That(changed, Is.True);
            Assert.That(host[0].Stage, Is.EqualTo(WeakPointStage.Idle));
            Assert.That(host[1].Stage, Is.EqualTo(WeakPointStage.Idle));
            Assert.That(host.WasCut(1), Is.True);
            Assert.That(host.CutReason(1), Is.EqualTo(WeakPointBlock.NotChaos));
            Assert.That(host.RequestCount, Is.Zero);
            Assert.That(host.Tick(3.1, false, Charge, Window, Allow), Is.False, "nada más que cambiar");
        }

        [Test]
        public void Host_IgnoresPointsThatDoNotExist()
        {
            var host = new WeakPointHost(3);
            host.Request(Ana, 3);
            host.Request(Ana, -1);
            Assert.That(host.RequestCount, Is.Zero);
        }

        [Test]
        public void Host_ValidatesEachClimberForEachPoint()
        {
            var host = new WeakPointHost(2);
            var asked = new List<(ulong, int)>();
            host.Request(Ana, 1);
            host.Tick(0.0, true, Charge, Window, (c, p) =>
            {
                asked.Add((c, p));
                return WeakPointBlock.None;
            });
            Assert.That(asked, Is.EqualTo(new List<(ulong, int)> { (Ana, 1) }));
        }

        // -------------------------------------------------------------------------------------------------------------
        // Estado

        [Test]
        public void State_ProgressAndRemainingFollowTheServerClock()
        {
            WeakPointState charging = WeakPointState.Charging(Ana, 10.0, Charge);
            Assert.That(charging.Progress(11.0), Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(charging.Remaining(11.5), Is.EqualTo(0.5).Within(1e-9));
            Assert.That(charging.Progress(9.0), Is.Zero, "con la hora un poco atrás no sale negativo");
            Assert.That(charging.Progress(20.0), Is.EqualTo(1f));
            Assert.That(default(WeakPointState).Progress(5.0), Is.Zero);
            Assert.That(default(WeakPointState).Remaining(5.0), Is.Zero);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Puntos del coloso de prueba

        [Test]
        public void DefaultPoints_AreThreeWithDistinctShapesOnDistinctBones()
        {
            WeakPointDefinition[] points = EncounterTuning.DefaultPoints();
            Assert.That(points, Has.Length.EqualTo(3));
            Assert.That(new[] { points[0].bone, points[1].bone, points[2].bone }, Is.Unique);
            Assert.That(new[] { points[0].shape, points[1].shape, points[2].shape }, Is.Unique,
                "se distinguen por forma, no solo por color (GDD 8)");
            foreach (WeakPointDefinition point in points)
                Assert.That(point.name, Is.Not.Empty);
        }

        [Test]
        public void DefaultPoints_SitOnTheSurfaceOfTheirBonesInThePrefab()
        {
            ColossusWalkTests.WithColossus((body, _) =>
            {
                foreach (WeakPointDefinition point in EncounterTuning.DefaultPoints())
                {
                    Transform bone = body.Bone(point.bone);
                    Assert.That(bone, Is.Not.Null, point.name);
                    Transform shape = bone.Find("Forma");
                    Assert.That(shape, Is.Not.Null, $"{point.name}: {bone.name} sin Forma");
                    var box = shape.GetComponent<BoxCollider>();
                    Assert.That(box, Is.Not.Null, point.name);

                    // En el espacio de la caja: fuera como mucho 1 cm, y a menos de 1 cm de alguna cara.
                    Vector3 world = bone.TransformPoint(point.center);
                    Vector3 local = shape.InverseTransformPoint(world) - box.center;
                    Vector3 half = box.size * 0.5f;
                    var clamped = new Vector3(Mathf.Clamp(local.x, -half.x, half.x),
                        Mathf.Clamp(local.y, -half.y, half.y), Mathf.Clamp(local.z, -half.z, half.z));
                    float outside = Vector3.Distance(shape.TransformPoint(clamped + box.center), world);
                    Assert.That(outside, Is.LessThan(0.01f), $"{point.name}: fuera de su Forma");

                    Vector3 scale = shape.lossyScale;
                    float depth = Mathf.Min((half.x - Mathf.Abs(clamped.x)) * Mathf.Abs(scale.x),
                        Mathf.Min((half.y - Mathf.Abs(clamped.y)) * Mathf.Abs(scale.y),
                            (half.z - Mathf.Abs(clamped.z)) * Mathf.Abs(scale.z)));
                    Assert.That(depth, Is.LessThan(0.01f), $"{point.name}: dentro de su Forma, no en una cara");
                }
            });
        }
    }
}
