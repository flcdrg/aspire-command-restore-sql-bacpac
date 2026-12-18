var builder = DistributedApplication.CreateBuilder(args);

// Containers are ephemeral for repeatable demos. Add a persistent lifetime and volume
// explicitly if you want database contents to survive AppHost shutdown.
var sql = builder.AddSqlServer("sql");
var db = sql.AddDatabase("productsdb").WithRestoreBacpacCommand("bacpacs/sample.bacpac");

var azsql = builder.AddAzureSqlServer("azuresql").RunAsContainer();
var azdb = azsql.AddDatabase("azureproductsdb").WithRestoreBacpacCommand("bacpacs/sample.bacpac");

var azsql2 = builder.AddAzureSqlServer("azuresql2").RunAsContainer(container =>
{
  container.WithImageRegistry("mcr.microsoft.com")
            .WithImage("mssql/azure-sql-db-server", "latest");
});
var azdb2 = azsql2.AddDatabase("azureproductsdb2").WithRestoreBacpacCommand("bacpacs/sample.bacpac");

// Separate API instances demonstrate dependent stop/restart for each database.
builder.AddDotnetProject("api", "../BacpacSample.ApiService/BacpacSample.ApiService.csproj")
    .WithHttpEndpoint(env: "ASPNETCORE_HTTP_PORTS")
    .WithReference(db).WaitFor(db)
    .WithEnvironment("DATABASE_NAME", "productsdb");
builder.AddDotnetProject("azure-api", "../BacpacSample.ApiService/BacpacSample.ApiService.csproj")
    .WithHttpEndpoint(env: "ASPNETCORE_HTTP_PORTS")
    .WithReference(azdb).WaitFor(azdb)
    .WithEnvironment("DATABASE_NAME", "azureproductsdb");
builder.AddDotnetProject("azure-api-2", "../BacpacSample.ApiService/BacpacSample.ApiService.csproj")
    .WithHttpEndpoint(env: "ASPNETCORE_HTTP_PORTS")
    .WithReference(azdb2).WaitFor(azdb2)
    .WithEnvironment("DATABASE_NAME", "azureproductsdb2");

builder.Build().Run();
