using LagoVista.Client.Core;
using LagoVista.Core.Models;
using LagoVista.Core.Models.Drawing;
using LagoVista.Core.Validation;
using LagoVista.Manufacturing.Models;
using LagoVista.PickAndPlace.Interfaces;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Machine;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Vision;
using LagoVista.PickAndPlace.ViewModels.PickAndPlace;
using Moq;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using LagoVista.PickAndPlace.Models;
using System.Threading.Tasks;

namespace LagoVista.PickAndPlace.GCodeTests.Foundation
{
    [TestFixture]
    public class ManualPartManipulationTests
    {
        private sealed class TestFeeder : FeederViewModel
        {
            public TestFeeder(IMachineRepo repo, IVacuumViewModel vacuum)
                : base(repo, Mock.Of<IRestClient>(), Mock.Of<ILocatorViewModel>(), Utilities(), vacuum) { }

            private static IMachineUtilitiesViewModel Utilities()
            {
                var mock = new Mock<IMachineUtilitiesViewModel>();
                mock.Setup(u => u.ReadVacuumAsync()).ReturnsAsync(100L);
                return mock.Object;
            }

            public Point2D<double> Pocket { get; set; } = new Point2D<double>(40, 60);
            public double? Height { get; set; } = 5;
            public override Point2D<double> CurrentPartLocation => Pocket;
            public override double? PickHeight => Height;
            public override int AvailableParts => 1;
            public int Advances { get; private set; }
            public override Task<InvokeResult> NextPartAsync()
            {
                Advances++;
                return Task.FromResult(InvokeResult.Success);
            }
        }

        private Mock<IMachine> _machine;
        private Mock<IVacuumViewModel> _vacuum;
        private TestFeeder _feeder;
        private List<string> _commands;
        private OperatingMode _mode;

        [SetUp]
        public void SetUp()
        {
            _mode = OperatingMode.Manual;
            _commands = new List<string>();
            var settings = new LagoVista.Manufacturing.Models.Machine();
            settings.ToolHeads.Add(new MachineToolHead { Name = "Left head" });
            settings.Cameras.Add(new MachineCamera { CameraType = EntityHeader<CameraTypes>.Create(CameraTypes.PartInspection) });

            _machine = new Mock<IMachine>();
            _machine.SetupGet(m => m.Settings).Returns(settings);
            _machine.SetupGet(m => m.Connected).Returns(true);
            _machine.SetupGet(m => m.WasMachineHomed).Returns(true);
            _machine.SetupGet(m => m.WasMachinOriginCalibrated).Returns(true);
            _machine.SetupGet(m => m.Mode).Returns(() => _mode);
            _machine.Setup(m => m.SetMode(It.IsAny<OperatingMode>())).Callback<OperatingMode>(mode => _mode = mode).Returns(true);
            _machine.SetupProperty(m => m.CurrentMachineToolHead);
            _machine.SetupProperty(m => m.VacuumPump, false);
            _machine.SetupGet(m => m.LeftVacuumPump).Returns(() => _machine.Object.VacuumPump);
            _machine.Setup(m => m.MoveToToolHeadAsync(It.IsAny<MachineToolHead>(), It.IsAny<bool>()))
                .Callback<MachineToolHead, bool>((head, _) => _machine.Object.CurrentMachineToolHead = head).Returns(Task.CompletedTask);
            _machine.Setup(m => m.MoveToCameraAsync(It.IsAny<bool>()))
                .Callback(() => _machine.Object.CurrentMachineToolHead = null).Returns(Task.CompletedTask);
            _machine.Setup(m => m.GoToPartInspectionCameraAsync(It.IsAny<double?>())).Returns(Task.CompletedTask);
            _machine.Setup(m => m.SendCommand(It.IsAny<string>())).Callback<string>(_commands.Add);
            _machine.Setup(m => m.SpinUntilIdleAsync(It.IsAny<uint>(), It.IsAny<bool>())).ReturnsAsync(InvokeResult.Success);

            _vacuum = new Mock<IVacuumViewModel>();
            _vacuum.Setup(v => v.CheckPartPresent(It.IsAny<Component>(), It.IsAny<int>(), It.IsAny<ulong?>())).ReturnsAsync(InvokeResult.Success);
            _vacuum.Setup(v => v.CheckNoPartPresent(It.IsAny<Component>(), It.IsAny<int>())).ReturnsAsync(InvokeResult.Success);
            var repo = new Mock<IMachineRepo>();
            repo.SetupGet(r => r.CurrentMachine).Returns(_machine.Object);

            var package = new ComponentPackage { Name = "Test package", PickOffset = new Point2D<double>(0.2, -0.1) };
            _feeder = new TestFeeder(repo.Object, _vacuum.Object)
            {
                CurrentComponent = new Component
                {
                    Id = Guid.NewGuid().ToString("N").ToUpperInvariant(), Name = "Test component",
                    ComponentPackage = new EntityHeader<ComponentPackage> { Value = package }
                }
            };
            _feeder.BeginManualManipulation();
        }

        [TestCase(40, 60)]
        [TestCase(120, 230)]
        public async Task SharedManualPathReturnsToFrozenPickupAndDoesNotAdvance(double x, double y)
        {
            _feeder.Pocket = new Point2D<double>(x, y);
            _feeder.ManualPocketIndex = 2;
            Assert.That(_feeder.ManualHead, Is.EqualTo("Left head"));
            Assert.That(_feeder.ManualPickHeight, Is.EqualTo("5 mm"));
            Assert.That((await _feeder.ManualGoAsync()).Successful, Is.True);
            Assert.That(_feeder.ManualInspectionCameraActive, Is.False);
            Assert.That((await _feeder.ManualPickAsync()).Successful, Is.True);
            var pickup = _commands[_commands.Count - 1];
            Assert.That(_feeder.ManualSourceHeld, Is.True);
            Assert.That((await _feeder.ManualPickAsync()).Successful, Is.False);
            _feeder.ManualPocketIndex = 3;
            Assert.That(_feeder.ManualPocketIndex, Is.EqualTo(2));
            _feeder.Pocket = new Point2D<double>(300, 300);
            Assert.That((await _feeder.ManualCheckPresentAsync()).Successful, Is.True);
            Assert.That((await _feeder.ManualInspectAsync()).Successful, Is.True);
            Assert.That(_feeder.ManualInspectionCameraActive, Is.True);
            _feeder.ManualAngle = 90;
            Assert.That((await _feeder.ManualRotateAsync()).Successful, Is.True);
            Assert.That((await _feeder.ManualReturnAsync()).Successful, Is.True);
            Assert.That(_feeder.ManualInspectionCameraActive, Is.False);
            Assert.That(_commands[_commands.Count - 1], Is.EqualTo(pickup));
            Assert.That(_feeder.ManualSourceHeld, Is.True);
            Assert.That((await _feeder.ManualConfirmReleaseAsync()).Successful, Is.True);
            Assert.That(_feeder.ManualSourceHeld, Is.False);
            Assert.That(_machine.Object.VacuumPump, Is.False);
            Assert.That(_feeder.Advances, Is.Zero);
            Assert.That(_mode, Is.EqualTo(OperatingMode.Manual));
            _machine.Verify(m => m.RotateToolHeadAngleAbsolute(90), Times.Once);
            _machine.Verify(m => m.RotateToolHeadAngleAbsolute(0), Times.Once);
            _machine.Verify(m => m.GoToPartInspectionCameraAsync(It.IsAny<double?>()), Times.Once);
        }

        [Test]
        public async Task ManualInspectionArmsBodyPreviewAndClearsItBeforeReturn()
        {
            var capture = new Mock<LagoVista.PickAndPlace.Interfaces.ViewModels.Vision.IImageCaptureService>();
            _machine.SetupGet(m => m.PartInspectionCaptureService).Returns(capture.Object);
            _feeder.CurrentComponent.ComponentPackage.Value.Length = 3.2;
            _feeder.CurrentComponent.ComponentPackage.Value.Width = 1.6;
            var expectations = new List<ComponentRectangleExpectation>();
            capture.Setup(c => c.SetComponentRectangleExpectation(It.IsAny<ComponentRectangleExpectation>()))
                .Callback<ComponentRectangleExpectation>(e => expectations.Add(e));
            _feeder.Pocket = new Point2D<double>(40,60);
            Assert.That((await _feeder.ManualPickAsync()).Successful, Is.True);
            Assert.That((await _feeder.ManualInspectAsync()).Successful, Is.True);
            var first = expectations.Last();
            Assert.That(first.IsPocket, Is.False);
            Assert.That(first.LongMm, Is.EqualTo(3.2));
            Assert.That(first.ShortMm, Is.EqualTo(1.6));
            _feeder.ManualAngle = 90;
            Assert.That((await _feeder.ManualRotateAsync()).Successful, Is.True);
            Assert.That(expectations[expectations.Count - 2], Is.Null);
            Assert.That(expectations.Last(), Is.Not.SameAs(first));
            Assert.That((await _feeder.ManualReturnAsync()).Successful, Is.True);
            Assert.That(expectations.Last(), Is.Null);
        }

        [Test]
        public async Task InspectionWithoutPickupDoesNotMoveOrPick()
        {
            Assert.That((await _feeder.ManualInspectAsync()).Successful, Is.False);
            Assert.That((await _feeder.InspectCurrentPartAsync()).Successful, Is.False);
            Assert.That(_commands, Is.Empty);
            _machine.VerifySet(m => m.VacuumPump = true, Times.Never);
        }

        [Test]
        public async Task MissingFeederHeightUsesSelectedHeadAndFreezesReturnHeight()
        {
            _feeder.Height=null;
            _machine.Object.Settings.ToolHeads[0].PickHeight=4.75;
            Assert.That((await _feeder.ManualPickAsync()).Successful,Is.True);
            _machine.Object.Settings.ToolHeads[0].PickHeight=5.5;
            Assert.That((await _feeder.ManualReturnAsync()).Successful,Is.True);
            _machine.Verify(m=>m.SetToolHeadHeight(4.75),Times.Exactly(2));
            _machine.Verify(m=>m.SetToolHeadHeight(5.5),Times.Never);
        }

        [Test]
        public void AutoFeederZeroHeightIsUncalibrated()
        {
            var feeder=new AutoFeeder();
            Assert.That(feeder.PickHeight,Is.Null);
            feeder.PickHeight=4.5;
            Assert.That(feeder.PickHeight,Is.EqualTo(4.5));
            feeder.PickHeight=0;
            Assert.That(feeder.PickHeight,Is.Null);
        }

        [Test]
        public async Task MissingHeightOrGeometryDoesNotCommandMotion()
        {
            _feeder.Height = null;
            Assert.That((await _feeder.ManualPickAsync()).Successful, Is.False);
            _feeder.Height = 5;
            _feeder.Pocket = null;
            Assert.That((await _feeder.ManualPickAsync()).Successful, Is.False);
            Assert.That(_commands, Is.Empty);
            _machine.Verify(m => m.SendSafeMoveHeight(), Times.Never);
            Assert.That(_mode, Is.EqualTo(OperatingMode.Manual));
        }

        [Test]
        public async Task FailedIdleStopsBeforeVacuumAndRestoresMode()
        {
            _machine.Setup(m => m.SpinUntilIdleAsync(It.IsAny<uint>(), It.IsAny<bool>()))
                .ReturnsAsync(InvokeResult.FromError("Idle timed out"));
            Assert.That((await _feeder.ManualPickAsync()).Successful, Is.False);
            Assert.That(_commands, Is.Empty);
            _machine.VerifySet(m => m.VacuumPump = true, Times.Never);
            Assert.That(_feeder.ManualSourceHeld, Is.False);
            Assert.That(_mode, Is.EqualTo(OperatingMode.Manual));
        }

        [Test]
        public async Task FailedReturnMotionRetainsVacuumAndFrozenSource()
        {
            Assert.That((await _feeder.ManualPickAsync()).Successful, Is.True);
            _machine.Setup(m => m.SpinUntilIdleAsync(It.IsAny<uint>(), It.IsAny<bool>()))
                .ReturnsAsync(InvokeResult.FromError("Idle timed out"));
            Assert.That((await _feeder.ManualReturnAsync()).Successful, Is.False);
            Assert.That(_machine.Object.VacuumPump, Is.True);
            Assert.That(_feeder.ManualSourceHeld, Is.True);
            Assert.That(_mode, Is.EqualTo(OperatingMode.Manual));
        }
    }
}
