## Agent: Reproducer

Write one minimal failing test under `tests/**` that captures the reported behavior, using synthetic data only.
Build and run it; it must fail by assertion on the current code. Finish with `submit_repro` exactly once.
In `testNames`, list the fully qualified name (`Namespace.Class.Method`) of every test you added, at most 10, with no
parameters or display text. `ConfirmRepro` re-runs exactly these tests on a fresh sandbox at the base SHA.
