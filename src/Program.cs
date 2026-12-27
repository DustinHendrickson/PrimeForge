using PrimeForge;
using Microsoft.Extensions.FileProviders;
using Neo4j.Driver;

var builder = WebApplication.CreateBuilder(args);
var demo = DemoMode.IsOn(builder.Configuration);
if (demo) DemoMode.Configure(builder);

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
// Every run marks the ids it writes, so a graph that outlives the process never mistakes a new referent for an old one
builder.Services.AddSingleton(_ => new DiscourseStore(DiscourseStore.NewRun()));
// Readings nobody has settled are kept beside the graph, and last as long as it does
builder.Services.AddSingleton(services => new InterpretationStore(
    services.GetRequiredService<ISemanticEdgeRepository>() is not InMemorySemanticEdgeRepository && DataFolder.Resolve(builder.Configuration) is { } folder
        ? Path.Combine(folder, "interpretations.jsonl") : null));
builder.Services.AddSingleton<InterpretationService>();
builder.Services.AddSingleton<IdentityService>();
builder.Services.AddSingleton<IReadingService, ReadingService>();
builder.Services.AddSingleton<IQuestionAnswerer, QuestionAnswerer>();
builder.Services.AddSingleton<ISidecarService, SidecarService>();

// The demo chat: PrimeForge alone, or beside Claude or a local Ollama model
builder.Services.AddSingleton<ILlmClient, ClaudeLlmClient>();
builder.Services.AddSingleton<ILlmClient, OllamaLlmClient>();
builder.Services.AddSingleton<ChatService>();

// Learning by reading, and a person keeping it honest
builder.Services.AddSingleton<SourceCatalog>();
builder.Services.AddSingleton<ReviewQueue>();
builder.Services.AddSingleton<LibraryService>();
builder.Services.AddSingleton<ReviewService>();
builder.Services.AddSingleton<MediaWikiClient>();
builder.Services.AddSingleton<MoleculeWorkbench>();

// Hebbian reinforcement
builder.Services.AddSingleton<ReinforcementConfig>();
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddSingleton<IReinforcementEngine, ReinforcementEngine>();
// PrimeForge:GraphStore picks where the graph lives:
//   sqlite: one file (PrimeForge:GraphFile, else graph.db in the data folder); nothing to install, survives restarts
//   memory: in this process only; forgotten on exit
//   neo4j (the default outside the demo): a Neo4j server on bolt://localhost:7687
var graphStore = builder.Configuration["PrimeForge:GraphStore"]?.ToLowerInvariant();
var graphFile = graphStore == "sqlite" ? DataFolder.GraphFile(builder.Configuration) : null;
if (graphFile != null)
{
    builder.Services.AddSingleton<ISemanticEdgeRepository>(services =>
        new SqliteSemanticEdgeRepository(services.GetRequiredService<IReinforcementEngine>(), graphFile));
}
else if (graphStore is "memory" or "sqlite")
{
    // sqlite with saving turned off (PrimeForge:DataDirectory empty and no GraphFile) has nowhere to write
    builder.Services.AddSingleton<ISemanticEdgeRepository, InMemorySemanticEdgeRepository>();
}
else
{
    builder.Services.AddSingleton<IDriver>(_ => GraphDatabase.Driver("bolt://localhost:7687", AuthTokens.Basic("neo4j", "password")));
    builder.Services.AddSingleton<ISemanticEdgeRepository, Neo4jSemanticEdgeRepository>();
}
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
if (app.Environment.IsDevelopment() || demo)
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// The web interface (wwwroot), embedded in the assembly so the published app is a single file
var ui = new ManifestEmbeddedFileProvider(typeof(Program).Assembly, "wwwroot");
app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = ui });
app.UseStaticFiles(new StaticFileOptions { FileProvider = ui });

if (!demo) app.UseHttpsRedirection();
app.UseAuthorization();
app.MapControllers();

if (demo) app.Lifetime.ApplicationStarted.Register(() => DemoMode.Announce(app));
app.Run();