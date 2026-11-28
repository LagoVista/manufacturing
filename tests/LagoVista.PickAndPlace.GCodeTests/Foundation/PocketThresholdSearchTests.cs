using System.Linq;
using LagoVista.PickAndPlace.Models;
using NUnit.Framework;

namespace LagoVista.PickAndPlace.GCodeTests
{
    public class PocketThresholdSearchTests
    {
        [Test]
        public void TriesPreviousAndKnownManualWithoutChangingOtsu()
        {
            var values = PocketThresholdSearch.Candidates(82,107,108);
            Assert.That(values.Take(3),Is.EqualTo(new[]{108,82,107}));
            Assert.That(values,Does.Contain(57));
        }
        [TestCase(0)]
        [TestCase(255)]
        public void ThresholdsAreBoundedAndUnique(int seed)
        {
            var values = PocketThresholdSearch.Candidates(seed,seed,null);
            Assert.That(values.Count,Is.LessThanOrEqualTo(7));
            Assert.That(values.All(v=>v>=1 && v<=254),Is.True);
            Assert.That(values.Distinct().Count(),Is.EqualTo(values.Count));
        }
    }
}
