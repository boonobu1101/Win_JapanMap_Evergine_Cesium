using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Win_AirMap.Fr24Relay;

var options = Fr24RelayOptions.FromArgs(args);
var builder = WebApplication.CreateBuilder();

builder.WebHost.UseUrls(options.ListenUrl);
builder.Services.AddSingleton(options);
builder.Services.AddSingleton<Fr24SnapshotCache>();
builder.Services.AddHostedService<Fr24RelayWorker>();

var app = builder.Build();

app.MapGet("/", (Fr24SnapshotCache cache) => cache.GetStatus());
app.MapGet("/api/health", (Fr24SnapshotCache cache) => cache.GetStatus());
app.MapGet("/api/fr24/latest", (Fr24SnapshotCache cache) => cache.GetSnapshot());

await app.RunAsync().ConfigureAwait(false);
