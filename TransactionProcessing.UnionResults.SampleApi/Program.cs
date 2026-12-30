using TransactionProcessing.UnionResults;
using TransactionProcessing.UnionResults.AspNetCore;
using UnionResults = TransactionProcessing.UnionResults.Results;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddUnionResults();
builder.Services.AddOpenApi();
var app = builder.Build();
app.UseExceptionHandler();
var api = app.MapGroup("/api").AddUnionResultFilter();
api.MapGet("/items/{id:int}", GetItem)
    .ProducesUnionResult<Item>();
api.MapPost("/items", () => TypedResults.Created("/api/items/43", new Item(43, "Created")));
api.MapDelete("/items/{id:int}", DeleteItem)
    .ProducesUnionResult();
app.MapOpenApi();
app.Run();

static Result<Item> GetItem(int id)
{
    if (id <= 0)
        return UnionResults.Invalid("Item ID must be positive.");

    if (id != 42)
        return UnionResults.NotFound("Item does not exist.");

    return UnionResults.Success(new Item(id, "Example"));
}

static Result DeleteItem(int id)
{
    if (id <= 0)
        return UnionResults.Invalid("Item ID must be positive.");

    if (id != 42)
        return UnionResults.NotFound("Item does not exist.");

    return UnionResults.Success();
}

internal sealed record Item(int Id, string Name);
