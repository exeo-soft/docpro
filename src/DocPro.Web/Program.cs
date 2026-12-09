using System.Globalization;
using DocPro.Data;
using DocPro.Data.Cataloguing;
using DocPro.Data.Identity;
using DocPro.Data.Metadata;
using DocPro.Data.Projects;
using DocPro.Data.Publishing;
using DocPro.Data.Settings;
using DocPro.Data.Shortcuts;
using DocPro.Data.Storage;
using DocPro.Publishing.OmekaS;
using DocPro.ServiceDefaults;
using DocPro.Storage.Sftp;
using DocPro.Web;
using DocPro.Web.Components;
using DocPro.Web.Components.Account;
using DocPro.Web.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.EntityFrameworkCore;
using MudBlazor;
using MudBlazor.Services;

var builder = WebApplication.CreateBuilder(args);

// OpenTelemetry, health checks, service discovery, HTTP resilience.
builder.AddServiceDefaults();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddMudServices(config =>
{
    config.SnackbarConfiguration.PositionClass = Defaults.Classes.Position.BottomCenter;
    config.SnackbarConfiguration.VisibleStateDuration = 4000;
    config.SnackbarConfiguration.HideTransitionDuration = 200;
    config.SnackbarConfiguration.ShowTransitionDuration = 200;
    config.SnackbarConfiguration.ShowCloseIcon = true;
});

builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");

builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<IdentityRedirectManager>();
builder.Services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();

// At most OpenCircuits.PerUserLimit circuits (tabs) per user — see CircuitLimitHandler.
builder.Services.AddSingleton<OpenCircuits>();
builder.Services.AddScoped<CircuitHandler, CircuitLimitHandler>();

builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = IdentityConstants.ApplicationScheme;
        options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
    })
    .AddIdentityCookies();

builder.Services.ConfigureApplicationCookie(options =>
    CookieHardening.ConfigureSignInCookie(options, builder.Environment.IsDevelopment()));
builder.Services.AddAntiforgery(options =>
    CookieHardening.ConfigureAntiforgery(options, builder.Environment.IsDevelopment()));

// Support running behind Nginx / Apache reverse proxy side-by-side with Omeka S on Linux.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
});

// "docpro" is the name the Aspire AppHost gives the PostgreSQL resource, and the same
// name exists in appsettings.Development.json for running without the AppHost.
var connectionString = builder.Configuration.GetConnectionString("docpro")
    ?? throw new InvalidOperationException("Connection string 'docpro' not found.");

builder.Services.AddDocProDbContext(options => options.UseNpgsql(connectionString));

builder.Services.AddDatabaseDeveloperPageExceptionFilter();

builder.Services.AddIdentityCore<ApplicationUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false;
        options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;

        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<DocProDbContext>()
    .AddSignInManager()
    .AddErrorDescriber<GreekIdentityErrorDescriber>()
    .AddDefaultTokenProviders();

builder.Services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.FromMinutes(1));

builder.Services.AddSingleton<IEmailSender<ApplicationUser>, IdentityNoOpEmailSender>();

builder.Services.AddAuthorization();
builder.Services.AddDocProRateLimiting();

// Key material lives in PostgreSQL (DocProDbContext implements IDataProtectionKeyContext)
// so encrypted settings survive container restarts without external cloud vaults.
builder.Services.AddDataProtection()
    .SetApplicationName("DocPro")
    .PersistKeysToDbContext<DocProDbContext>();

builder.Services.AddScoped<IInstanceSettingsService, InstanceSettingsService>();
builder.Services.AddScoped<IProjectSettingsService, ProjectSettingsService>();
builder.Services.AddScoped<IProjectAccess, ProjectAccess>();
builder.Services.AddScoped<IProjectAdministrationService, ProjectAdministrationService>();
builder.Services.AddScoped<IProjectStatisticsService, ProjectStatisticsService>();
builder.Services.AddScoped<IProjectSettingsGuard, ProjectSettingsGuard>();
builder.Services.AddScoped<DocPro.Web.Components.Projects.ProjectPageGate>();
builder.Services.AddScoped<DocPro.Web.Components.Layout.LayoutProject>();
builder.Services.AddSingleton<SftpConnectionPool>();
builder.Services.AddScoped<IDocumentStorageResolver, DocumentStorageResolver>();

builder.Services.AddHttpClient<OmekaApiClient>().AddOmekaResilienceHandler();
builder.Services.AddScoped<IPublishingTargetResolver, PublishingTargetResolver>();
builder.Services.AddScoped<IDocumentFileContentReader, DocumentFileContentReader>();
builder.Services.AddScoped<IScanSignatureVerifier, ScanSignatureVerifier>();
builder.Services.AddScoped<IFieldMappingService, FieldMappingService>();
builder.Services.AddScoped<IPublishingSchemaImportService, PublishingSchemaImportService>();
builder.Services.AddScoped<IPublishingSnapshotBuilder, PublishingSnapshotBuilder>();
builder.Services.AddScoped<IMediaIngestSnapshotBuilder, MediaIngestSnapshotBuilder>();
builder.Services.AddScoped<IDocumentPublisher, DocumentPublisher>();
builder.Services.AddScoped<IDryRunService, DryRunService>();
builder.Services.AddScoped<ISyncAdministrationService, SyncAdministrationService>();
builder.Services.AddScoped<IReconciliationService, ReconciliationService>();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IFormTemplateService, FormTemplateService>();
builder.Services.AddScoped<IVocabularyService, VocabularyService>();
builder.Services.AddScoped<IBasicFieldLayoutService, BasicFieldLayoutService>();
builder.Services.AddScoped<IShortcutService, ShortcutService>();
builder.Services.AddScoped<IFormSchemaProvider, FormSchemaProvider>();
builder.Services.AddScoped<IDocumentService, DocumentService>();
builder.Services.AddScoped<ICategoryService, CategoryService>();
builder.Services.AddScoped<IDocumentTypeService, DocumentTypeService>();
builder.Services.AddScoped<IUserAdministrationService, UserAdministrationService>();

builder.Services.AddSingleton<DocumentClipboard>();

var app = builder.Build();

app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseDocProSecurityHeaders(new SecurityHeadersOptions
{
    ContentSecurityPolicyReportOnly = app.Configuration.GetValue<bool>("Security:ContentSecurityPolicyReportOnly"),
    AllowLocalDevelopmentConnections = app.Environment.IsDevelopment(),
});

StartupChecks.WarnIfEveryHostIsAllowed(app);

using (IServiceScope scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<DocProDbContext>();
    await db.Database.MigrateAsync();
    await IdentitySeeder.SeedAsync(scope.ServiceProvider);
}

string[] supportedCultures = CultureEndpoints.SupportedCultures;
var localizationOptions = new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture("el-GR"),
    SupportedCultures = [.. supportedCultures.Select(CultureInfo.GetCultureInfo)],
    SupportedUICultures = [.. supportedCultures.Select(CultureInfo.GetCultureInfo)],
};

localizationOptions.RequestCultureProviders =
    [.. localizationOptions.RequestCultureProviders.Where(p => p is not AcceptLanguageHeaderRequestCultureProvider)];

app.UseRequestLocalization(localizationOptions);

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();

app.UseRateLimiter();

app.UseDocProCircuitRequiresSignIn();

app.MapDefaultEndpoints();
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode(options => options.ContentSecurityFrameAncestorsPolicy = null);

app.MapAdditionalIdentityEndpoints();

app.MapDocProFileEndpoints();
app.MapDocProCultureEndpoints();

await app.RunAsync();
