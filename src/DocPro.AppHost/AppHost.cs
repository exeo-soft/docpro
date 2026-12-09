var builder = DistributedApplication.CreateBuilder(args);

// PostgreSQL in a Linux container, with a persistent volume so development data survives
// AppHost restarts.
var postgres = builder.AddPostgres("postgres")
    .WithLifetime(ContainerLifetime.Persistent)
    .WithDataVolume()
    .WithPgAdmin()
    .WithPgWeb();

var docproDb = postgres.AddDatabase("docpro");

builder.AddProject<Projects.DocPro_Web>("web")
    .WithReference(docproDb)
    .WaitFor(docproDb)
    .WithExternalHttpEndpoints();

await builder.Build().RunAsync();
