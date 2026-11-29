// The time-skipping test environment is not thread-safe: run every test of this assembly serially (spec Section 11.6).
[assembly: CollectionBehavior(CollectionBehavior.CollectionPerAssembly)]
