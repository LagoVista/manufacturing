// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 3cd4bf9f96b1e6aaf51488bbe31f4f0344f38b05589160f49fc3a9765088c8ba
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.Client.Core;
using LagoVista.Core.Commanding;
using LagoVista.Core.PlatformSupport;
using LagoVista.Core.Validation;
using LagoVista.Manufacturing.Models;
using LagoVista.PickAndPlace.Interfaces;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Machine;
using LagoVista.PickAndPlace.Interfaces.ViewModels.PickAndPlace;
using LagoVista.PickAndPlace.Models;
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Globalization;
using LagoVista.PickAndPlace.LumenSupport;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.PickAndPlace.ViewModels.PickAndPlace
{
    public class PhotonFeederViewModel : MachineViewModelBase, IPhotonFeederViewModel
    {
        private readonly IPhotonProtocolHandler _protocolHandler;
        private readonly ConcurrentDictionary<byte, string> _initialized = new ConcurrentDictionary<byte, string>();
        private readonly ConcurrentDictionary<byte, bool> _uncertain = new ConcurrentDictionary<byte, bool>();
        // 0 = free, 1 = operator request, 2 = background discovery request.
        private int _busOwner, _operatorRequestsWaiting, _generation;
        private readonly SemaphoreSlim _discoveryGate = new SemaphoreSlim(1, 1);
        private CancellationTokenSource _startupDiscoveryCancellation;
        private int _startupDiscoveryGeneration = -1;
        private bool _armed;
        private string _distanceText = "";
        private readonly ConcurrentDictionary<byte, string> _discoveryStatus = new ConcurrentDictionary<byte, string>();
        // Background discovery does not disable the workbench. Operator requests
        // wait for its current read and take priority before the next slot.
        public bool IsBusBusy => Volatile.Read(ref _busOwner) == 1;
        private bool IsPhotonBusBusy => Volatile.Read(ref _busOwner) != 0;
        private bool IsDiscoveryRunning => _discoveryGate.CurrentCount == 0;
        public bool ManualTestArmed { get => _armed; set { Set(ref _armed, value); RaiseCanExecuteChanged(); } }
        public string ManualDistanceText { get => _distanceText; set { Set(ref _distanceText, value); RaisePropertyChanged(nameof(ManualDistance)); RaiseCanExecuteChanged(); } }
        public double ManualDistance => double.TryParse(ManualDistanceText, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) ? value : double.NaN;
        public string GetDiscoveryStatus(byte slot) => _discoveryStatus.TryGetValue(slot, out var status) ? status : "Not scanned; communication unknown.";
        // Transport traffic (including periodic polling) is not an operator mode transition.
        // Keep presentation stable; recheck the actual queue immediately before an operator request.
        private bool IsManualSession(IMachine machine) => machine != null && machine.Connected &&
            !machine.IsLocating && machine.Mode == OperatingMode.Manual;
        private bool IsManualSession() => IsManualSession(Machine);
        private bool IsManualIdle(IMachine machine) => IsManualSession(machine) && !machine.Busy &&
            machine.ToSendQueueCount == 0 && machine.UnacknowledgedBytesSent == 0;
        private bool IsManualIdle() => IsManualIdle(Machine);
        private bool CanDispatchManualRequest()
        {
            if (IsManualIdle()) return true;
            Status = "Machine is busy or not in manual mode. No feeder command sent; try again when idle.";
            return false;
        }
        public RelayCommand IdentifyCommand { get; }
        public RelayCommand InitializeCommand { get; }
        public RelayCommand AdvanceCommand { get; }
        public RelayCommand RetractCommand { get; }
        public RelayCommand ReconcileCommand { get; }

        public PhotonFeederViewModel(IMachineRepo machineRepo, IPhotonProtocolHandler protocolHandler, IRestClient restClient, ILogger logger) : base(machineRepo)
        {
            _protocolHandler = protocolHandler ?? throw new ArgumentNullException(nameof(protocolHandler));
            ObserveMachine(Machine);
            DiscoverFeedersCommand = CreatedMachineConnectedCommand(Discover,
                () => !IsBusBusy && !IsDiscoveryRunning && IsManualSession());
            IdentifyCommand = CreatedMachineConnectedCommand(async () => await TestSelectedAsync(FeederCommands.IdentifyFeeder), CanTest);
            InitializeCommand = CreatedMachineConnectedCommand(async () => await TestSelectedAsync(FeederCommands.Initialize), CanTest);
            AdvanceCommand = CreatedMachineConnectedCommand(async () => await TestSelectedAsync(FeederCommands.MoveFeedForward), CanMove);
            RetractCommand = CreatedMachineConnectedCommand(async () => await TestSelectedAsync(FeederCommands.MoveFeedBackward), CanMove);
            ReconcileCommand = CreatedMachineConnectedCommand(async () =>
            {
                if (!CanResetFeedError()) return;
                var feeder=SelectedPhotonFeeder;
                await ReconcileFeedAsync((byte)feeder.Slot,feeder.Address);
                ManualTestArmed=false;
            }, CanResetFeedError);
        }

        public string ManualTestStatus
        {
            get
            {
                var feeder = SelectedPhotonFeeder;
                if (feeder == null) return "Select a discovered feeder.";
                if (IsBusBusy) return "Feeder command in progress.";
                if (!IsManualSession()) return "Waiting for machine manual mode.";
                if (!Machine.WasMachineHomed || !Machine.WasMachinOriginCalibrated) return "Complete machine homing and origin calibration.";
                if (feeder.Slot < 1 || feeder.Slot > 254 || !PhotonProtocolHandler.IsFeederId(feeder.Address)) return "Invalid feeder identity.";
                if (_uncertain.ContainsKey((byte)feeder.Slot)) return "Tape position uncertain; inspect and reconcile before initializing.";
                if (!ManualTestArmed) return "Enable manual testing for the selected feeder.";
                if (!IsInitialized((byte)feeder.Slot, feeder.Address)) return "Discovered — initialize before feeding.";
                if (!PhotonProtocolHandler.TryEncodeDistance(ManualDistance, out _)) return "Initialized — enter a valid test distance (0.1–25.5 mm).";
                return "Initialized — ready to advance or retract.";
            }
        }
        protected override void RaiseCanExecuteChanged()
        {
            base.RaiseCanExecuteChanged();
            RaisePropertyChanged(nameof(ManualTestStatus));
        }
        private bool CanTest() => !IsBusBusy && IsManualSession() &&
            ManualTestArmed && SelectedPhotonFeeder != null && SelectedPhotonFeeder.Slot > 0 &&
            SelectedPhotonFeeder.Slot < 255 && PhotonProtocolHandler.IsFeederId(SelectedPhotonFeeder.Address);
        private bool CanResetFeedError() => CanTest() && _uncertain.ContainsKey((byte)SelectedPhotonFeeder.Slot);
        private bool CanMove() => CanTest() && PhotonProtocolHandler.TryEncodeDistance(ManualDistance, out _) &&
            IsInitialized((byte)SelectedPhotonFeeder.Slot, SelectedPhotonFeeder.Address);

        public bool IsFeedPositionUncertain(byte slot) => _uncertain.ContainsKey(slot);

        // Explicit recovery after the operator inspects the tape. No physical
        // move is sent or replayed; verify the actual feeder before clearing.
        public Task<InvokeResult> ReconcileFeedAsync(byte slot,string id)
        {
            if(slot==0 || slot==255 || !PhotonProtocolHandler.IsFeederId(id) || !IsManualIdle() ||
                !IsFeedPositionUncertain(slot))
                return Task.FromResult(InvokeResult.FromError("Select the uncertain feeder on an idle Manual machine."));
            return OnBusAsync($"Reset feed error for slot {slot}",async (machine,generation)=>
            {
                var actual=await ReadIdAsync(machine,generation,slot);
                if(!string.Equals(actual,id,StringComparison.OrdinalIgnoreCase))
                    return InvokeResult.FromError("Feeder identity mismatch; feed error retained.");
                _uncertain.TryRemove(slot,out _);
                _initialized.TryRemove(slot,out _);
                return InvokeResult.Success;
            });
        }

        public bool IsInitialized(byte slot, string id) => !_uncertain.ContainsKey(slot) &&
            _initialized.TryGetValue(slot, out var known) && string.Equals(id, known, StringComparison.OrdinalIgnoreCase);

        private IMachine _observedMachine;
        private void ObserveMachine(IMachine machine)
        {
            if (_observedMachine != null)
            {
                _observedMachine.PropertyChanged -= FeederMachinePropertyChanged;
                _observedMachine.MachineConnected -= FeederMachineConnected;
                _observedMachine.MachineDisconnected -= FeederMachineDisconnected;
            }

            _observedMachine = machine;
            if (machine != null)
            {
                machine.PropertyChanged += FeederMachinePropertyChanged;
                machine.MachineConnected += FeederMachineConnected;
                machine.MachineDisconnected += FeederMachineDisconnected;
                if (machine.Connected) StartStartupDiscovery(machine);
            }
        }

        private void FeederMachineConnected(object sender, EventArgs e)
        {
            if (sender is IMachine machine && ReferenceEquals(machine, Machine))
                StartStartupDiscovery(machine);
        }

        private void FeederMachineDisconnected(object sender, EventArgs e)
        {
            if (sender is IMachine machine && ReferenceEquals(machine, Machine))
                ResetFeederSession();
        }

        private void ResetFeederSession()
        {
            Interlocked.Increment(ref _generation);
            Interlocked.Exchange(ref _startupDiscoveryGeneration, -1);
            var cancellation = Interlocked.Exchange(ref _startupDiscoveryCancellation, null);
            if (cancellation != null)
            {
                cancellation.Cancel();
                cancellation.Dispose();
            }

            _initialized.Clear();
            _discoveryStatus.Clear();
            DispatcherServices.Invoke(() =>
            {
                ManualTestArmed = false;
                SelectedPhotonFeeder = null;
                DiscoveredFeeders.Clear();
                Status = "Disconnected; feeder state unknown.";
            });
        }

        private static bool SupportsPhotonDiscovery(IMachine machine) =>
            machine?.IsPnPMachine == true &&
            machine.Settings?.FirmwareType != FirmwareTypes.SimulatedMachine;

        private void StartStartupDiscovery(IMachine machine)
        {
            if (!SupportsPhotonDiscovery(machine)) return;

            var generation = Volatile.Read(ref _generation);
            if (Interlocked.CompareExchange(ref _startupDiscoveryGeneration, generation, -1) != -1)
                return;

            var cancellation = new CancellationTokenSource();
            var previous = Interlocked.Exchange(ref _startupDiscoveryCancellation, cancellation);
            previous?.Cancel();
            previous?.Dispose();
            _ = RunStartupDiscoveryAsync(machine, generation, cancellation);
        }

        private async Task RunStartupDiscoveryAsync(IMachine machine, int generation,
            CancellationTokenSource cancellation)
        {
            var token = cancellation.Token;
            try
            {
                await Task.Yield();
                Status = "Waiting for both cameras before automatic feeder discovery.";
                var cameraWait = Stopwatch.StartNew();
                while (!token.IsCancellationRequested && Connected(machine, generation) &&
                    machine.Mode == OperatingMode.Manual)
                {
                    if (machine.PositionImageCaptureService?.IsCapturing == true &&
                        machine.PartInspectionCaptureService?.IsCapturing == true)
                        break;

                    if (cameraWait.Elapsed >= TimeSpan.FromSeconds(45))
                    {
                        Status = "Automatic feeder discovery skipped: both cameras did not become ready within 45 seconds.";
                        return;
                    }

                    await Task.Delay(200, token);
                }

                if (token.IsCancellationRequested || !Connected(machine, generation))
                    return;

                if (machine.Mode != OperatingMode.Manual)
                {
                    Status = "Automatic feeder discovery stopped: machine is no longer in Manual mode.";
                    return;
                }

                Status = "Cameras ready; automatic feeder discovery will run between machine operations.";
                var result = await DiscoverCoreAsync(machine, generation, token, waitForExistingScan: true);
                if (!result.Successful && !token.IsCancellationRequested && Connected(machine, generation))
                    Status = result.ErrorMessage;
            }
            catch (OperationCanceledException)
            {
                // Disconnect or machine replacement cancels startup discovery.
            }
            catch (Exception ex)
            {
                Status = "Automatic feeder discovery failed: " + ex.Message;
            }
            finally
            {
                if (ReferenceEquals(
                    Interlocked.CompareExchange(ref _startupDiscoveryCancellation, null, cancellation),
                    cancellation))
                    cancellation.Dispose();
            }
        }
        private void FeederMachinePropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(IMachine.Mode)) return;
            DispatcherServices.Invoke(() =>
            {
                if (!ReferenceEquals(sender, Machine)) return;
                if (Machine.Mode != OperatingMode.Manual) ManualTestArmed = false;
                RaiseCanExecuteChanged();
            });
        }
        protected override void MachineChanged(IMachine machine)
        {
            ResetFeederSession();
            ObserveMachine(machine);
            base.MachineChanged(machine);
        }

        private bool Connected(IMachine machine, int generation) => machine != null && machine.Connected &&
            ReferenceEquals(machine, MachineRepo.CurrentMachine) && generation == Volatile.Read(ref _generation);

        private async Task<InvokeResult> OnBusAsync(string description,
            Func<IMachine, int, Task<InvokeResult>> action, bool requireIdle = false,
            bool backgroundDiscovery = false)
        {
            if (backgroundDiscovery)
            {
                // Never take a slot away from an operator request already waiting.
                if (Volatile.Read(ref _operatorRequestsWaiting) != 0 ||
                    Interlocked.CompareExchange(ref _busOwner, 2, 0) != 0)
                    return InvokeResult.FromError("Photon bus busy; no command sent.");

                if (Volatile.Read(ref _operatorRequestsWaiting) != 0)
                {
                    Interlocked.Exchange(ref _busOwner, 0);
                    return InvokeResult.FromError("Photon bus busy; no command sent.");
                }
            }
            else
            {
                Interlocked.Increment(ref _operatorRequestsWaiting);
                try
                {
                    while (Volatile.Read(ref _busOwner) == 2)
                        await Task.Delay(10);

                    if (Interlocked.CompareExchange(ref _busOwner, 1, 0) != 0)
                        return InvokeResult.FromError("Photon bus busy; no command sent.");
                }
                finally
                {
                    Interlocked.Decrement(ref _operatorRequestsWaiting);
                }
            }

            try
            {
                var machine = MachineRepo.CurrentMachine;
                var generation = Volatile.Read(ref _generation);
                if (!Connected(machine, generation))
                    return InvokeResult.FromError("Machine disconnected.");
                if (requireIdle && !IsManualIdle(machine))
                    return InvokeResult.FromError("Machine busy; no feeder command sent.");

                Status = description + " — pending";
                if (!backgroundDiscovery)
                {
                    RaisePropertyChanged(nameof(IsBusBusy));
                    RaiseCanExecuteChanged();
                }

                var result = await action(machine, generation);
                if (description != "Discovery" || !result.Successful)
                    Status = description + (result.Successful ? " — confirmed" : " — " + result.ErrorMessage);
                return result;
            }
            catch (Exception ex)
            {
                Status = description + " — " + ex.Message;
                return InvokeResult.FromError(ex.Message);
            }
            finally
            {
                Interlocked.Exchange(ref _busOwner, 0);
                if (!backgroundDiscovery)
                {
                    RaisePropertyChanged(nameof(IsBusBusy));
                    RaiseCanExecuteChanged();
                }
            }
        }

        private async Task<PhotonResponse> ExchangeAsync(IMachine machine, int generation, PhotonCommand command, byte slot)
        {
            if (!Connected(machine, generation)) throw new InvalidOperationException("Machine disconnected or changed.");
            var completion = new TaskCompletionSource<PhotonResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            const string prefix = "rs485-reply:";
            EventHandler<string> handler = (sender, line) =>
            {
                if (line == null || !line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return;
                var payload = line.Substring(prefix.Length).Trim();
                if (string.Equals(payload, "timeout", StringComparison.OrdinalIgnoreCase))
                {
                    completion.TrySetException(new TimeoutException("RS485 bridge timeout."));
                    return;
                }
                try
                {
                    var response = _protocolHandler.ParseResponse(payload);
                    if (PhotonProtocolHandler.MatchesResponse(response, command.PacketId, slot))
                        completion.TrySetResult(response);
                }
                catch (Exception ex) { completion.TrySetException(new FormatException("Malformed Photon reply.", ex)); }
            };
            machine.LineReceived += handler;
            try
            {
                TraceOperation($"TX slot {slot} / packet {command.PacketId:X2}: {command.GCode}");
                machine.SendCommand(command.GCode);
                var clock = Stopwatch.StartNew();
                while (!completion.Task.IsCompleted && clock.ElapsedMilliseconds < 1500)
                {
                    if (!Connected(machine, generation)) throw new InvalidOperationException("Disconnected during Photon request.");
                    await Task.WhenAny(completion.Task, Task.Delay(25));
                }
                if (!Connected(machine, generation)) throw new InvalidOperationException("Disconnected during Photon request.");
                if (!completion.Task.IsCompleted) throw new TimeoutException("No matching Photon response.");
                var reply = await completion.Task;
                TraceOperation($"RX slot {reply.FromAddress} / packet {reply.PacketId:X2}: status 0x{reply.Status:X2}, payload {reply.TextPayload}");
                return reply;
            }
            catch (Exception ex)
            {
                TraceOperation($"RX slot {slot} / packet {command.PacketId:X2}: {ex.Message}");
                throw;
            }
            finally { machine.LineReceived -= handler; }
        }
        private async Task<string> ReadIdAsync(IMachine machine, int generation, byte slot)
        {
            var reply = await ExchangeAsync(machine, generation, _protocolHandler.GenerateGCode(FeederCommands.GetId, slot), slot);
            if (reply.Status != 0 || reply.BinaryPayload.Length != 12)
                throw new InvalidOperationException($"Slot {slot}: invalid ID reply, status 0x{reply.Status:X2}.");
            return reply.TextPayload;
        }

        public async void Discover()
        {
            if (!IsManualSession() || IsBusBusy || IsDiscoveryRunning || !CanDispatchManualRequest()) return;

            var result = await DiscoverCoreAsync(MachineRepo.CurrentMachine,
                Volatile.Read(ref _generation), CancellationToken.None, waitForExistingScan: false);
            if (!result.Successful && !string.IsNullOrWhiteSpace(result.ErrorMessage))
                Status = result.ErrorMessage;
        }

        private async Task<InvokeResult> DiscoverCoreAsync(IMachine machine, int generation,
            CancellationToken cancellation, bool waitForExistingScan)
        {
            if (waitForExistingScan)
                await _discoveryGate.WaitAsync(cancellation);
            else if (!await _discoveryGate.WaitAsync(0))
                return InvokeResult.FromError("Feeder discovery is already running.");

            RaiseCanExecuteChanged();
            try
            {
                var count = SlotsToSearch;
                if (count == 0 || count == 255)
                {
                    Status = "Search 1–254 slots.";
                    return InvokeResult.FromError(Status);
                }

                if (!Connected(machine, generation) || machine.Mode != OperatingMode.Manual)
                    return InvokeResult.FromError("Machine disconnected or no longer in manual mode; discovery incomplete.");

                ManualTestArmed = false;
                SelectedPhotonFeeder = null;
                DiscoveredFeeders.Clear();
                _discoveryStatus.Clear();
                SlotSearchIndex = 0;

                int missing = 0, errors = 0;
                for (int i = 1; i <= count; i++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (!Connected(machine, generation) || machine.Mode != OperatingMode.Manual)
                        return InvokeResult.FromError("Machine disconnected or no longer in manual mode; discovery incomplete.");

                    var slot = (byte)i;
                    SlotSearchIndex = slot;

                    while (true)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (!Connected(machine, generation) || machine.Mode != OperatingMode.Manual)
                            return InvokeResult.FromError("Machine disconnected or no longer in manual mode; discovery incomplete.");

                        if (IsPhotonBusBusy || Volatile.Read(ref _operatorRequestsWaiting) != 0 ||
                            !IsManualIdle(machine))
                        {
                            Status = $"Discovery waiting for machine idle — slot {slot} of {count}.";
                            await Task.Delay(150, cancellation);
                            continue;
                        }

                        string id = null;
                        Exception slotError = null;
                        var result = await OnBusAsync($"Discovery slot {slot}", async (currentMachine, currentGeneration) =>
                        {
                            if (!IsManualIdle(currentMachine))
                                return InvokeResult.FromError("Machine busy; no feeder command sent.");

                            try
                            {
                                id = await ReadIdAsync(currentMachine, currentGeneration, slot);
                                return InvokeResult.Success;
                            }
                            catch (Exception ex)
                            {
                                slotError = ex;
                                return InvokeResult.FromError(ex.Message);
                            }
                        }, requireIdle: true, backgroundDiscovery: true);

                        if (!result.Successful && slotError == null &&
                            (result.ErrorMessage == "Photon bus busy; no command sent." ||
                             result.ErrorMessage == "Machine busy; no feeder command sent."))
                        {
                            await Task.Delay(150, cancellation);
                            continue;
                        }

                        if (!Connected(machine, generation) || machine.Mode != OperatingMode.Manual)
                            return InvokeResult.FromError("Machine disconnected or no longer in manual mode; discovery incomplete.");

                        if (slotError is TimeoutException)
                        {
                            _initialized.TryRemove(slot, out _);
                            missing++;
                            _discoveryStatus[slot] = "Missing / no response in latest scan";
                            Status = $"Slot {slot}: no response";
                        }
                        else if (slotError != null)
                        {
                            _initialized.TryRemove(slot, out _);
                            errors++;
                            _discoveryStatus[slot] = "Unknown / communication error: " + slotError.Message;
                            Status = $"Slot {slot}: {slotError.Message}";
                        }
                        else if (!result.Successful)
                        {
                            _initialized.TryRemove(slot, out _);
                            errors++;
                            _discoveryStatus[slot] = "Unknown / communication error: " + result.ErrorMessage;
                            Status = $"Slot {slot}: {result.ErrorMessage}";
                        }
                        else
                        {
                            if (_initialized.TryGetValue(slot, out var known) &&
                                !string.Equals(id, known, StringComparison.OrdinalIgnoreCase))
                                _initialized.TryRemove(slot, out _);

                            DiscoveredFeeders.Add(new PhotonFeeder { Address = id, Slot = slot });
                            Status = $"Slot {slot}: found {id}";
                        }

                        break;
                    }
                }

                Status = $"Scan complete: {DiscoveredFeeders.Count} found, {missing} no response, {errors} errors. No response is not proof of absence.";
                return errors == 0 ? InvokeResult.Success : InvokeResult.FromError(Status);
            }
            catch (OperationCanceledException)
            {
                return InvokeResult.FromError("Feeder discovery cancelled.");
            }
            finally
            {
                _discoveryGate.Release();
                RaiseCanExecuteChanged();
            }
        }

        public Task<InvokeResult> VerifyFeederIdentityAsync(byte slot, string id)
        {
            if (slot == 0 || slot == 255 || !PhotonProtocolHandler.IsFeederId(id))
                return Task.FromResult(InvokeResult.FromError("Invalid slot or feeder ID."));
            if (!IsManualIdle())
                return Task.FromResult(InvokeResult.FromError("Machine must be idle in Manual mode."));
            return OnBusAsync($"Verify slot {slot} ({id})", async (machine, generation) =>
            {
                var actual = await ReadIdAsync(machine, generation, slot);
                if (string.Equals(actual, id, StringComparison.OrdinalIgnoreCase))
                    return InvokeResult.Success;
                _initialized.TryRemove(slot, out _);
                return InvokeResult.FromError($"Feeder identity mismatch: expected {id}, received {actual}.");
            });
        }

        public Task<InvokeResult> InitializeFeederAsync(byte slot, string id)
        {
            if (slot == 0 || slot == 255 || !PhotonProtocolHandler.IsFeederId(id))
                return Task.FromResult(InvokeResult.FromError("Invalid slot or 12-byte feeder ID."));
            if (_uncertain.ContainsKey(slot)) return Task.FromResult(InvokeResult.FromError("Tape position uncertain; reconcile physically first."));
            return OnBusAsync($"Initialize slot {slot} ({id})", async (machine, generation) =>
            {
                _initialized.TryRemove(slot, out _);
                for (int attempt = 1; attempt <= 3; attempt++)
                {
                    try
                    {
                        var actual = await ReadIdAsync(machine, generation, slot);
                        if (!string.Equals(actual, id, StringComparison.OrdinalIgnoreCase))
                            return InvokeResult.FromError($"Wrong feeder: expected {id}, found {actual}.");
                        var reply = await ExchangeAsync(machine, generation, _protocolHandler.GenerateGCode(FeederCommands.Initialize, slot, id), slot);
                        if (reply.Status != 0 || reply.BinaryPayload.Length != 12 || !string.Equals(reply.TextPayload, id, StringComparison.OrdinalIgnoreCase))
                            return InvokeResult.FromError($"Initialization rejected or ID mismatch, status 0x{reply.Status:X2}.");
                        _initialized[slot] = id;
                        return InvokeResult.Success;
                    }
                    catch (TimeoutException) when (attempt < 3) { TraceOperation($"Initialization attempt {attempt} of 3 timed out; retrying identity/initialization only."); await Task.Delay(100); }
                }
                return InvokeResult.FromError("Initialization not confirmed.");
            });
        }

        public Task<InvokeResult> AdvanceFeed(byte slot, double mm, string id = null) => MoveAsync(slot, mm, id, FeederCommands.MoveFeedForward);
        public Task<InvokeResult> RetractFeed(byte slot, double mm, string id = null) => MoveAsync(slot, mm, id, FeederCommands.MoveFeedBackward);
        private Task<InvokeResult> MoveAsync(byte slot, double mm, string id, FeederCommands direction)
        {
            if (slot == 0 || slot == 255 || !PhotonProtocolHandler.TryEncodeDistance(mm, out var distance))
                return Task.FromResult(InvokeResult.FromError("Invalid slot or distance; use 0.1–25.5 mm in 0.1 mm increments."));
            if (id == null) _initialized.TryGetValue(slot, out id);
            if (!IsInitialized(slot, id)) return Task.FromResult(InvokeResult.FromError("Feeder not initialized for this ID, or tape position uncertain."));
            return OnBusAsync($"{direction} slot {slot} ({id}), {mm:0.0} mm", async (machine, generation) =>
            {
                if (!IsInitialized(slot, id)) return InvokeResult.FromError("Feeder not initialized or tape position uncertain.");
                var actual = await ReadIdAsync(machine, generation, slot);
                if (!string.Equals(actual, id, StringComparison.OrdinalIgnoreCase))
                {
                    _initialized.TryRemove(slot, out _);
                    return InvokeResult.FromError($"Wrong feeder: expected {id}, found {actual}.");
                }
                // A dispatched physical move is never retried.
                _uncertain[slot] = true;
                try
                {
                    var reply = await ExchangeAsync(machine, generation, _protocolHandler.GenerateGCode(direction, slot, new byte[] { distance }), slot);
                    if (reply.Status != 0 || reply.BinaryPayload.Length != 2)
                        return InvokeResult.FromError($"Move not confirmed, status 0x{reply.Status:X2}; tape position uncertain.");
                    var expectedMs = (reply.BinaryPayload[0] << 8) | reply.BinaryPayload[1];
                    Status = $"Slot {slot}: move acknowledged; feeder reports {expectedMs} ms, awaiting feed status.";
                    var clock = Stopwatch.StartNew();
                    while (clock.ElapsedMilliseconds < expectedMs)
                    {
                        if (!Connected(machine, generation)) throw new InvalidOperationException("Disconnected while feeding.");
                        await Task.Delay(Math.Min(100, Math.Max(1, expectedMs - (int)clock.ElapsedMilliseconds)));
                    }
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        try
                        {
                            var replyStatus = await ExchangeAsync(machine, generation, _protocolHandler.GenerateGCode(FeederCommands.MoveFeedStatus, slot), slot);
                            if (replyStatus.Status == 0 && replyStatus.BinaryPayload.Length == 0)
                            {
                                _uncertain.TryRemove(slot, out _);
                                return InvokeResult.Success;
                            }
                            if (replyStatus.Status != 4) return InvokeResult.FromError($"Feed status 0x{replyStatus.Status:X2}; tape position uncertain.");
                        }
                        catch (TimeoutException) { TraceOperation($"Feed status poll {attempt + 1} of 3 timed out; not resending movement."); }
                        await Task.Delay(100);
                    }
                    return InvokeResult.FromError("Feed completion not confirmed; tape position uncertain. Inspect and reconcile.");
                }
                catch (Exception ex) { return InvokeResult.FromError(ex.Message + " Tape position uncertain; inspect and reconcile."); }
            });
        }

        private async Task TestSelectedAsync(FeederCommands command)
        {
            bool move = command == FeederCommands.MoveFeedForward || command == FeederCommands.MoveFeedBackward;
            if (move ? !CanMove() : !CanTest()) return;
            if (!CanDispatchManualRequest()) return;
            var slot = (byte)SelectedPhotonFeeder.Slot;
            var id = SelectedPhotonFeeder.Address;
            var mm = ManualDistance;
            InvokeResult result;
            if (command == FeederCommands.Initialize) result = await InitializeFeederAsync(slot, id);
            else if (move) result = await MoveAsync(slot, mm, id, command);
            else result = await OnBusAsync($"Identify slot {slot} ({id})", async (machine, generation) =>
            {
                if (!string.Equals(await ReadIdAsync(machine, generation, slot), id, StringComparison.OrdinalIgnoreCase))
                    return InvokeResult.FromError("Feeder identity changed.");
                var reply = await ExchangeAsync(machine, generation, _protocolHandler.GenerateGCode(command, 255, id), slot);
                return reply.Status == 0 && reply.BinaryPayload.Length == 0 ? InvokeResult.Success : InvokeResult.FromError($"Identify rejected, status 0x{reply.Status:X2}.");
            });
            if (!result.Successful)
            {
                ManualTestArmed = false;
                Status = result.ErrorMessage;
            }
        }

        private ObservableCollection<PhotonFeeder> _discoveredFeeders = new ObservableCollection<PhotonFeeder>();
        public ObservableCollection<PhotonFeeder> DiscoveredFeeders
        {
            get => _discoveredFeeders;
            set => Set(ref _discoveredFeeders, value);
        }

        PhotonFeeder _selectedPhotonFeeder;
        public PhotonFeeder SelectedPhotonFeeder
        {
            get => _selectedPhotonFeeder;
            set { if (ReferenceEquals(_selectedPhotonFeeder, value)) return; Set(ref _selectedPhotonFeeder, value); ManualTestArmed = false; RaiseCanExecuteChanged(); }
        }

        private byte _slotsToSearch = 50;
        public byte SlotsToSearch
        {
            get => _slotsToSearch;
            set => Set(ref _slotsToSearch, value);
        }

        private byte _searchIndex;
        public byte SlotSearchIndex
        {
            get => _searchIndex;
            set => Set(ref _searchIndex, value);
        }

        public event EventHandler<string> OperationMessage;
        private void TraceOperation(string message)
        {
            // Observers are diagnostic only; they must never affect bus behavior.
            var observers = OperationMessage;
            if (observers == null) return;
            foreach (EventHandler<string> observer in observers.GetInvocationList())
            {
                try { observer(this, message); }
                catch (Exception ex) { Debug.WriteLine(ex); }
            }
        }

        private string _status;
        public string Status
        {
            get => _status;
            set
            {
                Set(ref _status, value);
                if (!string.IsNullOrWhiteSpace(value)) TraceOperation(value);
            }
        }

        private string _selectedAutoFeederTemplateId = "-1";
        public string SelectedAutoFeederTemplateId
        {
            get => _selectedAutoFeederTemplateId;
            set
            {
                Set(ref _selectedAutoFeederTemplateId, value);
            }
        }

        List<AutoFeederTemplateSummary> _autoFeederTemplates;
        public List<AutoFeederTemplateSummary> AutoFeederTemplates
        {
            get => _autoFeederTemplates;
            set => Set(ref _autoFeederTemplates, value);
        }

        public RelayCommand<int> NextPartCommand { get; }
        public RelayCommand DiscoverFeedersCommand { get; }
        public RelayCommand AddFeederCommand { get; }
    }
}
