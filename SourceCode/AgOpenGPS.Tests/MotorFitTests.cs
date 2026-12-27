using NUnit.Framework;
using System;

namespace AgOpenGPS.Tests
{
    /// <summary>The steering motor measured from the angles sent and the wheels read (CSteerDynamics.FitMotor).</summary>
    [TestFixture]
    public class MotorFitTests
    {
        // the angles sent at 10 Hz (or slower), the motor worked out in steps of 10 ms
        private static CSteerDynamics Drive(double deadS, double answerPerS, double degS, Func<double, double> asked, double seconds = 120, double fixS = 0.1, double jitterDeg = 0)
        {
            var gear = new CSteerDynamics();
            var rnd = new Random(3);
            double wheel = 0, sent = double.NaN;
            int per = (int)Math.Round(fixS / 0.01), late = (int)Math.Round(deadS / 0.01);
            var way = new System.Collections.Generic.List<double>();
            for (int i = 0; i < seconds / 0.01; i++)
            {
                if (i % per == 0)
                {
                    double t = i * 0.01;
                    // (as FormGPS does it: the wheels read now, with the angle that was sent a fix ago)
                    if (!double.IsNaN(sent)) gear.AddSample(t, sent, wheel + (rnd.NextDouble() - 0.5) * jitterDeg, true);
                    sent = asked(t);
                }
                way.Add(sent);
                double go = ((i >= late ? way[i - late] : 0) - wheel) * answerPerS;
                wheel += Math.Max(-degS, Math.Min(degS, go)) * 0.01;
            }
            gear.Analyze();
            return gear;
        }

        private static double Small(double t) => 3 * Math.Sin(t * 1.3) + 2 * Math.Sin(t * 0.41);

        [TestCase(0.15, 3), TestCase(0.25, 1.7), TestCase(0.33, 1.7), TestCase(0.35, 4)]
        public void ASlowSteering_AtItsTopSpeedAllTheWay_ShowsItsDeadTime(double deadS, double answer)
        {
            CSteerDynamics gear = Drive(deadS, answer, 7, t => ((int)(t / 6) % 2 == 0 ? 20 : -20) + Math.Sin(2 * t), jitterDeg: 0.1);
            Assert.That(gear.MotorDeadS, Is.EqualTo(deadS).Within(0.06));
            Assert.That(gear.MotorAnswerPerS, Is.EqualTo(answer).Within(answer * 0.4));
        }

        [TestCase(0.1, 5.5, 30)]
        [TestCase(0.2, 2.3, 14)]
        [TestCase(0.3, 3, 20)]
        public void AnOrdinaryMotor_ComesOutAsItIs(double deadS, double answer, double degS)
        {
            CSteerDynamics gear = Drive(deadS, answer, degS, Small, jitterDeg: 0.1);
            Assert.That(gear.MotorDeadS, Is.EqualTo(deadS).Within(0.06));
            Assert.That(gear.MotorAnswerPerS, Is.EqualTo(answer).Within(answer * 0.4));
        }

        /// <summary>A quick motor asked only slowly keeps up, so its speed is not measured; taken for a slow one it stayed that for good.</summary>
        [Test]
        public void AQuickMotorNeverAtItsLimit_IsPlannedFasterThanSeen()
        {
            var memory = new CGearMemory();
            Assert.That(memory.SupposedDegS(10), Is.EqualTo(10));
            CSteerDynamics gear = Drive(0.1, 8, 45, t => 10 * Math.Abs(t % 4 - 2) - 10);   // 10 deg/s to and fro
            Assert.That(gear.MaxRateDegS, Is.NaN);
            memory.Take(gear);
            Assert.That(memory.SlowerDegS, Is.NaN);
            Assert.That(memory.SupposedDegS(10), Is.EqualTo(15).Within(1.5));
            memory.Load(0, 0, 0);
            Assert.That(memory.SupposedDegS(10), Is.EqualTo(10), "another vehicle");
        }

        [Test]
        public void AReceiverOf5Hz_IsNoReasonNotToMeasure()
        {
            CSteerDynamics gear = Drive(0.2, 2.3, 14, Small, fixS: 0.2);
            Assert.That(gear.Ready, Is.True);
            Assert.That(gear.MotorDeadS, Is.EqualTo(0.2).Within(0.1));
        }

        [Test]
        public void WheelsThatDoNotFollow_AreNoMotor()
        {
            var gear = new CSteerDynamics();
            for (int i = 0; i < 1500; i++) gear.AddSample(i * 0.1, Small(i * 0.1), 0, true);
            gear.Analyze();
            Assert.That(gear.MotorAnswerPerS, Is.NaN);
            var motor = new CMotorMemory();
            motor.Take(gear);
            Assert.That(motor.Known, Is.False);
        }

        [Test]
        public void TheStepEveryPlanAdds_IsNotCountedTwice()
        {
            CSteerDynamics gear = Drive(0.3, 3, 20, Small);
            var motor = new CMotorMemory();
            motor.Take(gear);
            Assert.That(motor.DelayS, Is.EqualTo(gear.MotorDeadS - CSteerDynamics.StepS).Within(1e-9));
            Assert.That(motor.LqrSteps, Is.EqualTo(3));
        }
    }
}
