using AutoDev.Contracts;
using AutoDev.Observability;
using AutoDev.Workflows;
using AutoDev.Workflows.Hosting;
using Microsoft.AspNetCore.Builder;

// autodev-orchestrator (spec Sections 4.8 and 11.5): CaseWorkflow, HumanGateWorkflow and RepoCoordinatorWorkflow on
// autodev.orchestration, in Worker Deployment "autodev-orchestrator". It ships rarely, behind the replay gate.
var builder = WebApplication.CreateBuilder(args);
builder.AddAutoDevObservability("autodev-orchestrator");
builder.AddAutoDevWorkflowWorker(TaskQueues.Orchestration, "autodev-orchestrator", WorkflowSets.Orchestration);

var app = builder.Build();
app.MapAutoDevHealth();
await app.RunAsync();
