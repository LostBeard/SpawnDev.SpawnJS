using SpawnDev.SpawnJS.JSObjects;

namespace SpawnDev.SpawnJS.Toolbox
{
    /// <summary>
    /// Workers of a page that read files for another scope of its origin: <see cref="OPFSRangeReader.LendWorkersAsync"/>. The page keeps this as long as it wants to lend them.
    /// </summary>
    public sealed class OPFSLentWorkers : IDisposable
    {
        private readonly List<Worker> _workers;
        private readonly TaskCompletionSource _end = new();
        private bool _disposed;

        /// <summary>To the workers. Transfer it to the scope that borrows them.</summary>
        public MessagePort Port { get; }
        /// <summary>The name of the Web Lock that the page holds while it lends: whoever gets that lock knows that the page is gone.</summary>
        public string Lock { get; } = $"opfs-lent-workers-{Guid.NewGuid():N}";

        internal OPFSLentWorkers(List<Worker> workers, MessagePort port)
        {
            (_workers, Port) = (workers, port);
            foreach (var worker in workers) worker.OnError += OnWorkerError;
        }

        /// <summary>Done when the lock is held.</summary>
        internal async Task HoldAsync()
        {
            var held = new TaskCompletionSource();
            _ = KeepAsync();
            await held.Task;

            async Task KeepAsync()
            {
                try
                {
                    using var locks = SpawnJSRuntime.Instance!.Get<LockManager>("navigator.locks");
                    await locks.Request(Lock, () => { held.TrySetResult(); return _end.Task; });
                }
                catch (Exception ex) { held.TrySetException(ex); }
            }
        }

        // A worker that did not start (a content security policy without blob: workers): the other side goes on without
        private void OnWorkerError(Event error)
        {
            using var _ = error;
            Dispose();
        }

        /// <summary>Ends the workers. Reads that are running are done by the other side in another way.</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var worker in _workers) { worker.OnError -= OnWorkerError; worker.Terminate(); worker.Dispose(); }
            Port.Dispose();
            _end.TrySetResult();
        }
    }
}
