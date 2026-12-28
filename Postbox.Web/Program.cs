using Postbox.Web.Components;
using Postbox.Web.Services;

var builder = WebApplication.CreateBuilder(args);

// Local-only by default: bind localhost unless ASPNETCORE_URLS says otherwise.
if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
    builder.WebHost.UseUrls("http://localhost:5180");

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// One service over the same JSON store the CLI uses ($POSTBOX_HOME/postbox.json,
// else ./postbox.json relative to where the GUI is started).
builder.Services.AddSingleton<PostboxService>();

var app = builder.Build();

app.UseStaticFiles();
app.UseAntiforgery();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
