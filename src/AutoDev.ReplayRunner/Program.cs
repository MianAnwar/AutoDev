using AutoDev.Observability;
using AutoDev.ReplayRunner;
using AutoDev.Workflows.Hosting;
using Microsoft.Extensions.Options;

// autodev-replay-runner (spec Sections 4.8 and 11.6): a service in the VNet with a read-only namespace key, codec
// access and no internet egress. CI asks it to replay the bundled Workflows assembly against recent histories; it
// answers only pass or fail plus history IDs.
var builder = WebApplication.CreateBuilder(args);
builder.AddAutoDevObservability("autodev-replay-runner");
bool production = string.Equals(builder.Configuration["AutoDev:Mode"], "Production", StringComparison.OrdinalIgnoreCase);
builder.Services.AddSingleton<IValidateOptions<TemporalHostOptions>>(new TemporalHostOptionsValidator(production));
builder.Services.AddOptions<TemporalHostOptions>().Bind(builder.Configuration.GetSection("AutoDev:Replay:Temporal")).ValidateOnStart();
builder.Services.AddSingleton<ReplayService>();

var app = builder.Build();
app.MapAutoDevHealth();
// TODO(spec §4.8): authenticate the CI caller (workload identity from the protected GitHub Environment) before replaying.
app.MapPost("/replay", async (ReplayRequest request, ReplayService replay, CancellationToken ct) =>
    ReplayService.Types.ContainsKey(request.WorkflowType)
        ? Results.Ok(await replay.ReplayAsync(request, ct))
        : Results.BadRequest(new { error = "unknown_workflow_type" }));
// TODO(spec §4.8): accept the CI-built workflow assembly (signed, hash-pinned, loaded into an isolated context) instead of
// only the bundled one; until then the runner image is rebuilt per orchestrator PR.
await app.RunAsync();
