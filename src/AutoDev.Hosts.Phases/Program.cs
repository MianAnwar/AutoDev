using AutoDev.Contracts;
using AutoDev.Observability;
using AutoDev.Workflows;
using AutoDev.Workflows.Hosting;
using Microsoft.AspNetCore.Builder;

// autodev-phases (spec Sections 4.8 and 11.5): the seven phase workflows and the operations workflows on autodev.phases,
// in Worker Deployment "autodev-phases". Phase types are Pinned; this deployment may ship daily.
var builder = WebApplication.CreateBuilder(args);
builder.AddAutoDevObservability("autodev-phases");
builder.AddAutoDevWorkflowWorker(TaskQueues.Phases, "autodev-phases", [.. WorkflowSets.Phases, .. WorkflowSets.Operations]);

var app = builder.Build();
app.MapAutoDevHealth();
await app.RunAsync();
