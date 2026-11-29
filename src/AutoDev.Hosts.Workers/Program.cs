using AutoDev.Hosts.Workers;

// AutoDev activity workers (spec Sections 3.1, 10.1 and 11.5). One executable, one Kubernetes deployment per role, chosen
// by AutoDev:Worker:Roles:
//   integrations      -> autodev-integrations    (autodev.integrations)
//   github-write      -> autodev-github-writer   (autodev.github-write)
//   llm               -> autodev-llm-steps       (autodev.llm)
//   agents-explore    -> agent-runner-explore    (autodev.agents.explore)
//   agents-implement  -> agent-runner-implement  (autodev.agents.implement)
//   sandbox           -> sandbox-controller      (autodev.sandbox; also serves the internal attempt API)
//   verify            -> verify-runner           (autodev.verify)
//   finops            -> autodev-finops          (autodev.finops)
// "AutoDev.Hosts.Workers check --AutoDev:Worker:Roles=..." validates the configuration and the DI wiring and exits.
return await WorkerHost.RunAsync(args);
