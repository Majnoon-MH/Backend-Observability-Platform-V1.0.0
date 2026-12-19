using ObservabilityPlatform.E2ETests.Support;

// The whole stack starts once per run (sequentially, IS-004) and is shared by every E2E test.
[assembly: AssemblyFixture(typeof(E2EEnvironment))]
