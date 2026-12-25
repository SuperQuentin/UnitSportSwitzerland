using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The tests whose code waits on timers or on the shared thread pool, or that measure a speed (#2789). xUnit runs this
/// collection by itself, after all the others: beside them, the tests that compute on every core hold the pool's threads,
/// and a <c>Task.Run</c> of the code under test can wait longer than any sensible time limit before it even starts.
/// </summary>
[CollectionDefinition(Collection, DisableParallelization = true)]
public class TimingTests
{
    public const string Collection = "timing";
}
