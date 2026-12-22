namespace Paperdoll.Core.Tests;

/// <summary>Tests that run one at a time, after all the others.</summary>
[CollectionDefinition(nameof(RunsAlone), DisableParallelization = true)]
public sealed class RunsAlone;
