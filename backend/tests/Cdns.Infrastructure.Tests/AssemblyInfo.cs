using Xunit;

// Sync tests share one real Postgres database (cdns_test); running classes in
// parallel lets one class's cleanup delete another's rows mid-test.
[assembly: CollectionBehavior(DisableTestParallelization = true)]