using LagoVista.PickAndPlace.Interfaces;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Machine;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Vision;
using LagoVista.PickAndPlace.LumenSupport;
using LagoVista.PickAndPlace.ViewModels.PickAndPlace;
using Moq;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace LagoVista.PickAndPlace.GCodeTests
{
    public class PhotonFeederTransactionTests
    {
        private const byte Slot = 4;
        private const string Id = "00112233445566778899AABB";
        private Mock<IMachine> _machine;
        private PhotonFeederViewModel _vm;
        private PhotonProtocolHandler _protocol;
        private EventHandler<string> _handlers;
        private List<FeederCommands> _sent;
        private Action<byte[]> _respond;
        private bool _connected;

        [SetUp]
        public void Setup()
        {
            _connected = true;
            _handlers = null;
            _sent = new List<FeederCommands>();
            _protocol = new PhotonProtocolHandler();
            _machine = new Mock<IMachine>();
            _machine.SetupGet(m => m.Connected).Returns(() => _connected);
            _machine.SetupAdd(m => m.LineReceived += It.IsAny<EventHandler<string>>())
                .Callback<EventHandler<string>>(h => _handlers += h);
            _machine.SetupRemove(m => m.LineReceived -= It.IsAny<EventHandler<string>>())
                .Callback<EventHandler<string>>(h => _handlers -= h);
            _machine.Setup(m => m.SendCommand(It.IsAny<string>())).Callback<string>(gcode =>
            {
                var request = PhotonProtocolHandler.GetByteArray(gcode.Substring(5)).ToArray();
                _sent.Add((FeederCommands)request[5]);
                _respond(request);
            });
            var repo = new Mock<IMachineRepo>();
            repo.SetupGet(r => r.CurrentMachine).Returns(_machine.Object);
            _vm = new PhotonFeederViewModel(repo.Object, _protocol, null, null);
            _respond = RespondNormally;
        }

        private void Emit(byte[] request, byte status, byte[] payload = null, byte? packet = null, byte? from = null)
        {
            payload = payload ?? Array.Empty<byte>();
            var bytes = new List<byte> { 0, from ?? Slot, packet ?? request[2], (byte)(payload.Length + 1), status };
            bytes.AddRange(payload);
            bytes.Insert(4, _protocol.CalcCRC(bytes));
            _handlers?.Invoke(_machine.Object, "rs485-reply: " + string.Concat(bytes.Select(b => b.ToString("X2"))));
        }

        private void RespondNormally(byte[] request)
        {
            switch ((FeederCommands)request[5])
            {
                case FeederCommands.GetId:
                case FeederCommands.Initialize:
                    Emit(request, 0, PhotonProtocolHandler.GetByteArray(Id).ToArray());
                    break;
                case FeederCommands.MoveFeedForward:
                case FeederCommands.MoveFeedBackward:
                    Emit(request, 0, new byte[] { 0, 0 });
                    break;
                case FeederCommands.MoveFeedStatus:
                    Emit(request, 0);
                    break;
            }
        }

        [Test]
        public async Task PlacementIdentityCheckIsReadOnlyAndRejectsMismatch()
        {
            _machine.SetupGet(m => m.Mode).Returns(LagoVista.Manufacturing.Models.OperatingMode.Manual);
            Assert.That((await _vm.VerifyFeederIdentityAsync(Slot, Id)).Successful, Is.True);
            Assert.That((await _vm.VerifyFeederIdentityAsync(Slot, "FFFFFFFFFFFFFFFFFFFFFFFF")).Successful, Is.False);
            Assert.That(_sent, Is.EqualTo(new[] { FeederCommands.GetId, FeederCommands.GetId }));
            Assert.That(_handlers, Is.Null);
        }

        [Test]
        public async Task ManualReadinessDoesNotFlickerWithTransportTraffic()
        {
            _machine.SetupGet(m => m.Mode).Returns(LagoVista.Manufacturing.Models.OperatingMode.Manual);
            _machine.SetupGet(m => m.WasMachineHomed).Returns(true);
            _machine.SetupGet(m => m.WasMachinOriginCalibrated).Returns(true);
            Assert.That((await _vm.InitializeFeederAsync(Slot, Id)).Successful, Is.True);
            _vm.SelectedPhotonFeeder = new LagoVista.PickAndPlace.Models.PhotonFeeder { Slot = Slot, Address = Id };
            _vm.ManualDistanceText = "4";
            _vm.ManualTestArmed = true;
            var ready = _vm.ManualTestStatus;
            Assert.That(ready, Does.Contain("ready to advance"));
            var command = (System.Windows.Input.ICommand)_vm.AdvanceCommand;
            Assert.That(command.CanExecute(null), Is.True);
            Assert.That(((System.Windows.Input.ICommand)_vm.ReconcileCommand).CanExecute(null), Is.False);
            var count = _sent.Count;
            _machine.SetupGet(m => m.Busy).Returns(true);
            _machine.SetupGet(m => m.UnacknowledgedBytesSent).Returns(5);
            Assert.That(_vm.ManualTestStatus, Is.EqualTo(ready));
            Assert.That(command.CanExecute(null), Is.True);
            command.Execute(null);
            Assert.That(_sent.Count, Is.EqualTo(count));
            Assert.That(_vm.Status, Does.Contain("No feeder command sent"));
            Assert.That(_vm.ManualTestArmed, Is.True);
            _machine.SetupGet(m => m.Busy).Returns(false);
            _machine.SetupGet(m => m.UnacknowledgedBytesSent).Returns(0);
            Assert.That(_vm.ManualTestStatus, Is.EqualTo(ready));
        }

        [Test]
        public async Task ImmediateRepliesAndFeedStatusConfirmForwardAndReverse()
        {
            Assert.That((await _vm.InitializeFeederAsync(Slot, Id)).Successful, Is.True);
            Assert.That((await _vm.AdvanceFeed(Slot, 4, Id)).Successful, Is.True);
            Assert.That((await _vm.RetractFeed(Slot, 2, Id)).Successful, Is.True);
            Assert.That(_sent, Is.EqualTo(new[] { FeederCommands.GetId, FeederCommands.Initialize,
                FeederCommands.GetId, FeederCommands.MoveFeedForward, FeederCommands.MoveFeedStatus,
                FeederCommands.GetId, FeederCommands.MoveFeedBackward, FeederCommands.MoveFeedStatus }));
            Assert.That(_handlers, Is.Null);
            Assert.That(_vm.IsBusBusy, Is.False);
        }

        [Test]
        public async Task WrongPacketAndWrongSlotCannotCompleteInitialization()
        {
            _respond = request =>
            {
                if ((FeederCommands)request[5] == FeederCommands.GetId) RespondNormally(request);
                else
                {
                    var uuid = PhotonProtocolHandler.GetByteArray(Id).ToArray();
                    Emit(request, 0, uuid, (byte)(request[2] + 1));
                    Emit(request, 0, uuid, from: (byte)(Slot + 1));
                    Emit(request, 1, uuid);
                }
            };
            Assert.That((await _vm.InitializeFeederAsync(Slot, Id)).Successful, Is.False);
            Assert.That(_vm.IsInitialized(Slot, Id), Is.False);
            Assert.That(_handlers, Is.Null);
        }

        [Test]
        public async Task InitializationTimeoutIsBoundedAndUnsubscribes()
        {
            _respond = request => _handlers?.Invoke(_machine.Object, "rs485-reply: timeout");
            Assert.That((await _vm.InitializeFeederAsync(Slot, Id)).Successful, Is.False);
            Assert.That(_sent, Is.EqualTo(new[] { FeederCommands.GetId, FeederCommands.GetId, FeederCommands.GetId }));
            Assert.That(_handlers, Is.Null);
            Assert.That(_vm.IsBusBusy, Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task AmbiguousPhysicalMoveIsNeverAutomaticallyResent(bool reverse)
        {
            Assert.That((await _vm.InitializeFeederAsync(Slot, Id)).Successful, Is.True);
            _respond = request =>
            {
                if ((FeederCommands)request[5] == FeederCommands.GetId) RespondNormally(request);
                else _handlers?.Invoke(_machine.Object, "rs485-reply: timeout");
            };
            var result = reverse ? await _vm.RetractFeed(Slot, 4, Id) : await _vm.AdvanceFeed(Slot, 4, Id);
            Assert.That(result.Successful, Is.False);
            Assert.That(_vm.IsInitialized(Slot, Id), Is.False);
            Assert.That((await _vm.AdvanceFeed(Slot, 4, Id)).Successful, Is.False);
            Assert.That(_sent.Count(c => c == FeederCommands.MoveFeedForward || c == FeederCommands.MoveFeedBackward), Is.EqualTo(1));
            Assert.That(_handlers, Is.Null);
        }

        [Test]
        public async Task ExplicitFeedRecoveryVerifiesIdentityWithoutReplayingMovement()
        {
            _machine.SetupGet(m => m.Mode).Returns(LagoVista.Manufacturing.Models.OperatingMode.Manual);
            Assert.That((await _vm.InitializeFeederAsync(Slot, Id)).Successful, Is.True);
            _respond = request =>
            {
                if ((FeederCommands)request[5] == FeederCommands.MoveFeedStatus) Emit(request, 5);
                else RespondNormally(request);
            };
            Assert.That((await _vm.AdvanceFeed(Slot, 4, Id)).Successful, Is.False);
            Assert.That(_vm.IsFeedPositionUncertain(Slot), Is.True);
            Assert.That((await _vm.ReconcileFeedAsync(Slot, "FFFFFFFFFFFFFFFFFFFFFFFF")).Successful, Is.False);
            Assert.That(_vm.IsFeedPositionUncertain(Slot), Is.True);
            Assert.That((await _vm.ReconcileFeedAsync(Slot, Id)).Successful, Is.True);
            Assert.That(_vm.IsFeedPositionUncertain(Slot), Is.False);
            Assert.That(_vm.IsInitialized(Slot, Id), Is.False);
            _respond = RespondNormally;
            Assert.That((await _vm.InitializeFeederAsync(Slot, Id)).Successful, Is.True);
            Assert.That(_sent.Count(c => c == FeederCommands.MoveFeedForward || c == FeederCommands.MoveFeedBackward), Is.EqualTo(1));
        }

        [Test]
        public async Task NegativeFeedStatusDoesNotConfirmMotion()
        {
            Assert.That((await _vm.InitializeFeederAsync(Slot, Id)).Successful, Is.True);
            _respond = request =>
            {
                if ((FeederCommands)request[5] == FeederCommands.MoveFeedStatus) Emit(request, 5);
                else RespondNormally(request);
            };
            Assert.That((await _vm.AdvanceFeed(Slot, 4, Id)).Successful, Is.False);
            Assert.That(_vm.IsInitialized(Slot, Id), Is.False);
            Assert.That(_handlers, Is.Null);
        }

        [Test]
        public async Task ConcurrentRequestRejectedAndDisconnectCleansUp()
        {
            byte[] pending = null;
            _respond = request => pending = request;
            var first = _vm.InitializeFeederAsync(Slot, Id);
            Assert.That(_vm.IsBusBusy, Is.True);
            Assert.That((await _vm.InitializeFeederAsync(Slot, Id)).Successful, Is.False);
            Assert.That(_sent.Count, Is.EqualTo(1));
            Assert.That(pending, Is.Not.Null);
            _connected = false;
            Assert.That((await first).Successful, Is.False);
            Assert.That(_handlers, Is.Null);
            Assert.That(_vm.IsBusBusy, Is.False);
        }

        [Test]
        public async Task InvalidIdentitySlotAndDistanceNeverSend()
        {
            Assert.That((await _vm.InitializeFeederAsync(0, Id)).Successful, Is.False);
            Assert.That((await _vm.InitializeFeederAsync(255, Id)).Successful, Is.False);
            Assert.That((await _vm.InitializeFeederAsync(Slot, "bad")).Successful, Is.False);
            Assert.That((await _vm.AdvanceFeed(Slot, 0, Id)).Successful, Is.False);
            Assert.That(_sent, Is.Empty);
        }

        [Test]
        public async Task MalformedFrameCannotInitialize()
        {
            _respond = request => _handlers?.Invoke(_machine.Object, "rs485-reply: NOTHEX");
            Assert.That((await _vm.InitializeFeederAsync(Slot, Id)).Successful, Is.False);
            Assert.That(_vm.IsInitialized(Slot, Id), Is.False);
            Assert.That(_handlers, Is.Null);
        }

        [Test]
        public async Task StartupDiscoveryWaitsForBothCamerasAndYieldsBetweenMachineOperations()
        {
            var machineBusy = true;
            var positionCameraReady = false;
            var inspectionCameraReady = false;
            _machine.SetupGet(m => m.IsPnPMachine).Returns(true);
            _machine.SetupGet(m => m.Mode).Returns(LagoVista.Manufacturing.Models.OperatingMode.Manual);
            _machine.SetupGet(m => m.Busy).Returns(() => machineBusy);
            _machine.SetupGet(m => m.ToSendQueueCount).Returns(0);
            _machine.SetupGet(m => m.UnacknowledgedBytesSent).Returns(0);

            var positionCamera = new Mock<IImageCaptureService>();
            positionCamera.SetupGet(c => c.IsCapturing).Returns(() => positionCameraReady);
            var inspectionCamera = new Mock<IImageCaptureService>();
            inspectionCamera.SetupGet(c => c.IsCapturing).Returns(() => inspectionCameraReady);
            _machine.SetupGet(m => m.PositionImageCaptureService).Returns(positionCamera.Object);
            _machine.SetupGet(m => m.PartInspectionCaptureService).Returns(inspectionCamera.Object);

            _vm.SlotsToSearch = 2;
            byte[] firstRequest = null;
            byte[] secondRequest = null;
            var backgroundLeavesWorkbenchEnabled = false;
            _respond = request =>
            {
                if (request[0] == 1)
                {
                    firstRequest = request;
                    backgroundLeavesWorkbenchEnabled = !_vm.IsBusBusy;
                    machineBusy = true; // A calibration operation starts while this read is in flight.
                    Emit(request, 0, PhotonProtocolHandler.GetByteArray(Id).ToArray(), from: request[0]);
                }
                else if (request[0] == 2)
                {
                    secondRequest = request;
                    Emit(request, 0, PhotonProtocolHandler.GetByteArray(Id).ToArray(), from: request[0]);
                }
            };

            // The VM was constructed before the PnP connection became active.
            _machine.Raise(m => m.MachineConnected += null, EventArgs.Empty);
            await Task.Delay(50);
            Assert.That(_sent, Is.Empty, "Discovery must wait for both cameras.");

            positionCameraReady = true;
            await Task.Delay(50);
            Assert.That(_sent, Is.Empty, "The inspection camera must also be ready.");

            inspectionCameraReady = true;
            await Task.Delay(50);
            Assert.That(_sent, Is.Empty, "Discovery must wait while the machine is busy.");

            machineBusy = false;
            await WaitUntilAsync(() => firstRequest != null, "The first feeder query was not sent.");
            Assert.That(_sent.Count, Is.EqualTo(1));

            // The first response completes while the simulated calibration remains busy.
            await WaitUntilAsync(() => _vm.Status != null && _vm.Status.Contains("slot 2 of 2"),
                $"Discovery did not yield while the machine was busy. Status='{_vm.Status}', sent={_sent.Count}, busy={_machine.Object.Busy}, handlers={(_handlers == null ? 0 : 1)}.");
            Assert.That(_sent.Count, Is.EqualTo(1), "The next slot must wait for the machine to become idle.");
            Assert.That(backgroundLeavesWorkbenchEnabled, Is.True,
                "A background read must not disable the operator's calibration controls.");

            machineBusy = false;
            await WaitUntilAsync(() => secondRequest != null, "The second feeder query did not resume.");
            await WaitUntilAsync(() => _vm.Status != null && _vm.Status.StartsWith("Scan complete: 2 found"),
                "Background feeder discovery did not complete.");

            Assert.That(_sent, Is.EqualTo(new[] { FeederCommands.GetId, FeederCommands.GetId }));
            Assert.That(_vm.DiscoveredFeeders.Count, Is.EqualTo(2));
            Assert.That(_handlers, Is.Null);
        }

        [Test]
        public async Task OperatorFeederRequestTakesPriorityOverBackgroundDiscovery()
        {
            _machine.SetupGet(m => m.IsPnPMachine).Returns(true);
            _machine.SetupGet(m => m.Mode).Returns(LagoVista.Manufacturing.Models.OperatingMode.Manual);
            _machine.SetupGet(m => m.Busy).Returns(false);
            _machine.SetupGet(m => m.ToSendQueueCount).Returns(0);
            _machine.SetupGet(m => m.UnacknowledgedBytesSent).Returns(0);

            var positionCamera = new Mock<IImageCaptureService>();
            positionCamera.SetupGet(c => c.IsCapturing).Returns(true);
            var inspectionCamera = new Mock<IImageCaptureService>();
            inspectionCamera.SetupGet(c => c.IsCapturing).Returns(true);
            _machine.SetupGet(m => m.PositionImageCaptureService).Returns(positionCamera.Object);
            _machine.SetupGet(m => m.PartInspectionCaptureService).Returns(inspectionCamera.Object);

            _vm.SlotsToSearch = 2;
            byte[] backgroundRequest = null;
            byte[] operatorRequest = null;
            byte[] secondDiscoveryRequest = null;
            _respond = request =>
            {
                if (request[0] == 1 && backgroundRequest == null)
                    backgroundRequest = request; // Hold the first background read open.
                else if (request[0] == Slot)
                    operatorRequest = request;
                else if (request[0] == 2)
                {
                    secondDiscoveryRequest = request;
                    Emit(request, 0, PhotonProtocolHandler.GetByteArray(Id).ToArray(), from: request[0]);
                }
            };

            _machine.Raise(m => m.MachineConnected += null, EventArgs.Empty);
            await WaitUntilAsync(() => backgroundRequest != null, "Startup discovery did not begin.");
            Assert.That(_vm.IsBusBusy, Is.False, "Background discovery must not claim the operator busy state.");

            var operatorTask = _vm.VerifyFeederIdentityAsync(Slot, Id);
            await Task.Delay(50);
            Assert.That(operatorTask.IsCompleted, Is.False,
                "The operator request should wait for the in-flight background read.");

            Emit(backgroundRequest, 0, PhotonProtocolHandler.GetByteArray(Id).ToArray(), from: backgroundRequest[0]);
            await WaitUntilAsync(() => operatorRequest != null, "The operator request did not get the next bus slot.");
            Assert.That(_vm.IsBusBusy, Is.True, "The operator request should own the bus while it is executing.");

            Emit(operatorRequest, 0, PhotonProtocolHandler.GetByteArray(Id).ToArray(), from: operatorRequest[0]);
            Assert.That((await operatorTask).Successful, Is.True);

            await WaitUntilAsync(() => secondDiscoveryRequest != null, "Background discovery did not resume after the operator request.");
            await WaitUntilAsync(() => _vm.Status != null && _vm.Status.StartsWith("Scan complete: 2 found"),
                "Background discovery did not finish after yielding to the operator.");
            Assert.That(_sent, Is.EqualTo(new[] {
                FeederCommands.GetId, FeederCommands.GetId, FeederCommands.GetId
            }));
            Assert.That(_vm.IsBusBusy, Is.False);
            Assert.That(_handlers, Is.Null);
        }

        private static async Task WaitUntilAsync(Func<bool> condition, string failureMessage)
        {
            for (var attempt = 0; attempt < 200; attempt++)
            {
                if (condition()) return;
                await Task.Delay(10);
            }

            Assert.Fail(failureMessage);
        }
    }
}
