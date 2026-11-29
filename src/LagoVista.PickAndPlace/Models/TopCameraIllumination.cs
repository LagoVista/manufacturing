using System;
using System.Diagnostics;
using System.Threading;

namespace LagoVista.PickAndPlace.Models
{
    /// <summary>
    /// Exclusive, bounded host permission to energize the position-camera LED.
    /// The command callback must be synchronous, thread-safe, and must not
    /// block on the UI dispatcher. A submitted OFF is not physical feedback.
    /// The caller owns command acknowledgement and fresh-frame settling.
    /// </summary>
    public sealed class TopCameraIllumination
    {
        private readonly object _gate = new object();
        private readonly Action<bool> _command;
        private Lease _active;
        private Exception _offFault;
        private readonly TimeSpan _idleTimeout;
        private Timer _idleTimer;

        public TopCameraIllumination(Action<bool> command, TimeSpan? idleTimeout = null)
        {
            _command = command ?? throw new ArgumentNullException(nameof(command));
            _idleTimeout = idleTimeout ?? TimeSpan.Zero;
            if (_idleTimeout < TimeSpan.Zero || _idleTimeout.TotalMilliseconds > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(idleTimeout));
        }

        private void CancelIdleTimer()
        {
            _idleTimer?.Dispose();
            _idleTimer = null;
        }

        private void StartIdleTimer()
        {
            CancelIdleTimer();
            Timer timer = null;
            timer = new Timer(_ =>
            {
                lock (_gate)
                {
                    if (!ReferenceEquals(_idleTimer, timer)) return;
                    CancelIdleTimer();
                    try { _command(false); }
                    catch (Exception ex) { _offFault = ex; }
                }
            }, null, _idleTimeout, Timeout.InfiniteTimeSpan);
            _idleTimer = timer;
        }

        // Refresh only an existing viewing window, not the acquisition watchdog.
        public void RecordActivity()
        {
            lock (_gate)
            {
                if (_idleTimer != null) StartIdleTimer();
            }
        }

        public void Preview()
        {
            using (Begin(true, TimeSpan.FromMinutes(5))) { }
        }

        // Passive profile changes must not extinguish or extend an idle preview.
        public void ProfileChanged()
        {
            lock (_gate)
            {
                if (_active != null) Stop();
            }
        }

        public Lease Begin(bool requested, TimeSpan maximum, CancellationToken cancellation = default)
        {
            if (maximum <= TimeSpan.Zero || maximum.TotalMilliseconds > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(maximum));

            Lease lease;
            lock (_gate)
            {
                cancellation.ThrowIfCancellationRequested();
                if (_active != null)
                    throw new InvalidOperationException("Top-camera illumination is already in use.");
                if (_offFault != null)
                    throw new InvalidOperationException("Top-camera OFF previously failed. Explicitly switch OFF before starting another acquisition.", _offFault);

                CancelIdleTimer();
                lease = new Lease(this, requested, maximum, cancellation);
                _active = lease;
                try
                {
                    // The watchdog and ON/OFF commands serialize. An old
                    // timer cannot revoke or energize a newer permission.
                    lease.Timer = new Timer(_ => End(lease, EndReason.Timeout),
                        null, maximum, Timeout.InfiniteTimeSpan);
                    _command(requested);
                }
                catch (Exception ex)
                {
                    End(lease, EndReason.Failed);
                    if (lease.OffError != null)
                        throw new AggregateException("Top-camera light start and cleanup failed.", ex, lease.OffError);
                    throw;
                }
            }

            // Register and dispose outside the lock; a cancellation callback
            // may already be executing and need the same lock to submit OFF.
            try
            {
                lease.Registration = cancellation.Register(() => End(lease, EndReason.Cancelled));
                lease.ThrowIfInvalid();
                return lease;
            }
            catch
            {
                lease.Abort();
                throw;
            }
        }

        /// <summary>Revoke any permission; also submit OFF when already idle.</summary>
        public void Stop()
        {
            lock (_gate)
            {
                CancelIdleTimer();
                if (_active == null)
                {
                    try
                    {
                        _command(false);
                        _offFault = null;
                    }
                    catch (Exception ex)
                    {
                        _offFault = ex;
                        throw;
                    }
                }
                else
                {
                    var lease = _active;
                    End(lease, EndReason.Stopped);
                    if (lease.OffError != null)
                        throw new InvalidOperationException("Top-camera OFF command failed.", lease.OffError);
                }
            }
        }

        private void End(Lease lease, EndReason reason)
        {
            lock (_gate)
            {
                if (!ReferenceEquals(_active, lease))
                    return;
                lease.Reason = reason;
                lease.Timer?.Dispose();
                try
                {
                    if (reason == EndReason.Completed && lease.Requested && _idleTimeout > TimeSpan.Zero)
                        StartIdleTimer();
                    else
                        _command(false);
                }
                catch (Exception ex)
                {
                    // A watchdog callback must never crash the process. Retain
                    // the failure for the acquisition owner to report.
                    lease.OffError = ex;
                    _offFault = ex;
                }
                finally
                {
                    _active = null;
                }
            }
        }

        public sealed class Acquisition : IAsyncDisposable
        {
            private readonly Lease _lease;
            private readonly Func<System.Threading.Tasks.Task> _waitForCommand;
            private int _disposed;

            public Acquisition(Lease lease, Func<System.Threading.Tasks.Task> waitForCommand)
            {
                _lease = lease;
                _waitForCommand = waitForCommand;
            }

            public void ThrowIfInvalid() => _lease.ThrowIfInvalid();

            public async System.Threading.Tasks.ValueTask DisposeAsync()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
                _lease.Dispose();
                await _waitForCommand();
            }
        }

        internal enum EndReason { Active, Completed, Stopped, Cancelled, Timeout, Failed }

        public sealed class Lease : IDisposable
        {
            private readonly TopCameraIllumination _owner;
            private readonly Stopwatch _elapsed = Stopwatch.StartNew();
            private readonly TimeSpan _maximum;
            private readonly CancellationToken _cancellation;
            internal bool Requested { get; }
            internal Timer Timer;
            internal CancellationTokenRegistration Registration;
            internal EndReason Reason { get; set; }
            public Exception OffError { get; internal set; }

            internal Lease(TopCameraIllumination owner, bool requested, TimeSpan maximum, CancellationToken cancellation)
            {
                _owner = owner;
                Requested = requested;
                _maximum = maximum;
                _cancellation = cancellation;
            }

            /// <summary>Check before accepting an observation or issuing a vision-derived move.</summary>
            public void ThrowIfInvalid()
            {
                lock (_owner._gate)
                {
                    if (_cancellation.IsCancellationRequested)
                        _owner.End(this, EndReason.Cancelled);
                    else if (_elapsed.Elapsed >= _maximum)
                        _owner.End(this, EndReason.Timeout);

                    if (OffError != null)
                        throw new InvalidOperationException("Top-camera OFF command failed.", OffError);
                    if (Reason == EndReason.Timeout)
                        throw new TimeoutException("Top-camera illumination window expired; discard the observation.");
                    if (Reason == EndReason.Cancelled)
                        throw new OperationCanceledException(_cancellation);
                    if (Reason != EndReason.Active || !ReferenceEquals(_owner._active, this))
                        throw new InvalidOperationException("Top-camera illumination permission was revoked.");
                }
            }

            public void Abort()
            {
                _owner.End(this, EndReason.Failed);
                Registration.Dispose();
                if (OffError != null)
                    throw new InvalidOperationException("Top-camera OFF command failed.", OffError);
            }

            public void Dispose()
            {
                _owner.End(this, _cancellation.IsCancellationRequested ? EndReason.Cancelled :
                    _elapsed.Elapsed >= _maximum ? EndReason.Timeout : EndReason.Completed);
                Registration.Dispose();
                if (OffError != null)
                    throw new InvalidOperationException("Top-camera OFF command failed.", OffError);
            }
        }
    }
}
