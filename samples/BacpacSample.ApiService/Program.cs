using Microsoft.Data.SqlClient;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/products", async (IConfiguration configuration, CancellationToken cancellationToken) =>
{
    var databaseName = configuration["DATABASE_NAME"] ?? "productsdb";
    var connectionString = configuration.GetConnectionString(databaseName)
        ?? throw new InvalidOperationException($"Missing connection string for {databaseName}.");

    try
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand("SELECT Id, Name, Price FROM dbo.Products ORDER BY Id", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var products = new List<Product>();
        while (await reader.ReadAsync(cancellationToken))
        {
            products.Add(new Product(reader.GetInt32(0), reader.GetString(1), reader.GetDecimal(2)));
        }

        return Results.Ok(products);
    }
    catch (SqlException ex) when (ex.Number == 208)
    {
        return Results.Ok(new { message = "Products table not found. Run restore-bacpac first." });
    }
});

app.Run();

record Product(int Id, string Name, decimal Price);
