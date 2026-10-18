using PrimeForge;
using Neo4j.Driver;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllers()
    // Activation can be -Infinity for never-accessed edges
    .AddJsonOptions(o => o.JsonSerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Register services
builder.Services.AddSingleton<INormalizer, Normalizer>();
builder.Services.AddSingleton<ITokenizer, Tokenizer>();
builder.Services.AddSingleton<ISyntaxParser, SyntaxParser>();
builder.Services.AddSingleton<IRgTreeBuilder, RgTreeBuilder>();
builder.Services.AddSingleton<IPrimeScriptRepository, PrimeScriptRepository>();
builder.Services.AddSingleton<IScriptEngine, ScriptEngine>();
builder.Services.AddSingleton<ISemanticCompiler, SemanticCompiler>();
builder.Services.AddSingleton<IProvenanceRecorder, ProvenanceRecorder>();
builder.Services.AddSingleton<IQueryService, QueryService>();
builder.Services.AddSingleton<IGroundingPayloadBuilder, GroundingPayloadBuilder>();
builder.Services.AddSingleton<DiscourseStore>();
builder.Services.AddSingleton<IReadingService, ReadingService>();

// Hebbian reinforcement
builder.Services.AddSingleton<ReinforcementConfig>();
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddSingleton<IReinforcementEngine, ReinforcementEngine>();
builder.Services.AddSingleton<IDriver>(_ => GraphDatabase.Driver("bolt://localhost:7687", AuthTokens.Basic("neo4j", "password")));
builder.Services.AddSingleton<ISemanticEdgeRepository, Neo4jSemanticEdgeRepository>();
builder.Services.AddSingleton<ISemanticGraphService, SemanticGraphService>();
builder.Services.AddSingleton<ISpreadingActivationEngine, SpreadingActivationEngine>();

var app = builder.Build();

try
{
    await app.Services.GetRequiredService<ISemanticEdgeRepository>().EnsureSchemaAsync();
}
catch (Exception ex)
{
    app.Logger.LogWarning(ex, "Could not create Neo4j constraints/indexes; continuing without them");
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseAuthorization();
app.MapControllers();

app.Run();