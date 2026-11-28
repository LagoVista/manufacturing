using System;
using LagoVista.PickAndPlace.Models;
using NUnit.Framework;

namespace LagoVista.PickAndPlace.GCodeTests
{
    public class ComponentRectangleExpectationTests
    {
        [TestCase(2.0,1.25,true)]
        [TestCase(1.25,2.0,true)]
        [TestCase(0.35,1.25,false)]
        [TestCase(2.0,0.65,false)]
        [TestCase(4.0,2.0,false)]
        public void RejectsWrongPackageDimensions(double w,double h,bool accepted)
        {
            var e = new ComponentRectangleExpectation("0805",2,1.25);
            Assert.That(e.TryScore(w,h,0.9,out _),Is.EqualTo(accepted));
        }
        [TestCase(2.9,1.3)]
        [TestCase(4.5,2.6)]
        [TestCase(5,5)]
        public void UsesAssignedDimensionsNot0805(double l,double w)
        {
            var e = new ComponentRectangleExpectation("package",l,w);
            Assert.That(e.TryScore(w,l,0.9,out _),Is.True);
            Assert.That(e.TryScore(w,l,0.2,out _),Is.False);
        }
        [Test]
        public void DeduplicatesNestedEdgesButRejectsDifferentObjects()
        {
            var e = new ComponentRectangleExpectation("0805",2,1.25);
            var a = new ComponentRectangleExpectation.Candidate(0,0,0,2,1.25,0.9);
            var b = new ComponentRectangleExpectation.Candidate(1,0.04,0.01,2.05,1.3,0.9);
            Assert.That(e.Select(new[]{a,b},out var n),Is.EqualTo(0));
            Assert.That(n,Is.EqualTo(2));
            Assert.That(e.Select(new[]{a,new ComponentRectangleExpectation.Candidate(1,0.5,b.Y,b.Width,b.Height,b.Fill)},out _),Is.Null);
            Assert.That(e.Select(new[]{a,new ComponentRectangleExpectation.Candidate(1,b.X,b.Y,2.3,b.Height,b.Fill)},out _),Is.Null);
        }
        [Test]
        public void InvalidPackageCannotSilentlyFallBack()
        {
            Assert.Throws<ArgumentException>(()=>new ComponentRectangleExpectation("bad",0,1));
        }
    }
}
