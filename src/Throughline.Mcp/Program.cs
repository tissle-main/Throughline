using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Throughline.Mcp;

// throughline-mcp [шлях]: шлях до документа — тека .throughline/ чи файл *.throughline.yaml.
// Без аргументу — змінна THROUGHLINE_DOC, інакше .throughline у поточній теці.
var path = args.FirstOrDefault() ?? Environment.GetEnvironmentVariable("THROUGHLINE_DOC") ?? ".throughline";

var builder = Host.CreateApplicationBuilder(args);
// stdout belongs to the protocol: every log goes to stderr.
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Services.AddSingleton(new DocumentSource(Path.GetFullPath(path)));
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithToolsFromAssembly();
await builder.Build().RunAsync();
