// The time-skipping test environment is not thread-safe: one collection for the whole assembly runs every test
// serially (spec Section 11.6).
[assembly: CollectionBehavior(CollectionBehavior.CollectionPerAssembly)]
