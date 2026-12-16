using System.Collections.Concurrent;
using M0LTE.OfdmFm;

namespace M0LTE.OfdmFm.Tests;

/// <summary>
/// A host's worker threads made deterministic for the identity gates: the station calls <see cref="Station.WorkerSynchronize"/>
/// where an inline station would run its jobs, and the callback wakes the real worker threads, waits for them to drain all
/// ready work of this step, and returns. <see cref="Station.StreamSliceHold"/> can put the streams deliberately behind.
/// </summary>
internal sealed class SyncedWorkers : IDisposable
{
    private readonly Station _station;
    private readonly Thread[] _threads;
    private readonly SemaphoreSlim _wake = new(0);
    private readonly ManualResetEventSlim _done = new(false);
    private readonly List<Exception> _errors = [];
    private int _remaining;
    private int _stop;

    public SyncedWorkers(Station station, int workers)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(workers, 1);
        _station = station;
        _threads = new Thread[workers];
        station.WorkerSynchronize = Pump;
        for (int i = 0; i < workers; i++)
        {
            _threads[i] = new Thread(Loop) { IsBackground = true, Name = "synced station worker " + i };
            _threads[i].Start();
        }
    }

    public IReadOnlyList<Exception> Errors
    {
        get
        {
            lock (_errors)
            {
                return [.. _errors];
            }
        }
    }

    private void Loop()
    {
        while (true)
        {
            try
            {
                _wake.Wait();
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            if (Volatile.Read(ref _stop) != 0)
            {
                return;
            }

            try
            {
                while (Volatile.Read(ref _stop) == 0 && _station.RunOne())
                {
                }
            }
            catch (Exception e)
            {
                lock (_errors)
                {
                    _errors.Add(e);
                }
            }

            if (Interlocked.Decrement(ref _remaining) == 0)
            {
                _done.Set();
            }
        }
    }

    private void Pump()
    {
        if (Volatile.Read(ref _stop) != 0 || !_station.HasWork)
        {
            return;
        }

        _done.Reset();
        Volatile.Write(ref _remaining, _threads.Length);
        for (int i = 0; i < _threads.Length; i++)
        {
            _wake.Release();
        }

        _done.Wait();
    }

    public void Dispose()
    {
        Volatile.Write(ref _stop, 1);
        for (int i = 0; i < _threads.Length; i++)
        {
            _wake.Release();
        }

        foreach (Thread thread in _threads)
        {
            thread.Join(TimeSpan.FromSeconds(30));
        }

        _station.WorkerSynchronize = null;
        _wake.Dispose();
        _done.Dispose();
    }
}
