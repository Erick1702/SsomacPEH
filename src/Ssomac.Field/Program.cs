using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using MudBlazor.Services;
using Ssomac.Field;
using Ssomac.Field.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

var apiUrl = builder.Configuration["ApiBaseUrl"]!;

builder.Services.AddMudServices();

// Todo Singleton: IHttpClientFactory crea los handlers en otro "scope",
// y con servicios Scoped el handler vería una sesión distinta a la de la UI.
builder.Services.AddSingleton<IOfflineStore, OfflineStore>();
builder.Services.AddSingleton<AuthService>();
builder.Services.AddSingleton<ConnectivityService>();
builder.Services.AddSingleton<CatalogoService>();
builder.Services.AddSingleton<RelojService>();
builder.Services.AddSingleton<RegistroLocalService>();
builder.Services.AddSingleton<SyncService>();
builder.Services.AddSingleton<MediaService>();

builder.Services.AddTransient<AuthHeaderHandler>();
builder.Services.AddHttpClient("Api", c => c.BaseAddress = new Uri(apiUrl))
    .AddHttpMessageHandler<AuthHeaderHandler>();

builder.Services.AddHttpClient("ApiAnon", c => c.BaseAddress = new Uri(apiUrl));

await builder.Build().RunAsync();
