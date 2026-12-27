using NUnit.Framework;
using System;
using System.IO;

namespace AgOpenGPS.Tests
{
    [TestFixture]
    public class RollLeanTests
    {
        [Test]
        public void ASideSlope_IsCompensatedWithTheWholeHeight_TheRockingWithTheFactor()
        {
            var lean = new CRollLean();
            double t = 0;
            for (; t < 20; t += 0.1) lean.Step(t, 6);
            Assert.That(lean.Compensated(6, 0.8), Is.EqualTo(6).Within(0.01), "the slope leans the tractor from the ground up");
            Assert.That(lean.Compensated(8, 0.8), Is.EqualTo(7.6).Within(0.01), "2 degrees of rocking on top of it");
            Assert.That(lean.Compensated(8, 1), Is.EqualTo(8), "nothing learnt: as it was");
        }

        [Test]
        public void AfterAPause_ItStartsFromTheRollThatIs()
        {
            var lean = new CRollLean();
            for (double t = 0; t < 5; t += 0.1) lean.Step(t, 6);
            lean.Step(30, -4);
            Assert.That(lean.Compensated(-4, 0.8), Is.EqualTo(-4).Within(1e-9));
        }

        [Test]
        public void TheHeightItself_IsNeverScaled()
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            while (dir != null && !Directory.Exists(Path.Combine(dir, "GPS", "Forms"))) dir = Path.GetDirectoryName(dir);
            Assume.That(dir, Is.Not.Null);
            foreach (string f in Directory.GetFiles(Path.Combine(dir, "GPS", "Forms"), "*.cs"))
                Assert.That(File.ReadAllText(f), Does.Not.Contain("AntennaHeight * RollGain"), f);
        }
    }
}
