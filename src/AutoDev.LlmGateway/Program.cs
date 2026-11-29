using AutoDev.LlmGateway;
using AutoDev.LlmGateway.Proxy;
using AutoDev.Observability;

// autodev-llm-gateway (spec Sections 7.7, 9.1 and 10.3): priority lanes and token buckets in front of the Claude API,
// credential injection, metadata-only logging and spend-limit pass-through.
TelemetryGuards.FailIfAnthropicOtelVariablesPresent(Environment.GetEnvironmentVariables());

var builder = WebApplication.CreateBuilder(args);
builder.AddAutoDevObservability("autodev-llm-gateway");
builder.Services.AddAutoDevLlmGateway(builder.Configuration);

var app = builder.Build();
app.MapAutoDevHealth();
app.MapReverseProxy(proxy => proxy.UseMiddleware<AdmissionMiddleware>());
await app.RunAsync();
